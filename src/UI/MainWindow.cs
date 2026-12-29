using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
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
        public const string AppTitle = "伴侣轻跑 · MateLite 0.6.4 预览版";
        public AppConfig Config { get; private set; }
        public CpuTopologyInfo Topology { get; private set; }
        public bool IsIsolationRunning { get { return isolator.IsRunning; } }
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

        readonly IsolatorClient isolator = new IsolatorClient();
        readonly TelemetryEngine telemetry = new TelemetryEngine();
        readonly DispatcherTimer pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };

        readonly Grid contentDeck = new Grid();
        readonly Button[] navButtons = new Button[3];
        readonly TextBlock[] navIcons = new TextBlock[3];
        readonly Border[] navIndicators = new Border[3];
        Ellipse sidebarDot;
        TextBlock sidebarStatus, toastTitle, toastBody;
        Border toastCard;
        DispatcherTimer toastTimer;

        public HomePage Home { get; private set; }
        public TunePage Tune { get; private set; }
        public VerifyPage Verify { get; private set; }
        int currentPage;

        Forms.NotifyIcon tray;
        Forms.ContextMenuStrip trayMenu;
        System.Drawing.Icon trayIcon;
        WindowState savedState = WindowState.Normal;
        bool exiting;

        public MainWindow(bool testMode = false) {
            Config = AppPaths.LoadConfig();
            Topology = CpuTopology.Detect();

            Title = AppTitle;
            FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
            Background = Theme.Brush(Theme.Bg);
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Width = Math.Min(1180, SystemParameters.WorkArea.Width * 0.92);
            Height = Math.Min(840, SystemParameters.WorkArea.Height * 0.90);
            MinWidth = 960;
            MinHeight = 640;

            WindowChrome.SetWindowChrome(this, new WindowChrome {
                CaptionHeight = 44,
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

            pollTimer.Tick += delegate { PollTick(); };
            Loaded += delegate {
                if (!testMode) {
                    var rec = CoreIsolator.RecoverOrphanedEntries();
                    if (!rec.IsClean) ShowToast("检测到未还原的残留调度", "上次异常退出残留未还原项（" + rec.UnresolvedProcesses + "），请检查权限或重启伴侣。", true);
                }
                PollTick();
                if (!testMode) pollTimer.Start();
            };
            StateChanged += delegate {
                if (WindowState == WindowState.Minimized) MarkHomePaused();
                else if (currentPage == 0 && homeSamplingPaused) ResumeHomeBaseline();
            };
            Closed += delegate {
                exiting = true;
                pollTimer.Stop();
                isolator.Dispose();
                telemetry.Dispose();
                DisposeTray();
            };
        }

        void BuildLayout() {
            var rootGrid = new Grid { Background = Theme.Brush(Theme.Bg) };
            rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(224) });
            rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Left Sidebar
            var sidebarBorder = new Border {
                Background = Theme.Brush(Theme.SidebarBg),
                BorderBrush = Theme.Brush(Theme.BorderSoft),
                BorderThickness = new Thickness(0, 0, 1, 0)
            };
            var sideDock = new DockPanel { Margin = new Thickness(14, 18, 14, 16) };

            // Geometric brand mark (no blurry icon / emoji)
            var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 2, 0, 26) };
            var logoBox = new Border {
                Width = 34, Height = 34,
                CornerRadius = new CornerRadius(9),
                Background = Theme.Grad("#0EA5E9", "#6366F1", 45),
                Margin = new Thickness(0, 0, 11, 0),
                Child = Theme.Glyph(0xE945, "#FFFFFF", 16)
            };
            brand.Children.Add(logoBox);
            var bt = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            bt.Children.Add(Theme.Text("伴侣轻跑", 15.5, Theme.Ink, true));
            var verRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
            verRow.Children.Add(Theme.Mono("MATELITE", 10, Theme.Cyan, true));
            var vPill = Theme.Pill("0.6.4 预览", Theme.CyanSoft, Theme.Cyan, 9.5);
            vPill.Margin = new Thickness(6, 0, 0, 0);
            vPill.Padding = new Thickness(6, 1, 6, 1);
            verRow.Children.Add(vPill);
            bt.Children.Add(verRow);
            brand.Children.Add(bt);
            DockPanel.SetDock(brand, Dock.Top);
            sideDock.Children.Add(brand);

            // Footer status card
            var footer = new StackPanel();
            var fHead = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sidebarDot = new Ellipse { Width = 7, Height = 7, Fill = Theme.Brush(Theme.Subtle), Margin = new Thickness(0, 0, 7, 0) };
            sidebarStatus = Theme.Text("核心隔离待机", 12, Theme.InkSoft, true);
            fHead.Children.Add(sidebarDot);
            fHead.Children.Add(sidebarStatus);
            footer.Children.Add(fHead);

            string verDir;
            string mateVer = AppPaths.FindMateActiveVersion(out verDir);
            var verNote = Theme.Mono("伴侣 " + (string.IsNullOrEmpty(mateVer) ? "未检测到" : mateVer), 10.5, Theme.Subtle);
            verNote.Margin = new Thickness(0, 5, 0, 0);
            footer.Children.Add(verNote);
            var footerCard = Theme.Card(footer, 12, 10, Theme.WellBg, Theme.BorderSoft);
            footerCard.Margin = new Thickness(0);
            DockPanel.SetDock(footerCard, Dock.Bottom);
            sideDock.Children.Add(footerCard);

            // Clean MDL2 vector nav items
            var navStack = new StackPanel();
            var navLabel = Theme.Text("控制台", 11, Theme.Subtle, true);
            navLabel.Margin = new Thickness(10, 0, 0, 8);
            navStack.Children.Add(navLabel);

            string[] labels = { "实时监控与隔离", "核心优化配置", "60 秒收益验证" };
            int[] glyphs = { 0xE9D9, 0xE9E9, 0xE9D2 };
            for (int i = 0; i < 3; i++) {
                int idx = i;
                var row = new DockPanel();
                var ind = new Border { Width = 3, Height = 18, CornerRadius = new CornerRadius(1.5), Background = Brushes.Transparent, Margin = new Thickness(0, 0, 10, 0) };
                navIndicators[i] = ind;
                DockPanel.SetDock(ind, Dock.Left);
                row.Children.Add(ind);

                var ic = Theme.Glyph(glyphs[i], Theme.Muted, 14);
                ic.Width = 20;
                ic.Margin = new Thickness(0, 0, 9, 0);
                navIcons[i] = ic;
                DockPanel.SetDock(ic, Dock.Left);
                row.Children.Add(ic);

                row.Children.Add(Theme.Text(labels[i], 13.5, Theme.InkSoft, true));

                var b = new Button {
                    Content = row,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(8, 10, 12, 10),
                    Margin = new Thickness(0, 0, 0, 4),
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
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Top Chrome Bar
            var capBorder = new Border {
                Background = Theme.Brush(Theme.Bg),
                BorderBrush = Theme.Brush(Theme.BorderSoft),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(24, 0, 10, 0)
            };
            var cap = new DockPanel();
            var winBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            winBtns.Children.Add(CaptionIcon(0xE896, "收进系统托盘后台运行", FoldToTray));
            winBtns.Children.Add(CaptionIcon(0xE921, "最小化", () => WindowState = WindowState.Minimized));
            winBtns.Children.Add(CaptionIcon(0xE922, "最大化 / 还原", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized));
            winBtns.Children.Add(CaptionIcon(0xE8BB, "退出并还原调度", Close));
            DockPanel.SetDock(winBtns, Dock.Right);
            cap.Children.Add(winBtns);

            var capLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            capLeft.Children.Add(Theme.Mono(Topology.BrandName, 11.5, Theme.Muted));
            var sep = Theme.Text("  /  ", 11.5, Theme.Subtle);
            capLeft.Children.Add(sep);
            capLeft.Children.Add(Theme.Text("低占用全链路直播加速引擎", 11.5, Theme.Subtle));
            cap.Children.Add(capLeft);
            capBorder.Child = cap;
            Grid.SetRow(capBorder, 0);
            rightGrid.Children.Add(capBorder);

            // Build 3 pages
            Home = new HomePage(this);
            Tune = new TunePage(this);
            Verify = new VerifyPage(this);
            contentDeck.Children.Add(Home.Root);
            contentDeck.Children.Add(Tune.Root);
            contentDeck.Children.Add(Verify.Root);
            Grid.SetRow(contentDeck, 1);
            rightGrid.Children.Add(contentDeck);

            // Floating Toast
            var toastStack = new StackPanel();
            toastTitle = Theme.Text("", 13, Theme.Emerald, true);
            toastBody = Theme.Text("", 12, Theme.InkSoft);
            toastBody.Margin = new Thickness(0, 3, 0, 0);
            toastStack.Children.Add(toastTitle);
            toastStack.Children.Add(toastBody);
            toastCard = new Border {
                Child = toastStack,
                Background = Theme.Brush(Theme.CardAltBg),
                BorderBrush = Theme.Brush(Theme.Emerald),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(16, 11, 16, 11),
                MaxWidth = 460,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 24, 20),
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

        Button CaptionIcon(int glyph, string tip, Action act) {
            var b = new Button {
                Content = Theme.Glyph(glyph, Theme.Muted, 11.5),
                ToolTip = tip,
                Width = 38, Height = 30,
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
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            bd.AppendChild(cp);
            tpl.VisualTree = bd;
            return tpl;
        }

        void MarkHomePaused() {
            if (homeSamplingPaused) return; // L-R05: emit pause gap only once per transition
            homeSamplingPaused = true;
            if (Home != null) Home.NotifySamplingPaused();
        }

        void ResumeHomeBaseline() {
            homeSamplingPaused = false;
            telemetry.ResetBaselines();
            if (Home != null) Home.NotifySamplingPaused();
        }

        public void Navigate(int index) {
            if (currentPage == 0 && index != 0) MarkHomePaused();
            bool returningHome = (currentPage != 0 && index == 0);
            currentPage = index;
            for (int i = 0; i < 3; i++) {
                bool active = (i == index);
                contentDeck.Children[i].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                navButtons[i].Background = Theme.Brush(active ? Theme.CardAltBg : Theme.SidebarBg);
                navIcons[i].Foreground = Theme.Brush(active ? Theme.Cyan : Theme.Muted);
                navIndicators[i].Background = active ? Theme.Brush(Theme.Cyan) : Brushes.Transparent;
            }
            if (returningHome) ResumeHomeBaseline();
            if (index == 1) Tune.RefreshAudits();
            if (index == 2) Verify.ReloadHistory();
        }

        public void SaveConfig() { AppPaths.SaveConfig(Config); }

        public void RefreshAll() {
            Tune.RefreshAudits();
            PollTick();
        }

        IsolationPolicy BuildPolicy() {
            return new IsolationPolicy {
                GameProcess = Config.GameProcess,
                AlwaysActive = Config.IsolateAlways,
                IsolateMateUi = Config.IsolateMateUi,
                IsolateLive2D = Config.UseLive2D && Config.IsolateLive2D,
                CapElectronCpu = Config.CapElectronCpu,
                ElectronCpuCapPercent = Config.ElectronCpuCapPercent,
                LowerPriority = Config.LowerBackgroundPriority,
                DelaySeconds = Config.DelaySeconds
            };
        }

        public async void SyncWorkerPolicy() {
            if (!isolator.IsRunning || syncingWorker) return;
            syncingWorker = true;
            try {
                var st = await isolator.SyncAsync(BuildPolicy(), 1200);
                UpdateIsolationUi(isolator.IsRunning, st);
            } finally { syncingWorker = false; }
        }

        public async void ToggleIsolation() {
            if (togglingWorker) return;
            togglingWorker = true;
            try {
                if (isolator.IsRunning || wasWorkerRunning) {
                    bool ok = await isolator.StopAsync();
                    wasWorkerRunning = false;
                    UpdateIsolationUi(false, null);
                    ShowToast(ok ? "核心隔离已停止" : "还原未完全确认",
                        ok ? "已回读验证并还原全部进程的 CPU Sets、Job 限速与优先级。" : "部分进程或 Job 限速未能验证还原，请检查残留权限或重启伴侣。", !ok);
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
                    ShowToast("核心隔离已开启", "隔离区：" + Topology.IsolatedRangeLabel + " · MediaSDK 推流受保护。", false);
                } catch (Exception ex) {
                    startErr = ex;
                }
                if (startErr != null) {
                    await isolator.StopAsync();
                    wasWorkerRunning = false;
                    UpdateIsolationUi(false, null);
                    ShowToast("未能开启核心隔离", startErr.Message, true);
                }
            } finally { togglingWorker = false; }
        }

        public void SafeLaunch() {
            string msg = MateOptimizer.SafeLaunchSequence(Config.UseLive2D, Config.LimitVtsWindow720p);
            ShowToast("安全启动编排完成", msg, false);
        }

        void UpdateIsolationUi(bool running, IsolationStatus st) {
            Home.UpdateIsolation(running, st);
            if (!running) {
                sidebarDot.Fill = Theme.Brush(Theme.Subtle);
                sidebarStatus.Text = "核心隔离待机";
                sidebarStatus.Foreground = Theme.Brush(Theme.Muted);
            } else {
                bool warn = st != null && st.Errors > 0 && st.IsolatedProcesses == 0;
                sidebarDot.Fill = Theme.Brush(warn ? Theme.Amber : Theme.Emerald);
                sidebarStatus.Text = st != null ? st.State : "运行中";
                sidebarStatus.Foreground = Theme.Brush(warn ? Theme.Amber : Theme.Emerald);
            }
        }

        void PollTick() {
            // 中-04: Detect worker crash/unexpected exit and immediately refresh UI + run orphan check
            if (isolator.IsRunning) {
                SyncWorkerPolicy();
            } else if (wasWorkerRunning && !togglingWorker) {
                wasWorkerRunning = false;
                var rec = CoreIsolator.RecoverOrphanedEntries();
                UpdateIsolationUi(false, null);
                ShowToast("隔离后台进程已意外退出", rec.IsClean ? "已自动核对并还原残留状态。" : "仍有未确认还原项，请重启直播伴侣。", true);
            }
            if (!IsVisible || WindowState == WindowState.Minimized) { MarkHomePaused(); return; }
            if (currentPage == 0) {
                if (homeSamplingPaused) ResumeHomeBaseline();
                var snap = telemetry.Sample(Config.GameProcess, Config.UseLive2D);
                Home.UpdateTelemetry(snap);
            }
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
                trayMenu.Items.Add("打开伴侣轻跑 0.6", null, (s, e) => Dispatcher.BeginInvoke(new Action(RestoreFromTray)));
                trayMenu.Items.Add("60 秒收益验证", null, (s, e) => Dispatcher.BeginInvoke(new Action(() => { RestoreFromTray(); Navigate(2); })));
                trayMenu.Items.Add(new Forms.ToolStripSeparator());
                trayMenu.Items.Add("退出并还原调度", null, (s, e) => Dispatcher.BeginInvoke(new Action(Close)));
                tray = new Forms.NotifyIcon { Icon = trayIcon, Text = "伴侣轻跑 · MateLite 0.6 预览版", ContextMenuStrip = trayMenu };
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
            if (currentPage == 0) ResumeHomeBaseline();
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
