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
        TextBlock progressText, preflightText, hotkeyText;
        Border progressBarFill;
        Grid progressBarGrid;
        ComboBox pickA, pickB;
        ContentControl chartHost;
        bool gameMode = true;
        internal bool GameModeSelected { get { return gameMode; } }
        string autoLabel = "";
        int checkRevision;
        internal const int WarmupSeconds = 5;
        internal Func<string, int, int> TestForegroundPid = null;
        CancellationTokenSource cts;
        public bool IsRunning { get { return cts != null; } }
        List<BenchSummary> history = new List<BenchSummary>();
        bool bindingHistory;

        public VerifyPage(MainWindow owner) {
            host = owner;
            Build();
        }

        void Build() {
            var page = new StackPanel { Margin = new Thickness(32, 12, 32, 24) };

            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
            var openDir = Theme.ActionButton("打开报告目录", Theme.CardAltBg, Theme.InkSoft, () => {
                AppPaths.EnsureDirs();
                Process.Start(AppPaths.BenchmarkRoot);
            }, 14, 7);
            DockPanel.SetDock(openDir, Dock.Right);
            top.Children.Add(openDir);

            var titleBox = new StackPanel();
            titleBox.Children.Add(Theme.Text("60 秒采样对比", 26, Theme.Ink, true));
            hotkeyText = Theme.Text("", 13, Theme.Muted);
            titleBox.Children.Add(hotkeyText);
            top.Children.Add(titleBox);
            page.Children.Add(top);

            var ctrl = new StackPanel();
            var modeRow = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            startBtn = Theme.PrimaryButton("开始 60 秒采样", ToggleRun, 20, 9);
            DockPanel.SetDock(startBtn, Dock.Right);
            modeRow.Children.Add(startBtn);

            var modes = new StackPanel { Orientation = Orientation.Horizontal };
            modeLiveBtn = Theme.ActionButton("直播链路 60 秒（免游戏 / 可对比 OBS）", Theme.CyanSoft, Theme.Cyan, () => SetMode(false), 14, 7);
            modeLiveBtn.Margin = new Thickness(0, 0, 8, 0);
            modeGameBtn = Theme.ActionButton("游戏前台 60 秒（实战对比）", Theme.WellBg, Theme.Muted, () => SetMode(true), 14, 7);
            modes.Children.Add(modeGameBtn);
            modeGameBtn.Margin = new Thickness(0, 0, 8, 0);
            modes.Children.Add(modeLiveBtn);
            modeRow.Children.Add(modes);
            ctrl.Children.Add(modeRow);

            preflightText = Theme.Text("开始前检查 RTSS、推流或录制、素材和面捕进程", 13, Theme.Muted);
            preflightText.Margin = new Thickness(0, 0, 0, 10);
            ctrl.Children.Add(preflightText);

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
                ToolTip = "自动填写本轮条件。手动输入会保留，清空后恢复自动填写。"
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

            progressText = Theme.Text("", 13, Theme.Muted);
            ctrl.Children.Add(progressText);
            page.Children.Add(Theme.Card(ctrl, 20, 16));

            var comp = new StackPanel();
            var cHead = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            var copyBtn = Theme.ActionButton("复制文字摘要", Theme.WellBg, Theme.InkSoft, CopyCurrentDiff, 12, 5);
            DockPanel.SetDock(copyBtn, Dock.Right);
            cHead.Children.Add(copyBtn);
            cHead.Children.Add(Theme.Text("两组记录可视化对比（A vs B）", 15.5, Theme.Ink, true));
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
            UpdateHotkeyHint();
            StyleMode();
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
            StyleMode();
            RefreshPreflight();
        }

        void StyleMode() {
            bool isGame = gameMode;
            modeLiveBtn.Background = Theme.Brush(!isGame ? Theme.CyanSoft : Theme.WellBg);
            modeLiveBtn.Foreground = Theme.Brush(!isGame ? Theme.Cyan : Theme.Muted);
            modeGameBtn.Background = Theme.Brush(isGame ? Theme.CyanSoft : Theme.WellBg);
            modeGameBtn.Foreground = Theme.Brush(isGame ? Theme.Cyan : Theme.Muted);
            progressText.Text = isGame
                ? "切回游戏后连续预热 5 秒。切出暂停，返回后重新预热。满载对照目标为整卡 75%–90%。"
                : "无需游戏和 RTSS。预热 5 秒后连续采样 60 秒，不记录游戏帧时间。";
        }

        internal void UpdateHotkeyHint() {
            hotkeyText.Text = host.BenchmarkHotkeyText + "   ·   预热 5 秒后采样，满 60 秒自动保存";
        }

        internal void ToggleFromHotkey() {
            if (host.Config.DebugMode) ToggleRun();
        }

        internal string ManualLabel {
            get { return labelBox.Text.Trim() == autoLabel ? "" : labelBox.Text.Trim(); }
        }

        internal void ShowCheck(BenchmarkCheck check) {
            preflightText.Text = check.Text;
            preflightText.Foreground = Theme.Brush(check.Warning ? Theme.Amber : Theme.Emerald);
            if (ManualLabel == "") labelBox.Text = autoLabel = check.Label;
        }

        internal async void RefreshPreflight() {
            if (IsRunning || !host.Config.DebugMode) return;
            int revision = ++checkRevision;
            string game = host.Config.GameProcess;
            bool live = host.Config.UseLive2D;
            bool foreground = gameMode;
            try {
                var check = await CheckOnce(game, live, foreground);
                if (revision == checkRevision && !IsRunning && host.Config.DebugMode &&
                    game == host.Config.GameProcess && live == host.Config.UseLive2D) ShowCheck(check);
            } catch {
                if (revision == checkRevision) preflightText.Text = "开测检查暂不可用，开始时会重试。";
            }
        }

        async Task<BenchmarkCheck> CheckOnce(string game, bool live, bool foreground) {
            var log = await host.ReadPipelineAsync(game, live).ConfigureAwait(false);
            return await Task.Run(() => BenchmarkCheck.Inspect(game, foreground, live, log, null, false)).ConfigureAwait(false);
        }

        async void ToggleRun() {
            if (cts != null) {
                if (cts.IsCancellationRequested) return;
                cts.Cancel();
                startBtn.IsEnabled = false;
                progressText.Text = "正在停止并保存已采集数据…";
                return;
            }
            if (!host.Config.DebugMode) return;
            if (host.Home.Capture.Busy) {
                host.ShowToast("正在检查捕获", "检查完成后再开始评测，避免窗口切换影响采样。", true);
                return;
            }
            checkRevision++;
            cts = new CancellationTokenSource();
            var token = cts.Token;
            startBtn.Content = "停止采样";
            startBtn.Background = Theme.Brush(Theme.AmberSoft);
            startBtn.Foreground = Theme.Brush(Theme.Amber);
            modeLiveBtn.IsEnabled = modeGameBtn.IsEnabled = false;
            labelBox.IsReadOnly = true;
            progressText.Text = "检查本次采样条件…";
            SetProgress(0);

            string label = ManualLabel;
            string gameProc = host.Config.GameProcess;
            bool includeLive2D = host.Config.UseLive2D;

            try {
                var check = await CheckOnce(gameProc, includeLive2D, gameMode);
                if (token.IsCancellationRequested) { progressText.Text = "已停止，未开始采样。"; return; }
                ShowCheck(check);
                if (check.Warning) host.ShowToast("请核对本轮条件", check.Text, true);
                var summary = await Task.Run(() => RunBenchmarkLoop(gameMode, gameProc, includeLive2D, label, token));
                if (summary != null && summary.Samples >= 3) {
                    BenchStorage.Save(summary);
                    ReloadHistory();
                    SetProgress(summary.EarlyStopped ? summary.DurationSeconds / 60.0 : 1.0);
                    host.ShowToast(summary.CancelledByUser || summary.EarlyStopped ? "已保存未满 60 秒记录" : "60 秒采样报告已保存",
                        string.Format("{0:F1} 秒 [{1}] · CPU 覆盖 {2:F0}% · 3D 覆盖 {3:F0}%",
                            summary.DurationSeconds, summary.StreamApp, summary.CpuCoverage * 100, summary.GpuCoverage * 100),
                        summary.CancelledByUser || summary.EarlyStopped);
                    progressText.Text = summary.GameRestarted ? "游戏进程已更换，本轮提前结束。请重新开始采样。"
                        : string.Format("已保存 {0}（{1:F1} 秒 / {2} 点），下方对比图已更新。", summary.Id, summary.DurationSeconds, summary.Samples);
                } else {
                    SetProgress(0);
                    progressText.Text = "已取消（有效样本不足 3 个，未保存）。";
                }
            } catch (Exception ex) {
                progressText.Text = "采样中断：" + ex.Message;
            } finally {
                cts.Dispose();
                cts = null;
                labelBox.IsReadOnly = false;
                startBtn.Content = "开始 60 秒采样";
                startBtn.Background = Theme.Grad("#38BDF8", "#60A5FA", 15);
                startBtn.Foreground = Theme.Brush(Theme.CyanInk);
                startBtn.IsEnabled = modeLiveBtn.IsEnabled = modeGameBtn.IsEnabled = true;
            }
        }

        internal sealed class WeightedSample {
            public double WeightSec;
            public TelemetrySnapshot Snap;
            public bool IsolationEffectivelyActive;
        }

        // UI work must never block the foreground sampler or change a slice's timing.
        void PostProgress(Action update) {
            host.Dispatcher.BeginInvoke(new Action(() => {
                if (cts != null && !cts.IsCancellationRequested) update();
            }));
        }

        // A fresh five seconds are required on each return. A separate cursor keeps
        // warm-up frames, discontinuities and reset counts out of the actual report.
        bool Warmup(bool foreground, string game, int session, int pid, CancellationToken token, out bool? frames) {
            frames = null;
            var elapsed = Stopwatch.StartNew();
            int lastCountdown = 0, drop = 0, nextProbeMs = 250;
            var before = new List<double>();
            using (var probe = new OptionalRtssReader(pid)) {
                if (foreground) probe.PollInto(null, ref drop);
                while (elapsed.Elapsed.TotalSeconds < WarmupSeconds) {
                    int current;
                    if (token.IsCancellationRequested || (foreground &&
                        (!TryGetForegroundGamePid(game, session, out current) || current != pid))) return false;
                    int left = WarmupSeconds - (int)elapsed.Elapsed.TotalSeconds;
                    if (left != lastCountdown && left > 0) {
                        lastCountdown = left;
                        PostProgress(() => progressText.Text = "正在预热 · 还剩 " + left + " 秒，本段不计入报告");
                    }
                    if (foreground && before.Count == 0 && elapsed.ElapsedMilliseconds >= nextProbeMs) {
                        probe.PollInto(before, ref drop);
                        nextProbeMs += 250;
                    }
                    if (token.WaitHandle.WaitOne(50)) return false;
                }
                if (foreground) frames = before.Count > 0;
                return true;
            }
        }

        /// <summary>
        /// Slice-transactional foreground state machine (fixes 高-11, 中-12, 中-13, 中-14, 低-01):
        /// RTSS frames are buffered per slice and ONLY committed alongside accepted resource samples.
        /// </summary>
        async Task<BenchSummary> RunBenchmarkLoop(bool needGameFg, string gameProc, bool live2d, string label, CancellationToken token) {
            int mySession;
            using (var self = Process.GetCurrentProcess()) mySession = self.SessionId;
            using (var meter = new TelemetryEngine())
            using (var rtss = new OptionalRtssReader(0)) {
                var samples = new List<WeightedSample>();
                var committedFrames = new List<double>();
                int committedDropped = 0;
                double validSec = 0;
                bool baselineReady = false;
                int lockedGamePid = 0;
                bool gameRestarted = false;
                bool isoStartedAny = host.IsIsolationRunning;
                PipelineSnapshot pipelineStart = null;
                BenchmarkCheck check = null;
                bool waiting = false;

                while (!token.IsCancellationRequested && validSec < 60.0) {
                    int fgPid = 0;
                    bool fgNow = !needGameFg || TryGetForegroundGamePid(gameProc, mySession, out fgPid);

                    if (!fgNow) {
                        if (baselineReady) {
                            meter.ResetBaselines();
                            rtss.ResetCursor();
                            baselineReady = false;
                        }
                        if (!waiting) PostProgress(() => progressText.Text = "等待目标游戏进入前台，随后预热 5 秒…");
                        waiting = true;
                        token.WaitHandle.WaitOne(150);
                        continue;
                    }
                    waiting = false;

                    // 高-11: Lock to single game PID once first foreground instance is observed; if PID changes, reset cleanly
                    if (needGameFg) {
                        if (lockedGamePid == 0) lockedGamePid = fgPid;
                        else if (fgPid != lockedGamePid) {
                            // Never combine committed slices from different game processes.
                            if (samples.Count > 0) {
                                if (samples.Count < 3) throw new InvalidOperationException("游戏进程已更换，样本不足，请重新开始采样。");
                                gameRestarted = true;
                                break;
                            }
                            lockedGamePid = fgPid;
                            meter.ResetBaselines();
                            rtss.SetTargetPid(fgPid);
                            baselineReady = false;
                        }
                        rtss.SetTargetPid(fgPid);
                    }

                    if (!baselineReady) {
                        meter.ResetBaselines();
                        var warm = meter.Sample(gameProc, live2d, fgPid);
                        rtss.ResetCursor();
                        bool? framesReady;
                        if (!Warmup(needGameFg, gameProc, mySession, fgPid, token, out framesReady)) continue;
                        // Never reuse an entry-page estimate as the actual start snapshot.
                        if (samples.Count == 0) {
                            pipelineStart = await host.ReadPipelineAsync(gameProc, live2d);
                            check = BenchmarkCheck.Inspect(gameProc, needGameFg, live2d, pipelineStart, framesReady,
                                warm.StreamApp == "OBS");
                            var checkedNow = check;
                            PostProgress(() => ShowCheck(checkedNow));
                        }
                        int checkPid;
                        if (token.IsCancellationRequested || (needGameFg &&
                            (!TryGetForegroundGamePid(gameProc, mySession, out checkPid) || checkPid != fgPid))) continue;
                        // 中-11: Re-establish CPU/GPU baseline AND advance RTSS cursor AFTER warmup completes so warmup never leaks into slice 1!
                        meter.ResetBaselines();
                        meter.Sample(gameProc, live2d, fgPid);
                        rtss.ResetCursor();
                        int postWarmDrop = 0;
                        if (needGameFg) rtss.PollInto(null, ref postWarmDrop);
                        if (needGameFg && (!TryGetForegroundGamePid(gameProc, mySession, out checkPid) || checkPid != fgPid)) continue;
                        PostProgress(() => progressText.Text = "预热结束，正在采样…");
                        baselineReady = true;
                        continue;
                    }

                    // H-R11: 50ms fine foreground polling + slice-local RTSS frame buffer
                    var sliceFrames = new List<double>();
                    int sliceDropped = 0;
                    bool stayedFg = true;
                    double remaining = Math.Max(0.3, 60.0 - validSec);
                    int steps = Math.Max(6, Math.Min(30, (int)Math.Ceiling(remaining / 0.05)));

                    for (int k = 0; k < steps && !token.IsCancellationRequested; k++) {
                        int checkPid;
                        if (needGameFg && (!TryGetForegroundGamePid(gameProc, mySession, out checkPid) || checkPid != fgPid)) {
                            stayedFg = false;
                            break;
                        }
                        Thread.Sleep(50);
                        if (needGameFg && (k % 3 == 2 || k == steps - 1)) rtss.PollInto(sliceFrames, ref sliceDropped);
                    }

                    if (!stayedFg || token.IsCancellationRequested) {
                        // Discard sliceFrames AND reset baselines (高-11)
                        meter.ResetBaselines();
                        rtss.ResetCursor();
                        baselineReady = false;
                        continue;
                    }

                    // Final tail poll right before post-foreground check so trailing frames are never missed (高-11)
                    if (needGameFg) rtss.PollInto(sliceFrames, ref sliceDropped);
                    var snap = meter.Sample(gameProc, live2d, fgPid);

                    int postPid;
                    if (needGameFg && (!TryGetForegroundGamePid(gameProc, mySession, out postPid) || postPid != fgPid)) {
                        meter.ResetBaselines();
                        rtss.ResetCursor();
                        baselineReady = false;
                        continue;
                    }

                    double dt = snap.ElapsedDeltaSeconds;
                    if (dt > 0.2 && dt < 10.0) {
                        // 中-11: Clamp final slice weight AND trim trailing RTSS frames consistently to the exact remaining window
                        double remainingTarget = 60.0 - validSec;
                        if (remainingTarget <= 0.001) break;
                        double clampedWeight = Math.Min(dt, remainingTarget);
                        bool isoEff = host.IsIsolationEffectivelyActive;
                        if (host.IsIsolationRunning) isoStartedAny = true;
                        samples.Add(new WeightedSample { WeightSec = clampedWeight, Snap = snap, IsolationEffectivelyActive = isoEff });
                        if (clampedWeight < dt && sliceFrames.Count > 0) {
                            double budgetMs = clampedWeight * 1000.0;
                            double accMs = 0;
                            foreach (double fms in sliceFrames) {
                                if (accMs + fms > budgetMs && accMs > 0) break;
                                committedFrames.Add(fms);
                                accMs += fms;
                            }
                        } else {
                            committedFrames.AddRange(sliceFrames);
                        }
                        committedDropped += sliceDropped;
                        validSec += clampedWeight;
                    }

                    double curSec = validSec;
                    int frames = committedFrames.Count;
                    int sampleCount = samples.Count;
                    PostProgress(() => {
                        SetProgress(curSec / 60.0);
                        progressText.Text = string.Format("采集中… {0:F0} / 60 秒（{1} 个有效点{2}）",
                            Math.Min(60, curSec), sampleCount, frames > 0 ? " · RTSS " + frames + " 帧" : "");
                    });
                }

                if (samples.Count < 3) return null;

                string streamApp = samples.GroupBy(x => x.Snap.StreamApp)
                    .OrderByDescending(g => g.Sum(x => x.WeightSec)).First().Key;
                bool hadMixed = samples.Any(x => x.Snap.StreamApp == "伴侣 + OBS");
                // H-R10: Detect sequential streaming app switch or mid-run exit!
                bool hadSwitch = StreamChanged(samples);
                double streamPresentSec = samples.Where(x => x.Snap.StreamApp == "伴侣" || x.Snap.StreamApp == "OBS").Sum(x => x.WeightSec);
                string adapter = samples.Select(x => x.Snap.GpuAdapterLuid).FirstOrDefault(x => !string.IsNullOrEmpty(x)) ?? "";

                double validCpuSec = samples.Where(x => x.Snap.PipelineCpuComplete).Sum(x => x.WeightSec);
                double validGpuSec = samples.Where(x => x.Snap.Pipeline3DComplete).Sum(x => x.WeightSec);
                double activeIsoSec = samples.Where(x => x.IsolationEffectivelyActive).Sum(x => x.WeightSec);
                bool cancelled = token.IsCancellationRequested;
                bool companionOnly = streamApp == "伴侣" && !hadMixed && !hadSwitch;
                var pipelineEnd = companionOnly && !gameRestarted ? await host.ReadPipelineAsync(gameProc, live2d) : null;
                bool adapterChanged = samples.Any(x => !string.IsNullOrEmpty(x.Snap.GpuAdapterLuid) &&
                    !string.Equals(adapter, x.Snap.GpuAdapterLuid, StringComparison.OrdinalIgnoreCase));

                var s = new BenchSummary {
                    Id = DateTime.Now.ToString("yyyyMMdd-HHmmss"),
                    Timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    Mode = needGameFg ? "游戏前台 60 秒" : "直播链路 60 秒",
                    Label = string.IsNullOrWhiteSpace(label) ? check.Label : label,
                    Preflight = check.Text,
                    Game = needGameFg || samples.Any(x => x.Snap.Components.Any(c => c.Key == "game" && c.Running)) ? gameProc : "无游戏",
                    Live2DEnabled = live2d,
                    StreamApp = streamApp,
                    HadMixedApps = hadMixed,
                    HadStreamAppSwitch = hadSwitch,
                    GameRestarted = gameRestarted,
                    GpuAdapterChanged = adapterChanged,
                    StreamAppPresentRatio = validSec > 0 ? streamPresentSec / validSec : 0,
                    GpuAdapterLuid = adapter,
                    IsolationOn = isoStartedAny,
                    IsolationActiveRatio = validSec > 0 ? activeIsoSec / validSec : 0,
                    CancelledByUser = cancelled,
                    EarlyStopped = gameRestarted || cancelled || validSec < 59.999,
                    DurationSeconds = validSec,
                    Samples = samples.Count,
                    CpuCoverage = validSec > 0 ? validCpuSec / validSec : 0,
                    GpuCoverage = validSec > 0 ? validGpuSec / validSec : 0,
                    SystemCpu = WeightedAvg(samples, x => x.Snap.SystemCpu),
                    NvmlGpuActive = WeightedAvg(samples, x => x.Snap.NvmlGpuActive),
                    NvmlGpuEncode = WeightedAvg(samples, x => x.Snap.NvmlGpuEncode),
                    StreamCpuTotal = WeightedAvg(samples, x => x.Snap.PipelineCpuComplete ? x.Snap.StreamPipelineCpu : -1),
                    Stream3DTotal = WeightedAvg(samples, x => x.Snap.Pipeline3DComplete ? x.Snap.StreamPipelineGpu3D : -1),
                    MateUiCpu = WeightedCompAvg(samples, "mate_ui", c => c.CpuSampleFailed ? -1 : c.CpuPercent),
                    MateUi3D = WeightedCompAvg(samples, "mate_ui", c => c.GpuSampleFailed ? -1 : c.Gpu3DPercent),
                    MateUiMB = WeightedCompAvg(samples, "mate_ui", c => c.MemoryMB),
                    MediaSdkCpu = WeightedCompAvg(samples, "media_sdk", c => c.CpuSampleFailed ? -1 : c.CpuPercent),
                    MediaSdk3D = WeightedCompAvg(samples, "media_sdk", c => c.GpuSampleFailed ? -1 : c.Gpu3DPercent),
                    VtsCpu = WeightedCompAvg(samples, "vts", c => c.CpuSampleFailed ? -1 : c.CpuPercent),
                    Vts3D = WeightedCompAvg(samples, "vts", c => c.GpuSampleFailed ? -1 : c.Gpu3DPercent),
                    FaceCpu = WeightedCompAvg(samples, "face", c => c.CpuSampleFailed ? -1 : c.CpuPercent),
                    Face3D = WeightedCompAvg(samples, "face", c => c.GpuSampleFailed ? -1 : c.Gpu3DPercent),
                    ObsCpu = WeightedCompAvg(samples, "obs", c => c.CpuSampleFailed ? -1 : c.CpuPercent),
                    Obs3D = WeightedCompAvg(samples, "obs", c => c.GpuSampleFailed ? -1 : c.Gpu3DPercent),
                    RtssResets = rtss.Resets,
                    DroppedAnomalyFrames = committedDropped
                };

                // 中-14: Require both sufficient frame count AND >=10s frame time span coverage
                if (committedFrames.Count > 0) {
                    s.FrameCount = committedFrames.Count;
                    s.FrameTimeSpanSeconds = committedFrames.Sum() / 1000.0;
                    if (committedFrames.Count >= 100 && s.FrameTimeSpanSeconds >= 10.0) {
                        var ordered = committedFrames.OrderBy(x => x).ToArray();
                        double avgMs = ordered.Average();
                        s.AvgFps = avgMs > 0 ? 1000.0 / avgMs : -1;
                        int lowCount = Math.Max(1, ordered.Length / 100);
                        double lowAvgMs = ordered.Skip(ordered.Length - lowCount).Average();
                        s.Low1Fps = lowAvgMs > 0 ? 1000.0 / lowAvgMs : -1;
                        s.P99FrameMs = BenchStorage.NearestRankPercentile(ordered, 0.99);
                        s.StallsOver33Ms = ordered.Count(x => x > 33.33);
                    }
                }
                if (companionOnly) {
                    int measuredPid = samples[0].Snap.MediaServerPid;
                    s.PipelineStart = MatchLog(pipelineStart, measuredPid, out s.PipelineStartIssue);
                    s.PipelineEnd = MatchLog(pipelineEnd, measuredPid, out s.PipelineEndIssue);
                    if ((IsCurrent(pipelineStart) && s.PipelineStart == null) || (IsCurrent(pipelineEnd) && s.PipelineEnd == null))
                        s.HadStreamAppSwitch = true;
                    if (gameRestarted) s.PipelineEndIssue = "游戏进程已更换";
                } else if (streamApp == "伴侣") {
                    s.PipelineStartIssue = s.PipelineEndIssue = "直播程序混跑、切换或重启";
                }
                if (s.PipelineStart != null && s.PipelineEnd != null && s.PipelineStart.SessionPid != s.PipelineEnd.SessionPid)
                    s.HadStreamAppSwitch = true;
                PopulateAttribution(s, samples);
                return s;
            }
        }

        static bool IsCurrent(PipelineSnapshot snapshot) {
            return snapshot != null && snapshot.HasLog && !snapshot.IsHistorical && !snapshot.IsCatchingUp;
        }

        internal static PipelineSnapshot MatchLog(PipelineSnapshot snapshot, int serverPid, out string reason) {
            reason = "";
            if (!IsCurrent(snapshot)) {
                reason = snapshot == null ? "日志读取不可用" : snapshot.StatusText;
                return null;
            }
            if (serverPid > 0 && snapshot.SessionPid != serverPid) {
                reason = "日志与本轮 MediaSDK 进程不匹配";
                return null;
            }
            return LiveLog(snapshot);
        }

        internal static PipelineSnapshot LiveLog(PipelineSnapshot snapshot) {
            if (!IsCurrent(snapshot)) return null;
            if (snapshot.Camera != null && !snapshot.Camera.IsCurrentSession) snapshot.Camera = null;
            return snapshot;
        }

        internal static bool StreamChanged(List<WeightedSample> samples) {
            return samples.Select(x => new { x.Snap.StreamApp, x.Snap.MediaServerPid, x.Snap.ObsPid })
                .Distinct().Skip(1).Any();
        }

        internal static void PopulateAttribution(BenchSummary s, List<WeightedSample> samples) {
            s.CpuLogicalProcessors = Environment.ProcessorCount;
            s.GameCpu = WeightedCompAvg(samples, "game", c => c.CpuSampleFailed ? -1 : c.CpuPercent);
            s.Game3D = WeightedCompAvg(samples, "game", c => c.GpuSampleFailed ? -1 : c.Gpu3DPercent);
            s.DwmCpu = WeightedCompAvg(samples, "dwm", c => c.CpuSampleFailed ? -1 : c.CpuPercent);
            s.Dwm3D = WeightedCompAvg(samples, "dwm", c => c.GpuSampleFailed ? -1 : c.Gpu3DPercent);
            s.AudioDgCpu = WeightedCompAvg(samples, "audiodg", c => c.CpuSampleFailed ? -1 : c.CpuPercent);
            s.SystemProcessCpu = WeightedCompAvg(samples, "system", c => c.CpuSampleFailed ? -1 : c.CpuPercent);
            s.RtssCpu = WeightedCompAvg(samples, "rtss", c => c.CpuSampleFailed ? -1 : c.CpuPercent);
            s.ToolCpu = WeightedAvg(samples, x => x.Snap.ToolCpu);
            s.OtherCpu = WeightedAvg(samples, x => x.Snap.OtherCpu);
            if (s.DurationSeconds > 0) {
                s.GameCpuCoverage = samples.Where(x => x.Snap.Components.Any(c => c.Key == "game" &&
                    !c.CpuSampleFailed && c.CpuPercent >= 0)).Sum(x => x.WeightSec) / s.DurationSeconds;
                s.OtherCpuCoverage = samples.Where(x => x.Snap.OtherCpu >= 0).Sum(x => x.WeightSec) / s.DurationSeconds;
                s.NvmlGpuCoverage = samples.Where(x => x.Snap.NvmlGpuActive >= 0).Sum(x => x.WeightSec) / s.DurationSeconds;
            }
            // All game threads combined. This can exceed the wall-clock frame time.
            s.GameCpuMsPerFrame = BenchStorage.GameCpuPerFrame(s);
            foreach (var key in samples.SelectMany(x => x.Snap.Components).Where(c => c.Running).Select(c => c.Key).Distinct()) {
                s.EngineLoads[key] = new EngineMetrics {
                    Gpu3DPercent = WeightedCompAvg(samples, key, c => c.GpuSampleFailed ? -1 : c.Gpu3DPercent),
                    GpuCopyPercent = WeightedCompAvg(samples, key, c => c.GpuCopyPercent),
                    GpuComputePercent = WeightedCompAvg(samples, key, c => c.GpuComputePercent),
                    GpuEncodePercent = WeightedCompAvg(samples, key, c => c.GpuEncodePercent),
                    GpuDecodePercent = WeightedCompAvg(samples, key, c => c.GpuDecodePercent)
                };
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);

        bool TryGetForegroundGamePid(string procName, int sessionId, out int pid) {
            pid = 0;
            if (string.IsNullOrWhiteSpace(procName)) return false;
            if (TestForegroundPid != null && AppPaths.IsIsolatedRoot) {
                pid = TestForegroundPid(procName, sessionId);
                return pid > 0;
            }
            int fgPid; GetWindowThreadProcessId(GetForegroundWindow(), out fgPid);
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
                    string tag = h.CancelledByUser ? "已取消" : (h.EarlyStopped ? "短时" : string.Format("{0:F0}s", h.DurationSeconds));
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
                host.ShowToast("暂无可复制对比", "请先完成两次 60 秒采样。", true);
                return;
            }
            Clipboard.SetText(BenchStorage.CompareText(history[pickA.SelectedIndex], history[pickB.SelectedIndex]));
            host.ShowToast("已复制文字对比报告", "可直接粘贴分享或留档。", false);
        }
    }
}
