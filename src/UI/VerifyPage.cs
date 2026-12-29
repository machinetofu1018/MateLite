using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using MateLite.Core;

namespace MateLite.UI {
    public sealed class VerifyPage {
        public ScrollViewer Root { get; private set; }
        readonly MainWindow host;

        Button modeLiveBtn, modeGameBtn, startBtn;
        TextBox labelBox;
        TextBlock progressText;
        Border progressBarFill;
        Grid progressBarGrid;
        ComboBox pickA, pickB;
        ContentControl chartHost;
        bool gameMode = false;
        CancellationTokenSource cts;
        List<BenchSummary> history = new List<BenchSummary>();
        bool bindingHistory;

        public VerifyPage(MainWindow owner) {
            host = owner;
            Build();
            ReloadHistory();
        }

        void Build() {
            var page = new StackPanel { Margin = new Thickness(26, 16, 26, 24) };

            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
            var openDir = Theme.ActionButton("打开报告目录", Theme.CardAltBg, Theme.InkSoft, () => {
                AppPaths.EnsureDirs();
                Process.Start(AppPaths.BenchmarkRoot);
            }, 14, 7);
            DockPanel.SetDock(openDir, Dock.Right);
            top.Children.Add(openDir);

            var titleBox = new StackPanel();
            titleBox.Children.Add(Theme.Text("60 秒收益验证", 22, Theme.Ink, true));
            titleBox.Children.Add(Theme.Text("时间加权精确采样 · 自动隔离切出后台污染 · 支持伴侣与 OBS 同口径公平对照", 12, Theme.Muted));
            top.Children.Add(titleBox);
            page.Children.Add(top);

            var ctrl = new StackPanel();
            var modeRow = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            startBtn = Theme.PrimaryButton("开始 60 秒验证", ToggleRun, 20, 9);
            DockPanel.SetDock(startBtn, Dock.Right);
            modeRow.Children.Add(startBtn);

            var modes = new StackPanel { Orientation = Orientation.Horizontal };
            modeLiveBtn = Theme.ActionButton("直播链路 60 秒（免游戏 / 可对比 OBS）", Theme.CyanSoft, Theme.Cyan, () => SetMode(false), 14, 7);
            modeLiveBtn.Margin = new Thickness(0, 0, 8, 0);
            modeGameBtn = Theme.ActionButton("游戏前台 60 秒（实战对比）", Theme.WellBg, Theme.Muted, () => SetMode(true), 14, 7);
            modes.Children.Add(modeLiveBtn);
            modes.Children.Add(modeGameBtn);
            modeRow.Children.Add(modes);
            ctrl.Children.Add(modeRow);

            var tagRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var tl = Theme.Text("本次备注：", 12.5, Theme.Muted);
            tl.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(tl, Dock.Left);
            tagRow.Children.Add(tl);
            labelBox = new TextBox {
                Background = Theme.Brush(Theme.WellBg),
                Foreground = Theme.Brush(Theme.Ink),
                CaretBrush = Theme.Brush(Theme.Cyan),
                BorderBrush = Theme.Brush(Theme.BorderHex),
                Padding = new Thickness(10, 6, 10, 6),
                FontSize = 13,
                Text = "优化后"
            };
            tagRow.Children.Add(labelBox);
            ctrl.Children.Add(tagRow);

            progressBarGrid = new Grid { Height = 6, Margin = new Thickness(0, 0, 0, 8) };
            progressBarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0, GridUnitType.Star) });
            progressBarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            progressBarFill = new Border { CornerRadius = new CornerRadius(3), Background = Theme.Grad("#38BDF8", "#10B981", 0) };
            Grid.SetColumn(progressBarFill, 0);
            progressBarGrid.Children.Add(progressBarFill);
            ctrl.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = Theme.Brush(Theme.WellBg), Child = progressBarGrid });

            progressText = Theme.Text("就绪：对比 OBS 时请分别单独运行 60 秒，固定 1080p60、HEVC NVENC 与相同画布素材。", 12, Theme.Muted);
            ctrl.Children.Add(progressText);
            page.Children.Add(Theme.Card(ctrl, 20, 16));

            var comp = new StackPanel();
            var cHead = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            var copyBtn = Theme.ActionButton("复制文字摘要", Theme.WellBg, Theme.InkSoft, CopyCurrentDiff, 12, 5);
            DockPanel.SetDock(copyBtn, Dock.Right);
            cHead.Children.Add(copyBtn);
            cHead.Children.Add(Theme.Text("可视化收益对比图（优化前 A vs 优化后 B）", 15.5, Theme.Ink, true));
            comp.Children.Add(cHead);

            var picks = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
            var la = Theme.Text("基线 A：", 12.5, Theme.Muted); la.Margin = new Thickness(0, 0, 6, 0);
            pickA = Theme.DarkComboBox(290); pickA.Margin = new Thickness(0, 0, 16, 4);
            pickA.SelectionChanged += delegate { UpdateDiff(); };
            var lb = Theme.Text("对比 B：", 12.5, Theme.Muted); lb.Margin = new Thickness(0, 0, 6, 0);
            pickB = Theme.DarkComboBox(290); pickB.Margin = new Thickness(0, 0, 8, 4);
            pickB.SelectionChanged += delegate { UpdateDiff(); };
            picks.Children.Add(la); picks.Children.Add(pickA);
            picks.Children.Add(lb); picks.Children.Add(pickB);
            comp.Children.Add(picks);

            chartHost = new ContentControl();
            var chartWell = Theme.Card(chartHost, 18, 16, Theme.WellBg, Theme.BorderSoft);
            chartWell.Margin = new Thickness(0);
            comp.Children.Add(chartWell);
            page.Children.Add(Theme.Card(comp, 20, 16));

            Root = Theme.DarkScroll(page);
        }

        public void PreviewComparison(BenchSummary a, BenchSummary b) {
            chartHost.Content = Charts.ComparisonChart(a, b);
        }

        void SetProgress(double frac) {
            frac = Math.Max(0, Math.Min(1, frac));
            progressBarGrid.ColumnDefinitions[0].Width = new GridLength(frac, GridUnitType.Star);
            progressBarGrid.ColumnDefinitions[1].Width = new GridLength(1.0 - frac, GridUnitType.Star);
        }

        void SetMode(bool isGame) {
            if (cts != null) return;
            gameMode = isGame;
            modeLiveBtn.Background = Theme.Brush(!isGame ? Theme.CyanSoft : Theme.WellBg);
            modeLiveBtn.Foreground = Theme.Brush(!isGame ? Theme.Cyan : Theme.Muted);
            modeGameBtn.Background = Theme.Brush(isGame ? Theme.CyanSoft : Theme.WellBg);
            modeGameBtn.Foreground = Theme.Brush(isGame ? Theme.Cyan : Theme.Muted);
            progressText.Text = isGame
                ? "游戏前台模式：切出游戏立即暂停并丢弃跨边界样本，切回后自动重置基线重新稳态采样。"
                : "直播链路模式：无需游戏或 RTSS，先预热建立基线，再连续时间加权采样 60 秒。";
        }

        async void ToggleRun() {
            if (cts != null) {
                cts.Cancel();
                startBtn.IsEnabled = false;
                progressText.Text = "正在停止并保存已采集数据…";
                return;
            }
            cts = new CancellationTokenSource();
            startBtn.Content = "停止验证";
            startBtn.Background = Theme.Brush(Theme.AmberSoft);
            startBtn.Foreground = Theme.Brush(Theme.Amber);
            modeLiveBtn.IsEnabled = modeGameBtn.IsEnabled = false;
            SetProgress(0);

            string label = labelBox.Text.Trim();
            string gameProc = host.Config.GameProcess;
            bool includeLive2D = host.Config.UseLive2D;

            try {
                var summary = await Task.Run(() => RunBenchmarkLoop(gameMode, gameProc, includeLive2D, label, cts.Token));
                if (summary != null && summary.Samples >= 3) {
                    BenchStorage.Save(summary);
                    ReloadHistory();
                    SetProgress(summary.EarlyStopped ? summary.DurationSeconds / 60.0 : 1.0);
                    host.ShowToast(summary.EarlyStopped ? "已保存提前终止记录" : "60 秒验证报告已保存",
                        string.Format("{0:F1} 秒 [{1}] · 链路 CPU {2} · 3D {3}",
                            summary.DurationSeconds, summary.StreamApp,
                            BenchStorage.Fmt(summary.StreamCpuTotal, "%"), BenchStorage.Fmt(summary.Stream3DTotal, "%")),
                        summary.EarlyStopped);
                    progressText.Text = string.Format("已完成 {0}（{1:F1} 秒 / {2} 点 / 覆盖率 {3:F0}%），下方柱状图已更新。",
                        summary.Id, summary.DurationSeconds, summary.Samples, summary.SampleCoverage * 100.0);
                } else {
                    SetProgress(0);
                    progressText.Text = "已取消（有效样本不足 3 个，未保存）。";
                }
            } catch (Exception ex) {
                progressText.Text = "验证中断：" + ex.Message;
            } finally {
                cts.Dispose();
                cts = null;
                startBtn.Content = "开始 60 秒验证";
                startBtn.Background = Theme.Grad("#38BDF8", "#60A5FA", 15);
                startBtn.Foreground = Theme.Brush(Theme.CyanInk);
                startBtn.IsEnabled = modeLiveBtn.IsEnabled = modeGameBtn.IsEnabled = true;
            }
        }

        sealed class WeightedSample {
            public double WeightSec;
            public TelemetrySnapshot Snap;
            public bool IsolationEffectivelyActive;
        }

        /// <summary>
        /// Strict foreground state machine with baseline resets on pause/resume, dynamic foreground PID binding,
        /// and monotonic dt time-weighted averaging (fixes H-10, M-12, M-13, M-15, M-16, L-05).
        /// </summary>
        BenchSummary RunBenchmarkLoop(bool needGameFg, string gameProc, bool live2d, string label, CancellationToken token) {
            int mySession = Process.GetCurrentProcess().SessionId;
            using (var meter = new TelemetryEngine())
            using (var rtss = new OptionalRtssReader(0)) {
                var samples = new List<WeightedSample>();
                double validSec = 0;
                bool baselineReady = false;
                bool isoStartedAny = host.IsIsolationRunning;

                while (!token.IsCancellationRequested && validSec < 60.0) {
                    int fgPid = 0;
                    bool fgNow = !needGameFg || TryGetForegroundGamePid(gameProc, mySession, out fgPid);
                    if (!needGameFg) fgPid = 0;

                    if (!fgNow) {
                        // H-10: background transition -> invalidate baseline & RTSS cursor immediately
                        if (baselineReady) {
                            meter.ResetBaselines();
                            rtss.ResetCursor();
                            baselineReady = false;
                        }
                        host.Dispatcher.BeginInvoke(new Action(() => {
                            progressText.Text = "等待切回游戏窗口（已暂停计时，切回后自动重置采样基线）…";
                        }));
                        Thread.Sleep(200);
                        continue;
                    }

                    // M-13: dynamically bind RTSS to the true foreground game PID
                    if (needGameFg) rtss.SetTargetPid(fgPid);

                    if (!baselineReady) {
                        // Establish fresh clean baseline AFTER foreground confirmed (H-10 & M-12)
                        meter.ResetBaselines();
                        meter.Sample(gameProc, live2d);
                        rtss.ResetCursor();
                        if (needGameFg) rtss.Poll(); // prime ring cursor
                        baselineReady = true;
                        host.Dispatcher.BeginInvoke(new Action(() => {
                            progressText.Text = "正在建立稳态采样基线…";
                        }));
                        Thread.Sleep(1000);
                        continue;
                    }

                    // Poll ~1.6s in fine 150ms slices, aborting sample immediately if game leaves foreground!
                    bool stayedFg = true;
                    for (int k = 0; k < 10 && !token.IsCancellationRequested; k++) {
                        int checkPid;
                        if (needGameFg && (!TryGetForegroundGamePid(gameProc, mySession, out checkPid) || checkPid != fgPid)) {
                            stayedFg = false;
                            break;
                        }
                        if (needGameFg) rtss.Poll();
                        Thread.Sleep(150);
                    }

                    if (!stayedFg || token.IsCancellationRequested) {
                        // Discard boundary-spanning interval completely (H-10)
                        meter.ResetBaselines();
                        rtss.ResetCursor();
                        baselineReady = false;
                        continue;
                    }

                    var snap = meter.Sample(gameProc, live2d);
                    // Re-confirm still foreground after sample completes
                    int postPid;
                    if (needGameFg && (!TryGetForegroundGamePid(gameProc, mySession, out postPid) || postPid != fgPid)) {
                        meter.ResetBaselines();
                        rtss.ResetCursor();
                        baselineReady = false;
                        continue;
                    }

                    double dt = snap.ElapsedDeltaSeconds;
                    if (dt > 0.2 && dt < 10.0) {
                        bool isoEff = host.IsIsolationEffectivelyActive;
                        if (host.IsIsolationRunning) isoStartedAny = true;
                        samples.Add(new WeightedSample { WeightSec = dt, Snap = snap, IsolationEffectivelyActive = isoEff });
                        validSec += dt;
                    }

                    double curSec = validSec;
                    int frames = rtss.FrameMs.Count;
                    host.Dispatcher.BeginInvoke(new Action(() => {
                        SetProgress(curSec / 60.0);
                        progressText.Text = string.Format("采集中… {0:F0} / 60 秒（{1} 个有效点{2}）",
                            Math.Min(60, curSec), samples.Count, frames > 0 ? " · RTSS " + frames + " 帧" : "");
                    }));
                }

                if (samples.Count < 3) return null;

                // Determine predominant StreamApp
                string streamApp = samples.GroupBy(x => x.Snap.StreamApp)
                    .OrderByDescending(g => g.Sum(x => x.WeightSec)).First().Key;

                double validPipeSec = samples.Where(x => x.Snap.PipelineCpuComplete).Sum(x => x.WeightSec);
                double activeIsoSec = samples.Where(x => x.IsolationEffectivelyActive).Sum(x => x.WeightSec);

                var s = new BenchSummary {
                    Id = DateTime.Now.ToString("yyyyMMdd-HHmmss"),
                    Timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    Mode = needGameFg ? "游戏前台 60 秒" : "直播链路 60 秒",
                    Label = label,
                    Game = needGameFg ? gameProc : "无游戏",
                    StreamApp = streamApp,
                    IsolationOn = isoStartedAny,
                    IsolationActiveRatio = validSec > 0 ? activeIsoSec / validSec : 0,
                    EarlyStopped = validSec < 55.0,
                    DurationSeconds = validSec,
                    Samples = samples.Count,
                    SampleCoverage = validSec > 0 ? validPipeSec / validSec : 0,
                    SystemCpu = WeightedAvg(samples, x => x.Snap.SystemCpu),
                    NvmlGpuActive = WeightedAvg(samples, x => x.Snap.NvmlGpuActive),
                    NvmlGpuEncode = WeightedAvg(samples, x => x.Snap.NvmlGpuEncode),
                    StreamCpuTotal = WeightedAvg(samples, x => x.Snap.StreamPipelineCpu),
                    Stream3DTotal = WeightedAvg(samples, x => x.Snap.StreamPipelineGpu3D),
                    MateUiCpu = WeightedCompAvg(samples, "mate_ui", c => c.CpuPercent),
                    MateUi3D = WeightedCompAvg(samples, "mate_ui", c => c.Gpu3DPercent),
                    MateUiMB = WeightedCompAvg(samples, "mate_ui", c => c.MemoryMB),
                    MediaSdkCpu = WeightedCompAvg(samples, "media_sdk", c => c.CpuPercent),
                    MediaSdk3D = WeightedCompAvg(samples, "media_sdk", c => c.Gpu3DPercent),
                    VtsCpu = WeightedCompAvg(samples, "vts", c => c.CpuPercent),
                    Vts3D = WeightedCompAvg(samples, "vts", c => c.Gpu3DPercent),
                    FaceCpu = WeightedCompAvg(samples, "face", c => c.CpuPercent),
                    Face3D = WeightedCompAvg(samples, "face", c => c.Gpu3DPercent),
                    ObsCpu = WeightedCompAvg(samples, "obs", c => c.CpuPercent),
                    Obs3D = WeightedCompAvg(samples, "obs", c => c.Gpu3DPercent),
                    DroppedAnomalyFrames = rtss.DroppedAnomalyFrames
                };

                if (rtss.FrameMs.Count >= 100) {
                    var ordered = rtss.FrameMs.OrderBy(x => x).ToArray();
                    s.FrameCount = ordered.Length;
                    double avgMs = ordered.Average();
                    s.AvgFps = avgMs > 0 ? 1000.0 / avgMs : -1;
                    int lowCount = Math.Max(1, ordered.Length / 100);
                    double lowAvgMs = ordered.Skip(ordered.Length - lowCount).Average();
                    s.Low1Fps = lowAvgMs > 0 ? 1000.0 / lowAvgMs : -1;
                    // L-05: Standard nearest-rank P99
                    s.P99FrameMs = BenchStorage.NearestRankPercentile(ordered, 0.99);
                    s.StallsOver33Ms = ordered.Count(x => x > 33.33);
                }
                return s;
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);

        static bool TryGetForegroundGamePid(string procName, int sessionId, out int pid) {
            pid = 0;
            if (string.IsNullOrWhiteSpace(procName)) return false;
            int fgPid;
            GetWindowThreadProcessId(GetForegroundWindow(), out fgPid);
            if (fgPid <= 0) return false;
            try {
                using (var p = Process.GetProcessById(fgPid)) {
                    if (p.SessionId == sessionId && string.Equals(p.ProcessName, procName, StringComparison.OrdinalIgnoreCase)) {
                        pid = fgPid;
                        return true;
                    }
                }
            } catch { }
            return false;
        }

        static double WeightedAvg(List<WeightedSample> list, Func<WeightedSample, double> sel) {
            double num = 0, den = 0;
            foreach (var item in list) {
                double v = sel(item);
                if (v >= 0 && !double.IsNaN(v)) { num += v * item.WeightSec; den += item.WeightSec; }
            }
            return den > 0 ? num / den : -1;
        }

        static double WeightedCompAvg(List<WeightedSample> list, string key, Func<ComponentMetrics, double> sel) {
            double num = 0, den = 0;
            foreach (var item in list) {
                var c = item.Snap.Components.FirstOrDefault(x => x.Key == key);
                if (c != null) {
                    double v = sel(c);
                    if (v >= 0 && !double.IsNaN(v)) { num += v * item.WeightSec; den += item.WeightSec; }
                }
            }
            return den > 0 ? num / den : -1;
        }

        public void ReloadHistory() {
            bindingHistory = true;
            try {
                history = BenchStorage.LoadAll();
                pickA.Items.Clear();
                pickB.Items.Clear();
                foreach (var h in history) {
                    string tag = h.EarlyStopped ? "短时" : string.Format("{0:F0}s", h.DurationSeconds);
                    string name = string.Format("{0} · [{1}] {2} ({3})",
                        h.Id, string.IsNullOrEmpty(h.StreamApp) ? "?" : h.StreamApp,
                        string.IsNullOrEmpty(h.Label) ? h.Mode : h.Label, tag);
                    pickA.Items.Add(name);
                    pickB.Items.Add(name);
                }
                if (history.Count >= 2) { pickA.SelectedIndex = 1; pickB.SelectedIndex = 0; }
                else if (history.Count == 1) { pickA.SelectedIndex = 0; pickB.SelectedIndex = 0; }
            } finally { bindingHistory = false; }
            UpdateDiff();
        }

        void UpdateDiff() {
            if (bindingHistory) return;
            if (history.Count < 2 || pickA.SelectedIndex < 0 || pickB.SelectedIndex < 0) {
                chartHost.Content = Charts.ComparisonChart(null, null);
                return;
            }
            chartHost.Content = Charts.ComparisonChart(history[pickA.SelectedIndex], history[pickB.SelectedIndex]);
        }

        void CopyCurrentDiff() {
            if (history.Count < 2 || pickA.SelectedIndex < 0 || pickB.SelectedIndex < 0) {
                host.ShowToast("暂无可复制对比", "请先完成两次 60 秒验证。", true);
                return;
            }
            Clipboard.SetText(BenchStorage.CompareText(history[pickA.SelectedIndex], history[pickB.SelectedIndex]));
            host.ShowToast("已复制文字对比报告", "可直接粘贴分享或留档。", false);
        }
    }
}
