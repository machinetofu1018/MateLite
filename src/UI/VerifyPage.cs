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
            titleBox.Children.Add(Theme.Text("直观量化优化前后 CPU / GPU 3D 降幅 · 免 RTSS 也能测，开启 RTSS 自动附带 1% Low", 12, Theme.Muted));
            top.Children.Add(titleBox);
            page.Children.Add(top);

            // Control card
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

            // Visual progress bar
            progressBarGrid = new Grid { Height = 6, Margin = new Thickness(0, 0, 0, 8) };
            progressBarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0, GridUnitType.Star) });
            progressBarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            progressBarFill = new Border { CornerRadius = new CornerRadius(3), Background = Theme.Grad("#38BDF8", "#10B981", 0) };
            Grid.SetColumn(progressBarFill, 0);
            progressBarGrid.Children.Add(progressBarFill);
            var barTrack = new Border { CornerRadius = new CornerRadius(3), Background = Theme.Brush(Theme.WellBg), Child = progressBarGrid };
            ctrl.Children.Add(barTrack);

            progressText = Theme.Text("就绪：对比 OBS 时请分别单独运行 60 秒，固定 1080p60、HEVC NVENC 与相同画布素材。", 12, Theme.Muted);
            ctrl.Children.Add(progressText);
            page.Children.Add(Theme.Card(ctrl, 20, 16));

            // Visual Comparison Chart Card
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
                ? "游戏前台模式：点击开始后切回游戏，切出自动暂停；如运行 RTSS 将自动记录均帧与 1% Low。"
                : "直播链路模式：无需游戏或 RTSS，连续采样 60 秒伴侣/VTS/OBS 真实 CPU 与 GPU 3D 消耗。";
        }

        async void ToggleRun() {
            if (cts != null) {
                cts.Cancel();
                startBtn.IsEnabled = false;
                progressText.Text = "正在停止并保存数据…";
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
            bool isoOn = host.IsIsolationRunning;

            try {
                var summary = await Task.Run(() => RunBenchmarkLoop(gameMode, gameProc, includeLive2D, isoOn, label, cts.Token));
                if (summary != null && summary.Samples >= 3) {
                    BenchStorage.Save(summary);
                    ReloadHistory();
                    SetProgress(1.0);
                    host.ShowToast("验证报告已保存", string.Format("共 {0:F1} 秒 · 链路 CPU {1} · 3D {2}",
                        summary.DurationSeconds, BenchStorage.Fmt(summary.StreamCpuTotal, "%"), BenchStorage.Fmt(summary.Stream3DTotal, "%")), false);
                    progressText.Text = string.Format("已完成 {0}（{1:F1} 秒 / {2} 点），下方柱状图已更新。",
                        summary.Id, summary.DurationSeconds, summary.Samples);
                } else {
                    SetProgress(0);
                    progressText.Text = "已取消（有效样本不足，未保存）。";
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

        BenchSummary RunBenchmarkLoop(bool needGameFg, string gameProc, bool live2d, bool isoOn, string label, CancellationToken token) {
            int targetPid = 0;
            if (needGameFg && !string.IsNullOrEmpty(gameProc)) {
                var ps = Process.GetProcessesByName(gameProc);
                if (ps.Length > 0) targetPid = ps[0].Id;
                foreach (var p in ps) p.Dispose();
            }

            using (var meter = new TelemetryEngine())
            using (var rtss = new OptionalRtssReader(targetPid)) {
                meter.Sample(gameProc, live2d);
                Thread.Sleep(900);
                var points = new List<TelemetrySnapshot>();
                double validSec = 0;
                var tick = Stopwatch.StartNew();

                while (!token.IsCancellationRequested && validSec < 60.0) {
                    bool fgOk = !needGameFg || IsForeground(gameProc);
                    double stepStart = tick.Elapsed.TotalSeconds;
                    for (int k = 0; k < 8 && !token.IsCancellationRequested; k++) {
                        if (needGameFg && fgOk) rtss.Poll();
                        Thread.Sleep(200);
                    }
                    double dt = tick.Elapsed.TotalSeconds - stepStart;
                    if (fgOk) {
                        points.Add(meter.Sample(gameProc, live2d));
                        validSec += dt;
                    }
                    double curSec = validSec;
                    int frames = rtss.FrameMs.Count;
                    host.Dispatcher.BeginInvoke(new Action(() => {
                        SetProgress(curSec / 60.0);
                        progressText.Text = fgOk
                            ? string.Format("采集中… {0:F0} / 60 秒（{1} 个有效点{2}）",
                                Math.Min(60, curSec), points.Count, frames > 0 ? " · RTSS " + frames + " 帧" : "")
                            : "等待切回游戏窗口（已暂停计时）…";
                    }));
                }

                if (points.Count < 3) return null;
                var s = new BenchSummary {
                    Id = DateTime.Now.ToString("yyyyMMdd-HHmmss"),
                    Timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    Mode = needGameFg ? "游戏前台 60 秒" : "直播链路 60 秒",
                    Label = label,
                    Game = gameProc,
                    IsolationOn = isoOn,
                    DurationSeconds = validSec,
                    Samples = points.Count,
                    SystemCpu = Avg(points.Select(x => x.SystemCpu)),
                    TotalGpu3D = Avg(points.Select(x => x.TotalGpu3D)),
                    TotalGpuEncode = Avg(points.Select(x => x.TotalGpuEncode)),
                    StreamCpuTotal = Avg(points.Select(x => x.StreamPipelineCpu)),
                    Stream3DTotal = Avg(points.Select(x => x.StreamPipelineGpu3D)),
                    MateUiCpu = CompAvg(points, "mate_ui", c => c.CpuPercent),
                    MateUi3D = CompAvg(points, "mate_ui", c => c.Gpu3DPercent),
                    MateUiMB = CompAvg(points, "mate_ui", c => c.MemoryMB),
                    MediaSdkCpu = CompAvg(points, "media_sdk", c => c.CpuPercent),
                    MediaSdk3D = CompAvg(points, "media_sdk", c => c.Gpu3DPercent),
                    VtsCpu = CompAvg(points, "vts", c => c.CpuPercent),
                    Vts3D = CompAvg(points, "vts", c => c.Gpu3DPercent),
                    FaceCpu = CompAvg(points, "face", c => c.CpuPercent),
                    Face3D = CompAvg(points, "face", c => c.Gpu3DPercent),
                    ObsCpu = CompAvg(points, "obs", c => c.CpuPercent),
                    Obs3D = CompAvg(points, "obs", c => c.Gpu3DPercent)
                };

                if (rtss.FrameMs.Count >= 100) {
                    var ordered = rtss.FrameMs.OrderBy(x => x).ToArray();
                    s.FrameCount = ordered.Length;
                    double avgMs = ordered.Average();
                    s.AvgFps = avgMs > 0 ? 1000.0 / avgMs : -1;
                    int lowCount = Math.Max(1, ordered.Length / 100);
                    double lowAvgMs = ordered.Skip(ordered.Length - lowCount).Average();
                    s.Low1Fps = lowAvgMs > 0 ? 1000.0 / lowAvgMs : -1;
                    s.P99FrameMs = ordered[Math.Min(ordered.Length - 1, (int)(ordered.Length * 0.99))];
                    s.StallsOver33Ms = ordered.Count(x => x > 33.33);
                }
                return s;
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);

        static bool IsForeground(string procName) {
            if (string.IsNullOrWhiteSpace(procName)) return false;
            int pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid);
            if (pid <= 0) return false;
            try { using (var p = Process.GetProcessById(pid)) return string.Equals(p.ProcessName, procName, StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        static double Avg(IEnumerable<double> vals) {
            var good = vals.Where(v => v >= 0 && !double.IsNaN(v)).ToArray();
            return good.Length == 0 ? -1 : good.Average();
        }

        static double CompAvg(List<TelemetrySnapshot> snaps, string key, Func<ComponentMetrics, double> sel) {
            var vals = new List<double>();
            foreach (var s in snaps) {
                var c = s.Components.FirstOrDefault(x => x.Key == key);
                if (c != null) { double v = sel(c); if (v >= 0 && !double.IsNaN(v)) vals.Add(v); }
            }
            return vals.Count == 0 ? -1 : vals.Average();
        }

        public void ReloadHistory() {
            bindingHistory = true;
            try {
                history = BenchStorage.LoadAll();
                pickA.Items.Clear();
                pickB.Items.Clear();
                foreach (var h in history) {
                    string name = string.Format("{0} · {1} ({2})", h.Id, string.IsNullOrEmpty(h.Label) ? h.Mode : h.Label, h.IsolationOn ? "隔离" : "未隔离");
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
