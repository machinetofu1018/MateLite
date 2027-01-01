using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using MateLite.Core;

namespace MateLite.UI {
    public sealed class MainWindow : Window {
        public const string AppTitle = "伴侣轻跑 · MateLite 0.7.0 预览版";
        public AppConfig Config { get; private set; }
        public CpuTopologyInfo Topology { get; private set; }
        public bool IsIsolationRunning { get { return isolator.IsRunning; } }
        public bool IsTelemetryAllocated { get { return telemetry != null; } }
        internal bool IsMonitoring { get { return pollTimer.IsEnabled || pipeline != null || telemetry != null; } }
        internal bool HasIsolationTargets { get { return BuildPolicy().HasTargets; } }
        public bool IsIsolationEffectivelyActive {
            get {
                var st = isolator.LastStatus;
                return isolator.IsRunning && st != null && st.Active && st.IsolatedProcesses > 0;
            }
        }
        bool syncingWorker;
        bool togglingWorker;
        bool wasWorkerRunning;
        bool homeSamplingPaused;
        bool updatingDebugSwitch;
        readonly bool isTestMode;
        BenchmarkHotkey benchmarkKey;
        internal string BenchmarkHotkeyText { get { return benchmarkKey == null ? BenchmarkHotkey.Hint : benchmarkKey.Text; } }
        internal bool HasBenchmarkHotkey { get { return benchmarkKey != null && benchmarkKey.Active; } }

        readonly IsolatorClient isolator = new IsolatorClient();
        TelemetryEngine telemetry; // Lazily created ONLY when DebugMode == true (zero PDH/NVML cost in Clean Mode!)
        TelemetryEngine homeSampleInFlight;
        bool resetHomeBaseline;
        volatile PipelineDiagnostics pipeline;
        bool updatingPipeline;
        readonly DispatcherTimer pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        // Only a manually started worker needs IPC status checks. Never sample from this timer.
        readonly DispatcherTimer workerTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };

        readonly Grid contentDeck = new Grid();
        readonly Button[] navButtons = new Button[4];
        readonly TextBlock[] navIcons = new TextBlock[4];
        readonly TextBlock[] navLabels = new TextBlock[4];
        Ellipse sidebarDot;
        TextBlock sidebarStatus, toastTitle, toastBody;
        CheckBox debugModeSwitch;
        Border toastCard;
        DispatcherTimer toastTimer;

        public HomePage Home { get; private set; }
        public TunePage Tune { get; private set; }
        public VerifyPage Verify { get; private set; }
        internal PipelinePage Pipeline { get; private set; }
        int currentPage;

        Forms.NotifyIcon tray;
        Forms.ContextMenuStrip trayMenu;
        Forms.ToolStripItem trayVerifyItem;
        System.Drawing.Icon trayIcon;
        WindowState savedState = WindowState.Normal;
        bool exiting;

        public MainWindow(bool testMode = false) {
            isTestMode = testMode;
            Config = AppPaths.LoadConfig();
            Topology = CpuTopology.Detect();

            Title = AppTitle;
            FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
            Background = Theme.Brush(Theme.Bg);
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Width = Math.Min(1160, SystemParameters.WorkArea.Width * 0.90);
            Height = Math.Min(820, SystemParameters.WorkArea.Height * 0.88);
            MinWidth = 960;
            MinHeight = 640;

            WindowChrome.SetWindowChrome(this, new WindowChrome {
                CaptionHeight = 46,
                CornerRadius = new CornerRadius(0),
                GlassFrameThickness = new Thickness(0),
                ResizeBorderThickness = new Thickness(6)
            });

            BitmapFrame ico = null;
            try {
                using (var s = typeof(MainWindow).Assembly.GetManifestResourceStream("logo.ico")) {
                    if (s != null) ico = BitmapDecoder.Create(s, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames.Last();
                }
            } catch { }
            if (ico != null) Icon = ico;

            BuildLayout();
            SetupTray();
            ApplyDebugMode(Config.DebugMode, false);

            pollTimer.Tick += delegate { PollTick(); };
            workerTimer.Tick += delegate { CheckWorker(); };
            Loaded += delegate {
                SyncBenchmarkHotkey();
                if (!testMode) {
                    var rec = CoreIsolator.RecoverOrphanedEntries();
                    if (!rec.IsClean) ShowToast("检测到未还原的残留调度", "上次异常退出残留未还原项（" + rec.UnresolvedProcesses + "），请检查权限或重启伴侣。", true);
                }
                if (Config.DebugMode) PollTick();
                UpdatePollTimerState();
            };
            StateChanged += delegate {
                if (WindowState == WindowState.Minimized) MarkHomePaused();
                else if (currentPage == 0 && homeSamplingPaused && Config.DebugMode) ResumeHomeBaseline();
            };
            Closed += delegate {
                exiting = true;
                ReleaseBenchmarkHotkey();
                pollTimer.Stop();
                workerTimer.Stop();
                isolator.Dispose();
                DisposeTelemetry();
                DisposeTray();
            };
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e) {
            base.OnClosing(e);
            if (!e.Cancel) ReleaseBenchmarkHotkey();
        }

        void ReleaseBenchmarkHotkey() {
            if (benchmarkKey == null) return;
            benchmarkKey.Dispose();
            benchmarkKey = null;
        }

        void SyncBenchmarkHotkey() {
            if (!Config.DebugMode || exiting || isTestMode) {
                ReleaseBenchmarkHotkey();
            } else if (benchmarkKey == null && IsLoaded) {
                var source = PresentationSource.FromVisual(this) as HwndSource;
                if (source != null && !source.IsDisposed) {
                    benchmarkKey = new BenchmarkHotkey(source, () => {
                        var registration = benchmarkKey;
                        // Dispatch after WndProc and ignore a queued message after debug mode changes.
                        Dispatcher.BeginInvoke(new Action(() => {
                            if (!exiting && Config.DebugMode && registration == benchmarkKey && HasBenchmarkHotkey)
                                Verify.ToggleFromHotkey();
                        }));
                    });
                }
            }
            Verify.UpdateHotkeyHint();
        }

        void BuildLayout() {
            var rootGrid = new Grid { Background = Theme.Brush(Theme.Bg) };
            rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(238) });
            rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Left Sidebar — calm, airy, borderless sections
            var sidebarBorder = new Border {
                Background = Theme.Brush(Theme.SidebarBg),
                BorderBrush = Theme.Brush(Theme.BorderSoft),
                BorderThickness = new Thickness(0, 0, 1, 0)
            };
            var sideDock = new DockPanel { Margin = new Thickness(16, 22, 16, 20) };

            // Brand Lockup
            var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 32) };
            var logoBox = new Border {
                Width = 38, Height = 38,
                CornerRadius = new CornerRadius(11),
                Background = Theme.Grad("#38BDF8", "#6366F1", 45),
                Margin = new Thickness(0, 0, 12, 0),
                Child = Theme.Glyph(0xE945, "#FFFFFF", 18)
            };
            brand.Children.Add(logoBox);
            var bt = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            bt.Children.Add(Theme.Text("伴侣轻跑", 17.5, Theme.Ink, true));
            var verRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
            verRow.Children.Add(Theme.Text("MateLite", 12, Theme.Subtle, true));
            var vPill = Theme.Pill("0.7.0", Theme.CyanSoft, Theme.Cyan, 11);
            vPill.Margin = new Thickness(7, 0, 0, 0);
            vPill.Padding = new Thickness(7, 1, 7, 1);
            verRow.Children.Add(vPill);
            bt.Children.Add(verRow);
            brand.Children.Add(bt);
            DockPanel.SetDock(brand, Dock.Top);
            sideDock.Children.Add(brand);

            // Bottom Minimal Area (Hairline divider + Debug toggle + Quiet status)
            var bottomStack = new StackPanel { Margin = new Thickness(6, 0, 6, 0) };
            bottomStack.Children.Add(new Border { Height = 1, Background = Theme.Brush(Theme.BorderSoft), Margin = new Thickness(0, 0, 0, 14) });

            var dbgRow = new DockPanel { Margin = new Thickness(2, 0, 2, 14) };
            debugModeSwitch = Theme.Switch("", Config.DebugMode, v => {
                if (updatingDebugSwitch) return;
                SetDebugMode(v, true);
            });
            DockPanel.SetDock(debugModeSwitch, Dock.Right);
            dbgRow.Children.Add(debugModeSwitch);
            dbgRow.Children.Add(Theme.Text("调试模式", 14, Theme.InkSoft, true));
            bottomStack.Children.Add(dbgRow);

            var statusRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 2, 0) };
            sidebarDot = new Ellipse { Width = 8, Height = 8, Fill = Theme.Brush(Theme.Subtle), Margin = new Thickness(0, 0, 8, 0) };
            sidebarStatus = Theme.Text("Windows 默认调度", 13, Theme.Muted, true);
            statusRow.Children.Add(sidebarDot);
            statusRow.Children.Add(sidebarStatus);
            bottomStack.Children.Add(statusRow);

            DockPanel.SetDock(bottomStack, Dock.Bottom);
            sideDock.Children.Add(bottomStack);

            // Navigation Pills (Generous 15px font, clean rounded fill)
            var navStack = new StackPanel();
            string[] labels = { "轻跑控制台", "优化配置", "60 秒评测", "捕获体检" };
            int[] glyphs = { 0xE80F, 0xE713, 0xE9D2, 0xE714 };
            foreach (int i in new[] { 0, 1, 3, 2 }) {
                int idx = i;
                var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var ic = Theme.Glyph(glyphs[i], Theme.Muted, 16);
                ic.Width = 22;
                ic.Margin = new Thickness(0, 0, 12, 0);
                navIcons[i] = ic;
                row.Children.Add(ic);

                var lbl = Theme.Text(labels[i], 15, Theme.InkSoft, true);
                navLabels[i] = lbl;
                row.Children.Add(lbl);

                var b = new Button {
                    Content = row,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(14, 12, 14, 12),
                    Margin = new Thickness(0, 0, 0, 6),
                    Cursor = System.Windows.Input.Cursors.Hand,
                    BorderThickness = new Thickness(0),
                    Template = BuildNavTemplate()
                };
                b.Click += delegate { Navigate(idx); };
                navButtons[i] = b;
                navStack.Children.Add(b);
            }
            sideDock.Children.Add(navStack);
            sidebarBorder.Child = sideDock;
            Grid.SetColumn(sidebarBorder, 0);
            rootGrid.Children.Add(sidebarBorder);

            // Right Pane
            var rightGrid = new Grid { Background = Theme.Brush(Theme.Bg) };
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(46) });
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Minimal Top Chrome Bar
            var capBorder = new Border {
                Background = Theme.Brush(Theme.Bg),
                Padding = new Thickness(32, 0, 12, 0)
            };
            var cap = new DockPanel();
            var winBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            winBtns.Children.Add(CaptionIcon(0xE896, "收进系统托盘后台运行", FoldToTray));
            winBtns.Children.Add(CaptionIcon(0xE921, "最小化", () => WindowState = WindowState.Minimized));
            winBtns.Children.Add(CaptionIcon(0xE922, "最大化 / 还原", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized));
            winBtns.Children.Add(CaptionIcon(0xE8BB, "退出并还原调度", Close));
            DockPanel.SetDock(winBtns, Dock.Right);
            cap.Children.Add(winBtns);

            string shortCpu = (Topology.BrandName ?? "").Replace(" 8-Core Processor", "").Replace(" 16-Core Processor", "").Replace(" Processor", "").Trim();
            cap.Children.Add(Theme.Text(shortCpu, 12.5, Theme.Subtle));
            capBorder.Child = cap;
            Grid.SetRow(capBorder, 0);
            rightGrid.Children.Add(capBorder);

            // Keep the diagnostic view empty until Debug Mode is enabled.
            Home = new HomePage(this);
            Tune = new TunePage(this);
            Verify = new VerifyPage(this);
            contentDeck.Children.Add(Home.Root);
            contentDeck.Children.Add(Tune.Root);
            contentDeck.Children.Add(Verify.Root);
            contentDeck.Children.Add(new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch });
            Grid.SetRow(contentDeck, 1);
            rightGrid.Children.Add(contentDeck);

            // Floating Toast
            var toastStack = new StackPanel();
            toastTitle = Theme.Text("", 14, Theme.Emerald, true);
            toastBody = Theme.Text("", 13, Theme.InkSoft);
            toastBody.Margin = new Thickness(0, 4, 0, 0);
            toastStack.Children.Add(toastTitle);
            toastStack.Children.Add(toastBody);
            toastCard = new Border {
                Child = toastStack,
                Background = Theme.Brush(Theme.CardAltBg),
                BorderBrush = Theme.Brush(Theme.Emerald),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(18, 13, 18, 13),
                MaxWidth = 480,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 28, 24),
                Visibility = Visibility.Collapsed,
                Opacity = 0,
                IsHitTestVisible = false
            };
            Grid.SetRow(toastCard, 1);
            rightGrid.Children.Add(toastCard);

            Grid.SetColumn(rightGrid, 1);
            rootGrid.Children.Add(rightGrid);
            Content = rootGrid;

            Navigate(0);
        }

        public void SetDebugMode(bool enabled, bool showToast = true) {
            if (!enabled && Verify != null && Verify.IsRunning) {
                updatingDebugSwitch = true;
                try { debugModeSwitch.IsChecked = true; } finally { updatingDebugSwitch = false; }
                ShowToast("请先停止评测", "当前正在进行 60 秒收益验证，请先停止后再关闭调试模式。", true);
                return;
            }
            Config.DebugMode = enabled;
            SaveConfig();
            ApplyDebugMode(enabled, showToast);
        }

        void ApplyDebugMode(bool enabled, bool showToast) {
            updatingDebugSwitch = true;
            try { if (debugModeSwitch != null) debugModeSwitch.IsChecked = enabled; }
            finally { updatingDebugSwitch = false; }

            SyncBenchmarkHotkey();
            if (enabled) {
                if (telemetry == null) telemetry = new TelemetryEngine();
                if (pipeline == null && (!isTestMode || AppPaths.IsIsolatedRoot)) pipeline = new PipelineDiagnostics();
                if (Pipeline == null) {
                    Pipeline = new PipelinePage(this);
                    ((ContentControl)contentDeck.Children[3]).Content = Pipeline.Root;
                }
                navLabels[0].Text = "监控与隔离";
                navButtons[2].Visibility = navButtons[3].Visibility = Visibility.Visible;
            } else {
                DisposeTelemetry();
                navLabels[0].Text = "轻跑控制台";
                navButtons[2].Visibility = navButtons[3].Visibility = Visibility.Collapsed;
                if (currentPage >= 2) Navigate(0);
            }

            if (trayVerifyItem != null) trayVerifyItem.Visible = enabled;
            Home.SetDebugMode(enabled);
            Tune.SetDebugMode(enabled);
            UpdatePollTimerState();

            if (enabled && currentPage == 0 && !isTestMode) {
                ResumeHomeBaseline();
                PollTick();
            }

            if (showToast) {
                ShowToast(
                    enabled ? "已开启调试模式" : "已切回极简零监控模式",
                    enabled ? "已开启实时曲线、捕获体检与 60 秒评测。" : "已停止后台采样和日志读取，释放监控句柄。",
                    false);
            }
        }

        void DisposeTelemetry() {
            pipeline = null;
            Pipeline = null;
            ((ContentControl)contentDeck.Children[3]).Content = null;
            if (telemetry != null) {
                // An in-flight read owns its native handles until it completes.
                if (homeSampleInFlight != telemetry) telemetry.Dispose();
                telemetry = null;
            }
        }

        void UpdatePollTimerState() {
            pollTimer.IsEnabled = !isTestMode && !exiting && Config.DebugMode;
            workerTimer.IsEnabled = !isTestMode && !exiting && (isolator.IsRunning || wasWorkerRunning);
        }

        Button CaptionIcon(int glyph, string tip, Action act) {
            var b = new Button {
                Content = Theme.Glyph(glyph, Theme.Muted, 12),
                ToolTip = tip,
                Width = 40, Height = 32,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            WindowChrome.SetIsHitTestVisibleInChrome(b, true);
            b.Click += delegate { act(); };
            return b;
        }

        static ControlTemplate BuildNavTemplate() {
            var tpl = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            bd.AppendChild(cp);
            tpl.VisualTree = bd;
            return tpl;
        }

        void MarkHomePaused() {
            if (homeSamplingPaused) return;
            homeSamplingPaused = true;
            if (Home != null) Home.NotifySamplingPaused();
        }

        void ResumeHomeBaseline() {
            homeSamplingPaused = false;
            resetHomeBaseline = true;
            if (Home != null) Home.NotifySamplingPaused();
        }

        public void Navigate(int index) {
            if (index < 0 || index >= navButtons.Length || (index >= 2 && !Config.DebugMode)) index = 0;
            if (currentPage == 0 && index != 0) MarkHomePaused();
            bool returningHome = (currentPage != 0 && index == 0);
            currentPage = index;
            for (int i = 0; i < navButtons.Length; i++) {
                bool active = (i == index);
                contentDeck.Children[i].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                navButtons[i].Background = Theme.Brush(active ? Theme.CardAltBg : Theme.SidebarBg);
                navIcons[i].Foreground = Theme.Brush(active ? Theme.Cyan : Theme.Muted);
                navLabels[i].Foreground = Theme.Brush(active ? Theme.Ink : Theme.Muted);
            }
            if (returningHome && Config.DebugMode) ResumeHomeBaseline();
            if (index == 0 && !Config.DebugMode) Home.RefreshCleanOverview();
            if (index == 1) Tune.RefreshAudits();
            if (index == 2) {
                Verify.ReloadHistory();
                if (Config.DebugMode && !isTestMode && !Verify.IsRunning) Verify.RefreshPreflight();
            }
            if (index == 3) RefreshPipeline();
        }

        public void NavigateToTuneTab(int tabIndex) {
            Navigate(1);
            Tune.SelectTab(tabIndex);
        }

        public void SaveConfig() { AppPaths.SaveConfig(Config); }

        public void RefreshAll() {
            Tune.RefreshAudits();
            Home.RefreshCleanOverview();
            if (Config.DebugMode) PollTick();
        }

        IsolationPolicy BuildPolicy() {
            return IsolationPolicy.FromConfig(Config, Topology);
        }

        public async void SyncWorkerPolicy() {
            if (!isolator.IsRunning) { Home.UpdateIsolation(false, null); return; }
            if (togglingWorker) return;
            if (!HasIsolationTargets) { ToggleIsolation(); return; }
            if (syncingWorker) return;
            syncingWorker = true;
            try {
                var st = await isolator.SyncAsync(BuildPolicy(), 1200);
                if (!togglingWorker) UpdateIsolationUi(isolator.IsRunning, st);
            } finally { syncingWorker = false; }
        }

        public async void ToggleIsolation() {
            if (togglingWorker) return;
            togglingWorker = true;
            try {
                if (isolator.IsRunning || wasWorkerRunning) {
                    bool ok = await isolator.StopAsync();
                    var stopSt = isolator.LastStatus;
                    if (isolator.IsRunning) {
                        wasWorkerRunning = true;
                        UpdateIsolationUi(true, new IsolationStatus {
                            State = "隔离进程未确认退出",
                            Errors = 1,
                            FullyRestored = false,
                            Detail = "停止超时，后台隔离进程仍存活，已锁定状态防止重复拉起。"
                        });
                        ShowToast("隔离进程未能确认退出", "后台隔离进程仍存活，请等待其退出或在任务管理器核实后再操作。", true);
                    } else {
                        wasWorkerRunning = false;
                        UpdateIsolationUi(false, null);
                        // A-H10: Distinguish exact restoration vs preserved external modifications vs unconfirmed failure!
                        int preservedExt = stopSt != null ? stopSt.PreservedExternalCount : 0;
                        if (!ok) {
                            ShowToast("还原未完全确认", "部分进程或 Job 限速未能验证还原，请检查残留权限或重启伴侣。", true);
                        } else if (preservedExt > 0) {
                            ShowToast("核心隔离已停止", string.Format("已解除隔离管理，并保留 {0} 处外部工具修改的调度设置。", preservedExt), false);
                        } else {
                            ShowToast("核心隔离已停止", "已回读验证并还原受控进程的调度状态与限速。", false);
                        }
                    }
                    UpdatePollTimerState();
                    return;
                }
                if (!HasIsolationTargets) {
                    NavigateToTuneTab(0);
                    return;
                }
                bool elevate = Config.WorkerAsAdmin;
                if (!elevate && CoreIsolator.NeedsElevationForMate()) {
                    var ans = MessageBox.Show(this,
                        "检测到直播伴侣以更高权限运行，Windows 拒绝普通权限调整其核心隔离。\n是否仅为后台隔离进程请求管理员权限？",
                        "需要隔离权限", MessageBoxButton.OKCancel, MessageBoxImage.Information);
                    if (ans != MessageBoxResult.OK) return;
                    elevate = true;
                }
                Exception startErr = null;
                try {
                    await isolator.StartAsync(BuildPolicy(), elevate);
                    wasWorkerRunning = true;
                    var st = await isolator.SyncAsync(BuildPolicy(), 1500);
                    UpdateIsolationUi(isolator.IsRunning, st);
                    UpdatePollTimerState();
                    string startMsg = st != null && st.IsolatedProcesses > 0
                        ? "已隔离 " + st.IsolatedProcesses + " 个后台进程。"
                        : "后台隔离引擎已就绪（" + (st != null ? st.State : "等待目标") + "）。";
                    ShowToast("核心隔离已启动", startMsg, false);
                } catch (Exception ex) {
                    startErr = ex;
                }
                if (startErr != null) {
                    await isolator.StopAsync();
                    wasWorkerRunning = isolator.IsRunning;
                    UpdateIsolationUi(isolator.IsRunning, isolator.IsRunning ? isolator.LastStatus : null);
                    UpdatePollTimerState();
                    ShowToast("未能开启核心隔离", startErr.Message, true);
                }
            } finally { togglingWorker = false; }
        }

        public void SafeLaunch() {
            string msg = MateOptimizer.SafeLaunchSequence(Config.UseLive2D, Config.LimitVtsWindow720p);
            ShowToast("安全启动完成", msg, false);
        }

        void UpdateIsolationUi(bool running, IsolationStatus st) {
            Home.UpdateIsolation(running, st);
            if (!running) {
                sidebarDot.Fill = Theme.Brush(Theme.Subtle);
                sidebarStatus.Text = "Windows 默认调度";
                sidebarStatus.Foreground = Theme.Brush(Theme.Muted);
            } else {
                bool warn = st != null && ((st.Errors > 0 && st.IsolatedProcesses == 0) || !st.FullyRestored || st.ExternalConflicts > 0);
                sidebarDot.Fill = Theme.Brush(warn ? Theme.Amber : Theme.Emerald);
                sidebarStatus.Text = st != null ? st.State : "运行中";
                sidebarStatus.Foreground = Theme.Brush(warn ? Theme.Amber : Theme.Emerald);
            }
        }

        void CheckWorker() {
            if (isolator.IsRunning) {
                SyncWorkerPolicy();
            } else if (wasWorkerRunning && !togglingWorker) {
                wasWorkerRunning = false;
                var rec = CoreIsolator.RecoverOrphanedEntries();
                UpdateIsolationUi(false, null);
                UpdatePollTimerState();
                ShowToast("隔离后台进程已意外退出", rec.IsClean ? "已自动核对并还原残留状态。" : "仍有未确认还原项，请重启直播伴侣。", true);
            }

        }

        // The benchmark thread and the visible diagnostic page share one incremental reader.
        internal Task<PipelineSnapshot> ReadPipelineAsync(string gameProcess, bool live2D) {
            var reader = pipeline;
            if (reader == null || (isTestMode && !AppPaths.IsIsolatedRoot)) return Task.FromResult<PipelineSnapshot>(null);
            return Task.Run<PipelineSnapshot>(() => {
                lock (reader) {
                    if (reader != pipeline) return null;
                    try { return isTestMode ? reader.Read(gameProcess) : reader.ReadWithCamera(gameProcess, live2D); }
                    catch (Exception) {
                        // Preserve a reason without including raw log content or filesystem paths.
                        return new PipelineSnapshot { StatusText = "读取伴侣日志失败，未确认本次会话" };
                    }
                }
            });
        }

        internal async void RefreshPipeline() {
            if (isTestMode || exiting || updatingPipeline || currentPage != 3 || Pipeline == null) return;
            var page = Pipeline;
            string game = Config.GameProcess;
            bool live2D = Config.UseLive2D;
            updatingPipeline = true;
            try {
                var result = await ReadPipelineAsync(game, live2D);
                if (page == Pipeline && currentPage == 3 && game == Config.GameProcess && live2D == Config.UseLive2D)
                    page.Display(result, game);
            } finally { updatingPipeline = false; }
        }

        void PollTick() {
            if (!Config.DebugMode || telemetry == null || isTestMode) return;
            if (!IsVisible || WindowState == WindowState.Minimized) { MarkHomePaused(); return; }
            if (currentPage == 3) RefreshPipeline();
            if (currentPage == 0) {
                if (homeSamplingPaused) ResumeHomeBaseline();
                SampleHome();
            }
        }

        async void SampleHome() {
            if (homeSampleInFlight != null) return;
            var meter = homeSampleInFlight = telemetry;
            string game = Config.GameProcess;
            bool live = Config.UseLive2D;
            bool reset = resetHomeBaseline;
            resetHomeBaseline = false;
            TelemetrySnapshot snap = null;
            try {
                snap = await Task.Run(() => {
                    if (reset) meter.ResetBaselines();
                    return meter.Sample(game, live);
                });
            } catch (Exception) {
                resetHomeBaseline = true;
                if (meter == telemetry) ShowToast("采样暂不可用", "稍后将重新建立采样基线。", true);
            } finally {
                homeSampleInFlight = null;
                if (meter != telemetry) meter.Dispose();
            }
            if (meter == telemetry && !homeSamplingPaused && !resetHomeBaseline &&
                game == Config.GameProcess && live == Config.UseLive2D) Home.UpdateTelemetry(snap);
        }

        public void ShowToast(string title, string body, bool warning) {
            toastTitle.Text = title;
            toastTitle.Foreground = Theme.Brush(warning ? Theme.Amber : Theme.Emerald);
            toastBody.Text = body;
            toastCard.BorderBrush = Theme.Brush(warning ? Theme.Amber : Theme.Emerald);
            toastCard.Visibility = Visibility.Visible;
            toastCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));

            if (toastTimer == null) {
                toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.2) };
                toastTimer.Tick += delegate {
                    toastTimer.Stop();
                    var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(260));
                    fade.Completed += delegate { toastCard.Visibility = Visibility.Collapsed; };
                    toastCard.BeginAnimation(OpacityProperty, fade);
                };
            }
            toastTimer.Stop();
            toastTimer.Start();
        }

        void SetupTray() {
            try {
                using (var s = typeof(MainWindow).Assembly.GetManifestResourceStream("logo.ico")) {
                    if (s != null) trayIcon = new System.Drawing.Icon(s, 32, 32);
                }
                trayMenu = new Forms.ContextMenuStrip { ShowImageMargin = false };
                trayMenu.Items.Add("打开伴侣轻跑", null, (s, e) => Dispatcher.BeginInvoke(new Action(RestoreFromTray)));
                trayVerifyItem = trayMenu.Items.Add("60 秒评测", null, (s, e) => Dispatcher.BeginInvoke(new Action(() => { RestoreFromTray(); Navigate(2); })));
                trayVerifyItem.Visible = Config.DebugMode;
                trayMenu.Items.Add(new Forms.ToolStripSeparator());
                trayMenu.Items.Add("退出并还原调度", null, (s, e) => Dispatcher.BeginInvoke(new Action(Close)));
                tray = new Forms.NotifyIcon { Icon = trayIcon, Text = "伴侣轻跑 · MateLite 0.7.0", ContextMenuStrip = trayMenu };
                tray.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) Dispatcher.BeginInvoke(new Action(RestoreFromTray)); };
            } catch { }
        }

        public void FoldToTray() {
            MarkHomePaused();
            if (tray == null || exiting) { WindowState = WindowState.Minimized; return; }
            savedState = WindowState;
            tray.Visible = true;
            Hide();
        }

        public void RestoreFromTray() {
            if (exiting) return;
            if (!IsVisible) { Show(); WindowState = savedState; }
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            if (tray != null) tray.Visible = false;
            if (currentPage == 0 && Config.DebugMode) ResumeHomeBaseline();
            Activate();
            Focus();
        }

        void DisposeTray() {
            if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
            if (trayMenu != null) { trayMenu.Dispose(); trayMenu = null; }
            if (trayIcon != null) { trayIcon.Dispose(); trayIcon = null; }
        }

        public void SaveScreenshot(string pngPath) {
            UpdateLayout();
            var fe = (FrameworkElement)Content;
            var bmp = new RenderTargetBitmap((int)Math.Max(1, fe.ActualWidth), (int)Math.Max(1, fe.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bmp.Render(fe);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = File.Create(pngPath)) enc.Save(fs);
        }
    }
}
