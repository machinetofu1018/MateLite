#requires -Version 7.0
<#
.SYNOPSIS
只读检查多对 MateLite 前台报告。每对都按基线 A / 对照 B 指定，与采集先后顺序无关。
.EXAMPLE
.\src\compare-ab.ps1 -Root "$env:LOCALAPPDATA\MateLite\v2\Benchmarks" -Pairs '20261229-211344/20261229-212300'
#>
[CmdletBinding()]
param(
    [ValidateNotNullOrEmpty()][string]$Root = "$env:LOCALAPPDATA\MateLite\v2\Benchmarks",
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string[]]$Pairs
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Validate all identifiers before reading any reports. A record cannot count in two pairs.
$seen = [Collections.Generic.HashSet[string]]::new()
foreach ($pair in $Pairs) {
    if ($pair -cnotmatch '\A[0-9]{8}-[0-9]{6}/[0-9]{8}-[0-9]{6}\z') {
        throw '每一对都要写成 yyyyMMdd-HHmmss/yyyyMMdd-HHmmss。'
    }
    foreach ($id in $pair.Split('/')) {
        $stamp = [datetime]::MinValue
        if (![datetime]::TryParseExact($id, 'yyyyMMdd-HHmmss', [cultureinfo]::InvariantCulture,
                [Globalization.DateTimeStyles]::None, [ref]$stamp)) { throw "报告编号日期无效 $id" }
        if (!$seen.Add($id)) { throw "报告编号重复 $id" }
    }
}
$folder = Get-Item -LiteralPath $Root -Force
if ($folder -isnot [IO.DirectoryInfo]) { throw 'Root 必须指向本地评测目录。' }

function Read-MateBenchmark([string]$Id) {
    $dir = Join-Path $folder.FullName $Id
    $path = Join-Path $dir 'summary.json'
    foreach ($item in $dir, $path) {
        if (!(Test-Path -LiteralPath $item)) { throw '缺少评测目录或 summary.json' }
        if ([IO.File]::GetAttributes($item) -band [IO.FileAttributes]::ReparsePoint) { throw '拒绝读取链接或联接' }
    }
    try {
        $s = Get-Content -LiteralPath $path -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable -NoEnumerate
    } catch { throw '无法读取或解析 summary.json' }
    if ($s -isnot [Collections.IDictionary]) { throw '报告根节点无效' }
    foreach ($key in 'Id','Game','GpuAdapterLuid','Mode','StreamApp') {
        if ($s[$key] -isnot [string] -or [string]::IsNullOrWhiteSpace($s[$key]) -or
            $s[$key] -match '[\p{Cc}\p{Cf}]') { throw "缺少有效的 $key" }
    }
    if ($s.Id -cne $Id) { throw '报告编号与目录不一致' }
    if ($s.Mode -cne '游戏前台 60 秒' -or $s.Game -in '无游戏','未知','unknown') { throw '需要游戏前台 60 秒记录' }
    if ($s.GpuAdapterLuid -notmatch '\Aluid_0x[0-9a-f]+_0x[0-9a-f]+\z') { throw 'GPU 适配器标识无效' }
    foreach ($key in 'Live2DEnabled','IsolationOn','HadMixedApps','HadStreamAppSwitch','CancelledByUser','EarlyStopped') {
        if ($s[$key] -isnot [bool]) { throw "缺少布尔字段或类型无效 $key" }
    }
    if ($s.CancelledByUser -or $s.EarlyStopped) { throw '已取消或提前结束' }
    if ($s['GameRestarted'] -or $s['GpuAdapterChanged']) { throw '游戏进程或主 GPU 在测试中发生变化' }
    if ($s['PipelineStart'] -and $s['PipelineEnd'] -and $s.PipelineStart.SessionPid -ne $s.PipelineEnd.SessionPid) {
        throw '伴侣进程在测试中发生变化'
    }
    if ($s.HadMixedApps -or $s.HadStreamAppSwitch -or $s.StreamApp -cnotin '伴侣','OBS') {
        throw '直播程序混跑、切换、退出或未知'
    }

    $coverage = @('CpuCoverage','GpuCoverage','StreamAppPresentRatio')
    # 0.6.7 did not store NVML coverage. Historical observations can be displayed
    # individually but never contribute to a multi-pair median.
    if ($s.Contains('NvmlGpuCoverage')) { $coverage += 'NvmlGpuCoverage' }
    $counts = @('FrameCount','RtssResets','DroppedAnomalyFrames','StallsOver33Ms','Samples')
    $measures = @('SystemCpu','StreamCpuTotal','Stream3DTotal','NvmlGpuActive')
    if ($s.StreamApp -eq '伴侣') {
        $measures += 'MateUiCpu','MateUi3D','MediaSdkCpu','MediaSdk3D'
    } else {
        $measures += 'ObsCpu','Obs3D'
    }
    if ($s.Live2DEnabled) { $measures += 'VtsCpu','Vts3D' }
    $required = $coverage + $counts + $measures + @('DurationSeconds','IsolationActiveRatio',
        'FrameTimeSpanSeconds','AvgFps','Low1Fps','P99FrameMs')
    foreach ($key in $required) {
        $value = $s[$key]
        if (($value -isnot [long] -and $value -isnot [int] -and $value -isnot [double]) -or
            ![double]::IsFinite($value) -or $value -lt 0) { throw "缺测或数值无效 $key" }
        if ($key -in $counts -and $value -ne [math]::Truncate([double]$value)) { throw "计数无效 $key" }
        if ($key -in $coverage -and ($value -lt 0.8 -or $value -gt 1.000001)) { throw "覆盖率须为 80%–100%  $key" }
    }
    if ([math]::Abs($s.DurationSeconds - 60.0) -gt 0.001 -or $s.Samples -lt 3) { throw '有效时长须为 60 秒且有足够采样点' }
    if ($s.SystemCpu -gt 100 -or $s.StreamCpuTotal -gt 100) { throw 'CPU 百分比超出范围' }
    if ($s.NvmlGpuActive -lt 75 -or $s.NvmlGpuActive -gt 90) {
        throw ('整卡 GPU 平均活跃率 {0:F2}% 超出 75%–90%' -f $s.NvmlGpuActive)
    }
    if (($s.IsolationOn -and ($s.IsolationActiveRatio -lt 0.8 -or $s.IsolationActiveRatio -gt 1.000001)) -or
        (!$s.IsolationOn -and $s.IsolationActiveRatio -ne 0)) { throw '隔离生效不足 80% 或状态矛盾' }
    if ($s.RtssResets -ne 0 -or $s.DroppedAnomalyFrames -ne 0) { throw 'RTSS 重置或存在丢弃的异常帧' }
    if ($s.FrameCount -lt 100 -or $s.FrameTimeSpanSeconds -lt 0.8 * $s.DurationSeconds -or
        $s.FrameTimeSpanSeconds -gt $s.DurationSeconds + 0.5 -or $s.StallsOver33Ms -gt $s.FrameCount -or
        $s.AvgFps -le 0 -or $s.Low1Fps -le 0 -or $s.Low1Fps -gt $s.AvgFps -or $s.P99FrameMs -le 0) {
        throw 'RTSS 覆盖不足 80% 或帧时间指标无效'
    }
    if ($s.StreamApp -eq '伴侣') {
        $s['AppCpu'] = $s.MateUiCpu + $s.MediaSdkCpu
        $s['App3D'] = $s.MateUi3D + $s.MediaSdk3D
    } else {
        $s['AppCpu'] = $s.ObsCpu
        $s['App3D'] = $s.Obs3D
    }
    return $s
}

function Format-MateBenchmark($s) {
    $note = if ($s['Label'] -is [string]) { $s.Label -replace '[\p{Cc}\p{Cf}]',' ' } else { '' }
    '{0}  {1}  隔离生效 {2:P0}  整卡 GPU {3:F2}%  {4}' -f $s.Id, $s.StreamApp, $s.IsolationActiveRatio, $s.NvmlGpuActive, $note
}

function Get-MateMedian([double[]]$Values) {
    [array]::Sort($Values)
    $middle = $Values.Length -shr 1
    if ($Values.Length % 2) { return $Values[$middle] }
    return ($Values[$middle - 1] + $Values[$middle]) / 2
}

$metrics = [ordered]@{
    AvgFps = '平均 FPS'; Low1Fps = '1% Low'; P99FrameMs = 'P99 ms'; StallsOver33Ms = '>33.33 ms 长帧数'
    SystemCpu = '整机 CPU'; NvmlGpuActive = '整卡 GPU'; AppCpu = '软件 CPU'; App3D = '软件 3D'
    StreamCpuTotal = '链路 CPU'; Stream3DTotal = '链路 3D'
}
function Format-MateDelta($Delta) {
    $items = foreach ($key in $metrics.Keys) {
        '{0} {1:+0.00;-0.00;0.00}' -f $metrics[$key], $Delta[$key]
    }
    return $items -join '  |  '
}

'每对按 B − A 计算。占用率差值单位为百分点。伴侣本体含界面和 MediaSDK，链路另含所选的 VTS 与面捕。'
$accepted = [Collections.Generic.List[hashtable]]::new()
$reference = $null
foreach ($pair in $Pairs) {
    $aId, $bId = $pair.Split('/')
    $a = $b = $null
    try { $a = Read-MateBenchmark $aId } catch { "排除 $aId  $($_.Exception.Message)" }
    try { $b = Read-MateBenchmark $bId } catch { "排除 $bId  $($_.Exception.Message)" }
    if (!$a -or !$b) { "跳过 $pair"; continue }
    if ($a.Game -ne $b.Game -or $a.GpuAdapterLuid -ne $b.GpuAdapterLuid -or $a.Live2DEnabled -ne $b.Live2DEnabled) {
        "排除 $pair  游戏、GPU 适配器或 Live2D 开关不一致"
        continue
    }
    "A  $(Format-MateBenchmark $a)"
    "B  $(Format-MateBenchmark $b)"
    $delta = @{}
    foreach ($key in $metrics.Keys) { $delta[$key] = [double]$b[$key] - [double]$a[$key] }
    $missing = @($a, $b | Where-Object { !$_.Contains('NvmlGpuCoverage') } | ForEach-Object { $_.Id })
    if ($missing.Count) {
        "仅展示观测值，不计入汇总。$($missing -join '、') 缺少整卡 NVML 覆盖率，旧版未记录此项。"
        Format-MateDelta $delta
        continue
    }
    # Keep experiment direction fixed across pairs while allowing A and B to
    # deliberately differ in app or isolation policy.
    $group = @($a.Game, $a.GpuAdapterLuid, $a.Live2DEnabled, $a.StreamApp, $b.StreamApp,
        $a.IsolationOn, $b.IsolationOn) -join [char]0
    if ($null -eq $reference) { $reference = $group }
    if ($group -ne $reference) {
        "排除 $pair  与首对的硬件、游戏、Live2D 或两侧软件和隔离方向不一致。请分组复测。"
        continue
    }
    $accepted.Add($delta)
    Format-MateDelta $delta
}
"计入 $($accepted.Count) / $($Pairs.Count) 对。"
if ($accepted.Count -ge 2) {
    $median = @{}
    foreach ($key in $metrics.Keys) {
        $median[$key] = Get-MateMedian ($accepted | ForEach-Object { $_[$key] })
    }
    "各对差值的中位数  $(Format-MateDelta $median)"
} else {
    '合格配对不足两轮，不汇总，不作性能结论。'
}
'报告无法确认游戏动作、录制输出或单变量控制是否一致。请按同场景交替复测，手动核对条件后再解释观测差值。'
