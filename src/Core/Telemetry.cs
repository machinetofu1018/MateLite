using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace MateLite.Core {
    public sealed class ComponentMetrics {
        public string Key = "";
        public string Name = "";
        public bool Running;
        public int ProcessCount;
        public int ValidCpuProcesses;
        public bool CpuSampleFailed;
        public bool GpuSampleFailed;
        public bool HasValid3DReading; // 高-10: true ONLY when PDH matched instance & produced valid delta
        public double CpuPercent = -1;
        public double Gpu3DPercent = -1;
        public double GpuEncodePercent = -1;
        public double MemoryMB = -1;
    }

    public sealed class TelemetrySnapshot {
        public DateTime TimestampUtc = DateTime.UtcNow;
        public double ElapsedDeltaSeconds;
        public string StreamApp = "无直播程序";
        public string GpuAdapterLuid = "";
        public double SystemCpu = -1;
        public double NvmlGpuActive = -1;
        public double NvmlGpuEncode = -1;
        public double UsedVramMB = -1;
        public double FreeRamMB = -1;
        public double StreamPipelineCpu = -1;
        public double StreamPipelineGpu3D = -1;
        public bool PipelineCpuComplete;
        public bool Pipeline3DComplete;
        public double ToolCpu = -1;
        public List<ComponentMetrics> Components = new List<ComponentMetrics>();
    }

    public sealed class BenchSummary {
        public string Id = "";
        public string Timestamp = "";
        public string Mode = "";
        public string Label = "";
        public string Game = "";
        public bool Live2DEnabled;
        public string StreamApp = "未知";
        public bool HadMixedApps;
        public bool HadStreamAppSwitch; // H-R10: detects sequential Companion <-> OBS switch or mid-run exit
        public double StreamAppPresentRatio = 1.0; // H-R10: excludes VTS-only periods without a streaming app
        public string GpuAdapterLuid = "";
        public bool IsolationOn;
        public double IsolationActiveRatio;
        public bool CancelledByUser;
        public bool EarlyStopped;
        public double DurationSeconds;
        public int Samples;
        public double CpuCoverage;
        public double GpuCoverage;
        public double SystemCpu = -1;
        public double NvmlGpuActive = -1;
        public double NvmlGpuEncode = -1;
        public double MateUiCpu = -1;
        public double MateUi3D = -1;
        public double MateUiMB = -1;
        public double MediaSdkCpu = -1;
        public double MediaSdk3D = -1;
        public double VtsCpu = -1;
        public double Vts3D = -1;
        public double FaceCpu = -1;
        public double Face3D = -1;
        public double ObsCpu = -1;
        public double Obs3D = -1;
        public double StreamCpuTotal = -1;
        public double Stream3DTotal = -1;
        public int FrameCount;
        public double FrameTimeSpanSeconds;
        public int RtssResets;
        public int DroppedAnomalyFrames;
        public double AvgFps = -1;
        public double Low1Fps = -1;
        public double P99FrameMs = -1;
        public int StallsOver33Ms;
    }

    /// <summary>
    /// Honest telemetry sampler (fixes 高-10, 中-12, 中-14, 中-15, L-02):
    /// - Session-scoped process discovery; marks CpuSampleFailed if ANY process in a group fails or restarts.
    /// - Never emits StreamPipelineGpu3D = 0 when running components lack valid PDH 3D deltas (高-10).
    /// - Resets primaryAdapterLuid along with differential baselines (中-15).
    /// </summary>
    public sealed class TelemetryEngine : IDisposable {
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetProcessTimes(IntPtr h, out long birth, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([In, Out] ulong[] data);

        [DllImport(@"C:\Windows\System32\nvml.dll")] static extern int nvmlInit_v2();
        [DllImport(@"C:\Windows\System32\nvml.dll")] static extern int nvmlShutdown();
        [DllImport(@"C:\Windows\System32\nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr dev);
        [DllImport(@"C:\Windows\System32\nvml.dll")] static extern int nvmlDeviceGetUtilizationRates(IntPtr dev, out ulong rates);
        [DllImport(@"C:\Windows\System32\nvml.dll")] static extern int nvmlDeviceGetEncoderUtilization(IntPtr dev, out uint util, out uint period);
        [DllImport(@"C:\Windows\System32\nvml.dll")] static extern int nvmlDeviceGetMemoryInfo(IntPtr dev, out NvmlMemInfo mem);

        [StructLayout(LayoutKind.Sequential)]
        struct NvmlMemInfo { public ulong Total; public ulong Free; public ulong Used; }

        readonly int selfPid = Process.GetCurrentProcess().Id;
        readonly int mySession = Process.GetCurrentProcess().SessionId;
        bool nvmlInitialized;
        bool nvmlDevReady;
        IntPtr nvmlDev;

        readonly Stopwatch clock = Stopwatch.StartNew();
        double lastTime = -1;
        long lastIdle, lastKernel, lastUser;
        Dictionary<string, double> lastProcCpu = new Dictionary<string, double>();
        Dictionary<string, long> lastGpuTicks = new Dictionary<string, long>();
        string primaryAdapterLuid;

        public TelemetryEngine() {
            try {
                if (nvmlInit_v2() == 0) {
                    nvmlInitialized = true;
                    if (nvmlDeviceGetHandleByIndex_v2(0, out nvmlDev) == 0 && nvmlDev != IntPtr.Zero) nvmlDevReady = true;
                }
            } catch { nvmlDevReady = false; }
        }

        public void ResetBaselines() {
            lastTime = -1;
            lastIdle = lastKernel = lastUser = 0;
            lastProcCpu.Clear();
            lastGpuTicks.Clear();
            primaryAdapterLuid = null; // 中-15
        }

        public void Dispose() {
            if (nvmlInitialized) {
                try { nvmlShutdown(); } catch { }
                nvmlInitialized = false;
                nvmlDevReady = false;
                nvmlDev = IntPtr.Zero;
            }
        }

        public TelemetrySnapshot Sample(string gameProcess, bool includeLive2D) {
            var snap = new TelemetrySnapshot { TimestampUtc = DateTime.UtcNow };
            double now = clock.Elapsed.TotalSeconds;
            double dt = lastTime >= 0 ? now - lastTime : 0;
            snap.ElapsedDeltaSeconds = dt;

            long idle, kernel, user;
            if (GetSystemTimes(out idle, out kernel, out user)) {
                if (lastTime >= 0 && dt > 0) {
                    long total = (kernel - lastKernel) + (user - lastUser);
                    long busy = total - (idle - lastIdle);
                    if (total > 0) snap.SystemCpu = Math.Max(0, Math.Min(100, 100.0 * busy / total));
                }
                lastIdle = idle; lastKernel = kernel; lastUser = user;
            }

            var memBuf = new ulong[8]; memBuf[0] = 64;
            if (GlobalMemoryStatusEx(memBuf)) snap.FreeRamMB = memBuf[2] / 1048576.0;

            if (nvmlDevReady && nvmlDev != IntPtr.Zero) {
                try {
                    ulong util;
                    if (nvmlDeviceGetUtilizationRates(nvmlDev, out util) == 0) snap.NvmlGpuActive = (uint)util;
                    uint enc, per;
                    if (nvmlDeviceGetEncoderUtilization(nvmlDev, out enc, out per) == 0) snap.NvmlGpuEncode = enc;
                    NvmlMemInfo mi;
                    if (nvmlDeviceGetMemoryInfo(nvmlDev, out mi) == 0) snap.UsedVramMB = mi.Used / 1048576.0;
                } catch { }
            }

            var groups = new List<ComponentMetrics> {
                new ComponentMetrics { Key = "mate_ui", Name = "伴侣界面 (Electron)" },
                new ComponentMetrics { Key = "media_sdk", Name = "采集合成 (MediaSDK)" },
                new ComponentMetrics { Key = "vts", Name = "Live2D (VTube Studio)" },
                new ComponentMetrics { Key = "face", Name = "面部追踪 (RTX/OpenSeeFace)" },
                new ComponentMetrics { Key = "obs", Name = "OBS Studio" },
                new ComponentMetrics { Key = "game", Name = string.IsNullOrEmpty(gameProcess) ? "目标游戏" : "游戏 (" + gameProcess + ")" },
                new ComponentMetrics { Key = "tool", Name = "伴侣轻跑自身" }
            };
            var byKey = groups.ToDictionary(g => g.Key);
            var pidToKey = new Dictionary<int, string>();
            var nextProcCpu = new Dictionary<string, double>();

            var procs = Process.GetProcesses();
            try {
                foreach (var p in procs) {
                    string key = null;
                    try {
                        if (p.SessionId != mySession) continue; // 中-12: same Windows session only
                        string n = p.ProcessName;
                        if (string.Equals(n, "直播伴侣", StringComparison.OrdinalIgnoreCase)) key = "mate_ui";
                        else if (string.Equals(n, "MediaSDK_Server", StringComparison.OrdinalIgnoreCase)) key = "media_sdk";
                        else if (includeLive2D && string.Equals(n, "VTube Studio", StringComparison.OrdinalIgnoreCase)) key = "vts";
                        else if (includeLive2D && (string.Equals(n, "ExpressionApp", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(n, "facetracker", StringComparison.OrdinalIgnoreCase))) key = "face";
                        else if (string.Equals(n, "obs64", StringComparison.OrdinalIgnoreCase) || string.Equals(n, "obs-browser-page", StringComparison.OrdinalIgnoreCase)) key = "obs";
                        else if (!string.IsNullOrEmpty(gameProcess) && string.Equals(n, gameProcess, StringComparison.OrdinalIgnoreCase)) key = "game";
                        else if (p.Id == selfPid) key = "tool";
                        if (key == null) continue;

                        var cm = byKey[key];
                        cm.Running = true;
                        cm.ProcessCount++;
                        pidToKey[p.Id] = key;

                        if (key == "game") continue;

                        double mb = p.WorkingSet64 / 1048576.0;
                        cm.MemoryMB = cm.MemoryMB < 0 ? mb : cm.MemoryMB + mb;

                        string id;
                        double cpuSec = ReadProcessCpuSeconds(p.Id, out id);
                        if (id == null || double.IsNaN(cpuSec)) {
                            cm.CpuSampleFailed = true;
                            continue;
                        }
                        nextProcCpu[id] = cpuSec;
                        double prev;
                        if (dt > 0 && lastProcCpu.TryGetValue(id, out prev) && cpuSec >= prev) {
                            double pct = 100.0 * (cpuSec - prev) / dt / Environment.ProcessorCount;
                            cm.CpuPercent = cm.CpuPercent < 0 ? pct : cm.CpuPercent + pct;
                            cm.ValidCpuProcesses++;
                        } else if (dt > 0) {
                            cm.CpuSampleFailed = true;
                        }
                    } catch {
                        // 中-12: Never swallow per-process query exception without marking CpuSampleFailed!
                        if (key != null && key != "game") byKey[key].CpuSampleFailed = true;
                    }
                }
            } finally { foreach (var p in procs) p.Dispose(); }

            // 中-12: Enforce ValidCpuProcesses == ProcessCount for every running non-game component
            foreach (var cm in groups) {
                if (cm.Running && cm.Key != "game" && dt > 0 && cm.ValidCpuProcesses != cm.ProcessCount) {
                    cm.CpuSampleFailed = true;
                }
            }

            // Per-process GPU Engine counters
            var nextGpuTicks = new Dictionary<string, long>();
            bool gpuCategoryOk = false;
            try {
                if (pidToKey.Count > 0) {
                    var data = new PerformanceCounterCategory("GPU Engine").ReadCategory()["Running Time"];
                    if (data != null && data.Count > 0) {
                        gpuCategoryOk = true;
                        var parsed = new List<Tuple<string, string, string, string, long>>();
                        var luidActivity = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

                        foreach (string inst in data.Keys) {
                            if (!inst.StartsWith("pid_", StringComparison.OrdinalIgnoreCase)) continue;
                            var m = Regex.Match(inst, @"^pid_(\d+)_(luid_[^_]+_[^_]+)_.*_engtype_(3d|videoencode)$", RegexOptions.IgnoreCase);
                            if (!m.Success) continue;
                            int pid; string key;
                            if (!int.TryParse(m.Groups[1].Value, out pid) || !pidToKey.TryGetValue(pid, out key)) continue;
                            string luid = m.Groups[2].Value;
                            string kind = m.Groups[3].Value.ToLowerInvariant();
                            long raw = data[inst].RawValue;
                            nextGpuTicks[inst] = raw;
                            parsed.Add(Tuple.Create(inst, key, luid, kind, raw));

                            long prev;
                            if (dt > 0 && lastGpuTicks.TryGetValue(inst, out prev) && raw >= prev) {
                                long curA; luidActivity.TryGetValue(luid, out curA);
                                luidActivity[luid] = curA + (raw - prev);
                            }
                        }

                        if (string.IsNullOrEmpty(primaryAdapterLuid) && luidActivity.Count > 0) {
                            primaryAdapterLuid = luidActivity.OrderByDescending(kv => kv.Value).First().Key;
                        }
                        snap.GpuAdapterLuid = primaryAdapterLuid ?? "";

                        foreach (var item in parsed) {
                            if (!string.IsNullOrEmpty(primaryAdapterLuid) &&
                                !string.Equals(item.Item3, primaryAdapterLuid, StringComparison.OrdinalIgnoreCase))
                                continue;
                            long prev;
                            var cm = byKey[item.Item2];
                            if (dt > 0 && lastGpuTicks.TryGetValue(item.Item1, out prev) && item.Item5 >= prev) {
                                double load = (item.Item5 - prev) / 100000.0 / dt;
                                if (item.Item4 == "3d") {
                                    cm.HasValid3DReading = true;
                                    cm.Gpu3DPercent = cm.Gpu3DPercent < 0 ? load : cm.Gpu3DPercent + load;
                                } else {
                                    cm.GpuEncodePercent = cm.GpuEncodePercent < 0 ? load : cm.GpuEncodePercent + load;
                                }
                            } else if (dt > 0 && item.Item4 == "3d") {
                                // 高-08: Any 3D engine instance missing prior baseline or resetting invalidates component 3D completeness!
                                cm.GpuSampleFailed = true;
                            }
                        }
                    }
                }
            } catch { gpuCategoryOk = false; }

            // 高-10: Mark GpuSampleFailed if GPU category failed OR running component has NO valid 3D delta!
            if (dt > 0) {
                foreach (var cm in groups) {
                    if (cm.Running && (!gpuCategoryOk || !cm.HasValid3DReading)) {
                        cm.GpuSampleFailed = true;
                    }
                }
            }

            lastProcCpu = nextProcCpu;
            lastGpuTicks = nextGpuTicks;
            lastTime = now;

            bool mateRunning = byKey["mate_ui"].Running || byKey["media_sdk"].Running;
            bool obsRunning = byKey["obs"].Running;
            if (mateRunning && obsRunning) snap.StreamApp = "伴侣 + OBS";
            else if (mateRunning) snap.StreamApp = "伴侣";
            else if (obsRunning) snap.StreamApp = "OBS";
            else snap.StreamApp = "无直播程序";

            var activePipelineKeys = new List<string>();
            if (mateRunning) { activePipelineKeys.Add("mate_ui"); activePipelineKeys.Add("media_sdk"); }
            if (obsRunning) activePipelineKeys.Add("obs");
            if (includeLive2D) { activePipelineKeys.Add("vts"); activePipelineKeys.Add("face"); }

            // 高-10 & 中-12: Require EVERY running pipeline component to have a valid reading before emitting sum!
            double pipeCpu = 0, pipe3D = 0;
            bool anyRunning = false;
            bool cpuComplete = dt > 0;
            bool gpuComplete = dt > 0 && gpuCategoryOk;

            foreach (var k in activePipelineKeys) {
                var c = byKey[k];
                if (!c.Running) continue;
                anyRunning = true;

                if (c.CpuSampleFailed || c.CpuPercent < 0) cpuComplete = false;
                else pipeCpu += c.CpuPercent;

                // 高-10: Missing 3D instance/delta MUST mark gpuComplete = false (NEVER fake 0!)
                if (c.GpuSampleFailed || !c.HasValid3DReading || c.Gpu3DPercent < 0) gpuComplete = false;
                else pipe3D += c.Gpu3DPercent;
            }

            snap.PipelineCpuComplete = anyRunning && cpuComplete;
            snap.Pipeline3DComplete = anyRunning && gpuComplete;
            snap.StreamPipelineCpu = snap.PipelineCpuComplete ? pipeCpu : -1;
            snap.StreamPipelineGpu3D = snap.Pipeline3DComplete ? pipe3D : -1;
            snap.ToolCpu = byKey["tool"].CpuSampleFailed ? -1 : byKey["tool"].CpuPercent;

            snap.Components = groups.Where(g => g.Key != "tool" &&
                (g.Running || g.Key == "mate_ui" || g.Key == "media_sdk" || (includeLive2D && (g.Key == "vts" || g.Key == "face")))).ToList();
            return snap;
        }

        static double ReadProcessCpuSeconds(int pid, out string identity) {
            identity = null;
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return double.NaN;
            try {
                long birth, exit, k, u;
                if (!GetProcessTimes(h, out birth, out exit, out k, out u)) return double.NaN;
                identity = pid + "-" + birth;
                return (k + u) / 10000000.0;
            } finally { CloseHandle(h); }
        }
    }

    /// <summary>
    /// Slice-buffered RTSS reader: frames are written into caller-supplied slice buffer and only committed
    /// when the foreground time slice passes validation (fixes 高-11 & 中-14).
    /// </summary>
    public sealed class OptionalRtssReader : IDisposable {
        MemoryMappedFile map;
        MemoryMappedViewAccessor view;
        int pid;
        long entry = -1;
        int cursor = -1;
        uint lastFrameStamp;
        readonly Stopwatch pollClock = Stopwatch.StartNew();
        double lastPollSec = -1;
        readonly int[] ring = new int[1024];
        const int BufferOffset = 924;
        const int PositionOffset = BufferOffset + 4096;
        public int Resets { get; private set; }

        public OptionalRtssReader(int targetPid) { pid = targetPid; }

        public void SetTargetPid(int newPid) {
            if (newPid != pid) {
                pid = newPid;
                entry = -1;
                cursor = -1;
                lastFrameStamp = 0;
            }
        }

        public void ResetCursor() {
            cursor = -1;
            lastFrameStamp = 0;
        }

        /// <summary>
        /// Polls new frames strictly into sliceFrames (pass null to only prime cursor).
        /// </summary>
        public void PollInto(List<double> sliceFrames, ref int sliceDropped) {
            if (pid <= 0) return;
            try {
                if (view == null) {
                    try {
                        map = MemoryMappedFile.OpenExisting("RTSSSharedMemoryV2", MemoryMappedFileRights.Read);
                        view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
                    } catch (FileNotFoundException) {
                        return; // RTSS is simply not running — do NOT count as a ring buffer reset!
                    }
                }
                if (view.Capacity < 24) { Dispose(); return; }
                uint magic = view.ReadUInt32(0);
                int version = view.ReadInt32(4);
                int size = view.ReadInt32(8);
                int offset = view.ReadInt32(12);
                int count = view.ReadInt32(16);

                if (magic != 0x52545353 || version < 0x20005 || version >= 0x30000 ||
                    size < PositionOffset + 4 || offset < 20 || count < 1 || count > 4096 ||
                    offset + (long)size * count > view.Capacity) {
                    Dispose();
                    return;
                }

                if (entry < 0 || view.ReadInt32(entry) != pid) {
                    entry = -1; cursor = -1; lastFrameStamp = 0;
                    for (int i = 0; i < count; i++) {
                        long p = offset + (long)i * size;
                        if (view.ReadInt32(p) == pid) { entry = p; break; }
                    }
                    if (entry < 0) return;
                }

                uint curEndStamp = view.ReadUInt32(entry + 272);
                int pos = view.ReadInt32(entry + PositionOffset) & 1023;
                double nowSec = pollClock.Elapsed.TotalSeconds;
                if (cursor < 0) {
                    cursor = pos;
                    lastFrameStamp = curEndStamp;
                    lastPollSec = nowSec;
                    return;
                }
                double pollElapsedMs = lastPollSec >= 0 ? (nowSec - lastPollSec) * 1000.0 : 0;
                lastPollSec = nowSec;

                int n = (pos - cursor) & 1023;
                if (n == 0) {
                    if (lastFrameStamp != 0 && curEndStamp != lastFrameStamp && unchecked(curEndStamp - lastFrameStamp) > 2500) {
                        Resets++;
                        cursor = pos;
                    }
                    lastFrameStamp = curEndStamp;
                    return;
                }
                lastFrameStamp = curEndStamp;

                if (n > 900) {
                    Resets++;
                    cursor = pos;
                    return;
                }

                int first = Math.Min(1024 - cursor, n);
                view.ReadArray(entry + BufferOffset + cursor * 4, ring, 0, first);
                if (first < n) view.ReadArray(entry + BufferOffset, ring, first, n - first);

                if (view.ReadInt32(entry) != pid) {
                    Resets++;
                    entry = -1; cursor = -1;
                    return;
                }
                cursor = pos;

                // 高-10: Cross-check sum of frame durations against wall-clock pollElapsedMs to detect ring wrap/stale frames
                double sumMs = 0;
                for (int i = 0; i < n; i++) if (ring[i] > 0 && ring[i] <= 60000000) sumMs += ring[i] / 1000.0;
                if (pollElapsedMs > 50 && sumMs > pollElapsedMs + 1200.0) {
                    Resets++;
                    return;
                }

                if (sliceFrames == null) return;
                for (int i = 0; i < n; i++) {
                    int us = ring[i];
                    if (us > 0 && us <= 60000000) sliceFrames.Add(us / 1000.0);
                    else sliceDropped++;
                }
            } catch {
                Resets++;
                Dispose();
            }
        }

        public void Dispose() {
            if (view != null) { view.Dispose(); view = null; }
            if (map != null) { map.Dispose(); map = null; }
            entry = -1; cursor = -1; lastFrameStamp = 0;
        }
    }

    public static class BenchStorage {
        public static void Save(BenchSummary summary) {
            AppPaths.EnsureDirs();
            string dir = Path.Combine(AppPaths.BenchmarkRoot, summary.Id);
            Directory.CreateDirectory(dir);
            var js = new JavaScriptSerializer();
            File.WriteAllText(Path.Combine(dir, "summary.json"), js.Serialize(summary), new UTF8Encoding(false));

            var sb = new StringBuilder();
            sb.AppendLine("伴侣轻跑 MateLite 0.6.7 预览版  ·  60 秒验证报告");
            sb.AppendLine("==============================================");
            sb.AppendLine("编号：" + summary.Id + "  |  模式：" + summary.Mode + "  |  直播程序：" + summary.StreamApp + (summary.HadMixedApps ? "（含混跑）" : (summary.HadStreamAppSwitch ? "（期间有程序切换/退出）" : "")) + "  |  备注：" + (string.IsNullOrEmpty(summary.Label) ? "无" : summary.Label));
            sb.AppendLine(string.Format("时间：{0}  |  有效时长：{1:F1} 秒{2}  |  CPU 覆盖率：{3:F0}%  |  GPU 3D 覆盖率：{4:F0}%",
                summary.Timestamp, summary.DurationSeconds,
                summary.CancelledByUser ? "（用户取消）" : (summary.EarlyStopped ? "（未满 60 秒）" : ""),
                summary.CpuCoverage * 100.0, summary.GpuCoverage * 100.0));
            sb.AppendLine(string.Format("核心隔离：策略{0} · 实际生效占比 {1:F0}%  |  主适配器 LUID：{2}",
                summary.IsolationOn ? "已启动" : "未启动", summary.IsolationActiveRatio * 100.0,
                string.IsNullOrEmpty(summary.GpuAdapterLuid) ? "未匹配" : summary.GpuAdapterLuid));
            sb.AppendLine();
            sb.AppendLine(string.Format("直播链路合计 CPU：{0}   |   直播链路合计 GPU 3D：{1}", Fmt(summary.StreamCpuTotal, "%"), Fmt(summary.Stream3DTotal, "%")));
            sb.AppendLine(string.Format("系统总 CPU：{0}   |   整卡 GPU 活跃率 (NVML Dev 0)：{1}   |   整卡编码器：{2}",
                Fmt(summary.SystemCpu, "%"), Fmt(summary.NvmlGpuActive, "%"), Fmt(summary.NvmlGpuEncode, "%")));
            sb.AppendLine(string.Format("  · 伴侣界面：CPU {0} · 3D {1} · 内存 {2}", Fmt(summary.MateUiCpu, "%"), Fmt(summary.MateUi3D, "%"), Fmt(summary.MateUiMB, " MB")));
            sb.AppendLine(string.Format("  · 采集合成：CPU {0} · 3D {1}", Fmt(summary.MediaSdkCpu, "%"), Fmt(summary.MediaSdk3D, "%")));
            if (summary.ObsCpu >= 0 || summary.Obs3D >= 0) sb.AppendLine(string.Format("  · OBS Studio：CPU {0} · 3D {1}", Fmt(summary.ObsCpu, "%"), Fmt(summary.Obs3D, "%")));
            if (summary.VtsCpu >= 0 || summary.Vts3D >= 0) sb.AppendLine(string.Format("  · VTube Studio：CPU {0} · 3D {1}", Fmt(summary.VtsCpu, "%"), Fmt(summary.Vts3D, "%")));
            if (summary.FaceCpu >= 0 || summary.Face3D >= 0) sb.AppendLine(string.Format("  · NVIDIA 面捕：CPU {0} · 3D {1}", Fmt(summary.FaceCpu, "%"), Fmt(summary.Face3D, "%")));
            if (summary.FrameCount > 0) {
                sb.AppendLine();
                sb.AppendLine(string.Format("游戏逐帧（{0} 帧，覆盖 {1:F1} 秒，RTSS 重置 {2} 次，异常丢弃 {3} 帧）：均帧 {4} FPS · 1% Low {5} FPS · P99 (最近秩) {6} ms · >33.3ms 长帧 {7}",
                    summary.FrameCount, summary.FrameTimeSpanSeconds, summary.RtssResets, summary.DroppedAnomalyFrames,
                    Fmt(summary.AvgFps, ""), Fmt(summary.Low1Fps, ""), Fmt(summary.P99FrameMs, ""), summary.StallsOver33Ms));
            }
            File.WriteAllText(Path.Combine(dir, "报告.txt"), sb.ToString(), new UTF8Encoding(false));
        }

        public static List<BenchSummary> LoadAll() {
            AppPaths.EnsureDirs();
            var list = new List<BenchSummary>();
            var js = new JavaScriptSerializer();
            foreach (var dir in Directory.GetDirectories(AppPaths.BenchmarkRoot).OrderByDescending(x => x)) {
                string f = Path.Combine(dir, "summary.json");
                if (!File.Exists(f)) continue;
                try {
                    var item = js.Deserialize<BenchSummary>(File.ReadAllText(f, Encoding.UTF8));
                    if (item != null) list.Add(item);
                } catch { }
            }
            return list;
        }

        /// <summary>
        /// Comprehensive condition parity guard (fixes 中-13).
        /// When any warning is present, callers MUST suppress [改善]/[变差] verdict labels!
        /// </summary>
        public static List<string> CheckParityWarnings(BenchSummary a, BenchSummary b) {
            var w = new List<string>();
            if (a == null || b == null) return w;
            if (a.Mode != b.Mode) w.Add("测试模式不同（" + a.Mode + " vs " + b.Mode + "）");
            if (!string.Equals(a.Game, b.Game, StringComparison.OrdinalIgnoreCase)) w.Add("目标游戏不同");
            if (a.Live2DEnabled != b.Live2DEnabled) w.Add("Live2D 开关配置不同");
            if (a.CancelledByUser || b.CancelledByUser || a.EarlyStopped || b.EarlyStopped) w.Add("包含提前终止或未满 60 秒记录");
            double minD = Math.Min(a.DurationSeconds, b.DurationSeconds);
            double maxD = Math.Max(a.DurationSeconds, b.DurationSeconds);
            if (minD > 0 && maxD > minD * 1.2) w.Add("有效时长相差超过 20%");
            if (a.HadMixedApps || b.HadMixedApps || a.StreamApp == "伴侣 + OBS" || b.StreamApp == "伴侣 + OBS") w.Add("包含伴侣与 OBS 混跑时段");
            if (a.HadStreamAppSwitch || b.HadStreamAppSwitch) w.Add("采样期间直播程序发生切换或中途退出");
            if (a.StreamAppPresentRatio < 0.8 || b.StreamAppPresentRatio < 0.8) w.Add("直播程序在线覆盖率低于 80%");
            if (!string.IsNullOrEmpty(a.GpuAdapterLuid) && !string.IsNullOrEmpty(b.GpuAdapterLuid) &&
                !string.Equals(a.GpuAdapterLuid, b.GpuAdapterLuid, StringComparison.OrdinalIgnoreCase)) w.Add("两次记录的主 GPU 适配器不同");
            if (a.CpuCoverage < 0.8 || b.CpuCoverage < 0.8) w.Add("链路 CPU 覆盖率低于 80%");
            if (a.GpuCoverage < 0.8 || b.GpuCoverage < 0.8) w.Add("链路 GPU 3D 覆盖率低于 80%");
            if (a.IsolationOn && a.IsolationActiveRatio < 0.8 || b.IsolationOn && b.IsolationActiveRatio < 0.8) w.Add("已开隔离但实际生效占比不足 80%");
            if (a.RtssResets > 0 || b.RtssResets > 0) w.Add("RTSS 帧缓冲曾重置");
            if ((a.FrameCount > 0 && a.DurationSeconds > 0 && a.FrameTimeSpanSeconds < a.DurationSeconds * 0.8) ||
                (b.FrameCount > 0 && b.DurationSeconds > 0 && b.FrameTimeSpanSeconds < b.DurationSeconds * 0.8))
                w.Add("RTSS 逐帧覆盖时长不足有效时长的 80%");
            return w;
        }

        public static string CompareText(BenchSummary before, BenchSummary after) {
            if (before == null || after == null) return "请至少完成两次 60 秒验证，系统将自动计算前后差值。";
            var sb = new StringBuilder();
            sb.AppendLine(string.Format("基线 A：{0} [{1}] ({2:F1}s)   →   对比 B：{3} [{4}] ({5:F1}s)",
                before.Id, before.StreamApp, before.DurationSeconds,
                after.Id, after.StreamApp, after.DurationSeconds));
            var warnings = CheckParityWarnings(before, after);
            bool allowVerdict = warnings.Count == 0;
            if (!allowVerdict) sb.AppendLine("⚠ 条件不一致（仅列观测差值，不判定改善/变差）：" + string.Join("；", warnings));
            sb.AppendLine("----------------------------------------------------------------");
            AppendDiff(sb, "直播链路合计 CPU", before.StreamCpuTotal, after.StreamCpuTotal, "%", false, allowVerdict);
            AppendDiff(sb, "直播链路合计 3D", before.Stream3DTotal, after.Stream3DTotal, "%", false, allowVerdict);
            AppendDiff(sb, "采集合成 3D", before.MediaSdk3D, after.MediaSdk3D, "%", false, allowVerdict);
            AppendDiff(sb, "伴侣界面 CPU", before.MateUiCpu, after.MateUiCpu, "%", false, allowVerdict);
            AppendDiff(sb, "OBS CPU", before.ObsCpu, after.ObsCpu, "%", false, allowVerdict);
            AppendDiff(sb, "OBS 3D", before.Obs3D, after.Obs3D, "%", false, allowVerdict);
            AppendDiff(sb, "VTS CPU", before.VtsCpu, after.VtsCpu, "%", false, allowVerdict);
            AppendDiff(sb, "面捕 CPU", before.FaceCpu, after.FaceCpu, "%", false, allowVerdict);
            AppendDiff(sb, "VTS 3D", before.Vts3D, after.Vts3D, "%", false, allowVerdict);
            AppendDiff(sb, "面捕 3D", before.Face3D, after.Face3D, "%", false, allowVerdict);
            AppendDiff(sb, "系统总 CPU", before.SystemCpu, after.SystemCpu, "%", false, allowVerdict);
            AppendDiff(sb, "整卡 GPU 活跃率", before.NvmlGpuActive, after.NvmlGpuActive, "%", false, allowVerdict);
            if (before.AvgFps > 0 && after.AvgFps > 0) {
                AppendDiff(sb, "游戏平均帧率", before.AvgFps, after.AvgFps, " FPS", true, allowVerdict);
                AppendDiff(sb, "游戏 1% Low", before.Low1Fps, after.Low1Fps, " FPS", true, allowVerdict);
                AppendDiff(sb, "P99 帧时间", before.P99FrameMs, after.P99FrameMs, " ms", false, allowVerdict);
            }
            return sb.ToString();
        }

        public static double NearestRankPercentile(double[] sorted, double p) {
            if (sorted == null || sorted.Length == 0) return -1;
            int idx = (int)Math.Ceiling(p * sorted.Length) - 1;
            idx = Math.Max(0, Math.Min(sorted.Length - 1, idx));
            return sorted[idx];
        }

        static void AppendDiff(StringBuilder sb, string label, double a, double b, string unit, bool higherBetter, bool allowVerdict) {
            if (a < 0 && b < 0) return;
            string delta = "—";
            string verdict = "";
            if (a >= 0 && b >= 0) {
                double d = b - a;
                string du = unit == "%" ? " pp" : unit;
                delta = d.ToString("+0.00;-0.00;0.00") + du;
                if (!allowVerdict) {
                    verdict = "  [仅观测]";
                } else if (Math.Abs(d) >= (unit == "%" ? 0.3 : 1.0)) {
                    bool good = higherBetter ? d > 0 : d < 0;
                    verdict = good ? "  [改善]" : "  [变差]";
                }
            }
            sb.AppendLine(string.Format("{0,-14}  A: {1,-10}  B: {2,-10}  变化: {3}{4}",
                label, Fmt(a, unit), Fmt(b, unit), delta, verdict));
        }

        public static string Fmt(double v, string unit) {
            if (v < 0 || double.IsNaN(v)) return "—";
            return v.ToString(unit == " MB" ? "F0" : "F2") + unit;
        }
    }
}
