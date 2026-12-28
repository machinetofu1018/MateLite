using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using MateLite.Core;

namespace MateLite.UI {
    public sealed class MainWindow : Window {
        public const string AppTitle = "伴侣轻跑 · MateLite 2.0";
        public AppConfig Config { get; private set; }
        public CpuTopologyInfo Topology { get; private set; }
        public bool IsIsolationRunning { get { return isolator.IsRunning; } }

        readonly IsolatorClient isolator = new IsolatorClient();
        readonly TelemetryEngine telemetry = new TelemetryEngine();
        readonly DispatcherTimer pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };

        readonly Grid contentDeck = new Grid();
        readonly Button[] navButtons = new Button[3];
        TextBlock sidebarStatus, toastTitle, toastBody;
        Border toastCard;
        DispatcherTimer toastTimer;

        HomePage homePage;
        TunePage tunePage;
        VerifyPage verifyPage;
        int currentPage;

        // Tray support
        Forms.NotifyIcon tray;
        Forms.ContextMenuStrip trayMenu;
        System.Drawing.Icon trayIcon;
        WindowState savedState = WindowState.Normal;
        bool exiting;

        public MainWindow(bool testMode = false) {
            Config = AppPaths.LoadConfig();
            Topology = CpuTopology.Detect();

            Title = AppTitle;
            FontFamily = new FontFamily("Microsoft YaHei UI");
            Background = Theme.Brush(Theme.Bg);
            UseLayoutRounding = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Width = Math.Min(1140, SystemParameters.WorkArea.Width * 0.92);
            Height = Math.Min(820, SystemParameters.WorkArea.Height * 0.90);
            MinWidth = 920;
            MinHeight = 620;

            var chrome = new WindowChrome {
                CaptionHeight = 44,
                CornerRadius = new CornerRadius(0),
                GlassFrameThickness = new Thickness(0),
                ResizeBorderThickness = new Thickness(6)
            };
            WindowChrome.SetWindowChrome(this, chrome);

            BitmapFrame ico = null;
            try {
                using (var s = typeof(MainWindow).Assembly.GetManifestResourceStream("logo.ico")) {
                    if (s != null) ico = BitmapDecoder.Create(s, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames.Last();
                }
            } catch { }
            if (ico != null) Icon = ico;

            BuildLayout(ico);
            SetupTray();

            pollTimer.Tick += delegate { PollTick(); };
            Loaded += delegate {
                PollTick();
                if (!testMode) pollTimer.Start();
            };
            Closed += delegate {
                exiting = true;
                pollTimer.Stop();
                isolator.Dispose();
                telemetry.Dispose();
                DisposeTray();
            };
        }

        void BuildLayout(BitmapFrame ico) {
            var rootGrid = new Grid { Background = Theme.Brush(Theme.Bg) };
            rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Left Sidebar
            var sidebarBorder = new Border {
                Background = Theme.Brush(Theme.SidebarBg),
                BorderBrush = Theme.Brush(Theme.BorderHex),
                BorderThickness = new Thickness(0, 0, 1, 0)
            };
            var sideDock = new DockPanel { Margin = new Thickness(16, 18, 16, 16) };

            // Brand header
            var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 0, 0, 24) };
            if (ico != null) {
                brand.Children.Add(new Image { Source = ico, Width = 30, Height = 30, Margin = new Thickness(0, 0, 10, 0) });
            }
            var bt = new StackPanel();
            bt.Children.Add(Theme.Text("伴侣轻跑", 16, Theme.Ink, true));
            bt.Children.Add(Theme.Text("MATELITE  2.0", 10.5, Theme.Accent, true));
            brand.Children.Add(bt);
            DockPanel.SetDock(brand, Dock.Top);
            sideDock.Children.Add(brand);

            // Bottom status pill
            var footer = new StackPanel();
            sidebarStatus = Theme.Text("●  核心隔离未开启", 12, Theme.Muted, true);
            string verDir;
            string mateVer = AppPaths.FindMateActiveVersion(out verDir);
            var verNote = Theme.Text("伴侣 " + (string.IsNullOrEmpty(mateVer) ? "未检测到" : mateVer), 11, Theme.Muted);
            verNote.Margin = new Thickness(0, 4, 0, 0);
            footer.Children.Add(sidebarStatus);
            footer.Children.Add(verNote);
            var footerCard = Theme.Card(footer, 12, 10, Theme.CardBg);
            footerCard.Margin = new Thickness(0);
            DockPanel.SetDock(footerCard, Dock.Bottom);
            sideDock.Children.Add(footerCard);

            // Nav items (only 3 clean pages!)
            var navStack = new StackPanel();
            string[] labels = { "⚡  一键轻跑", "🛠  核心优化", "📊  极速验证" };
            for (int i = 0; i < 3; i++) {
                int idx = i;
                var b = new Button {
                    Content = labels[i],
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    Padding = new Thickness(14, 11, 14, 11),
                    Margin = new Thickness(0, 0, 0, 6),
                    Cursor = Cursors.Hand,
                    BorderThickness = new Thickness(0)
                };
                b.Click += delegate { Navigate(idx); };
                b.Template = BuildNavTemplate();
                navButtons[i] = b;
                navStack.Children.Add(b);
            }
            sideDock.Children.Add(navStack);
            sidebarBorder.Child = sideDock;
            Grid.SetColumn(sidebarBorder, 0);
            rootGrid.Children.Add(sidebarBorder);

            // Right Main Panel (Title bar + Content Deck + Toast Overlay)
            var rightGrid = new Grid { Background = Theme.Brush(Theme.Bg) };
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Custom caption bar
            var cap = new DockPanel { Background = Brushes.Transparent, Margin = new Thickness(20, 0, 8, 0) };
            var winBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            winBtns.Children.Add(CaptionBtn("托盘", "收进系统托盘后台运行", FoldToTray));
            winBtns.Children.Add(CaptionBtn("—", "最小化", () => WindowState = WindowState.Minimized));
            winBtns.Children.Add(CaptionBtn("□", "最大化 / 还原", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized));
            winBtns.Children.Add(CaptionBtn("✕", "退出并还原核心隔离", Close));
            DockPanel.SetDock(winBtns, Dock.Right);
            cap.Children.Add(winBtns);
            cap.Children.Add(Theme.Text("MateLite 2.0  ·  低占用全链路直播加速引擎", 12, Theme.Muted));
            Grid.SetRow(cap, 0);
            rightGrid.Children.Add(cap);

            // Build the 3 pages
            homePage = new HomePage(this);
            tunePage = new TunePage(this);
            verifyPage = new VerifyPage(this);
            contentDeck.Children.Add(homePage.Root);
            contentDeck.Children.Add(tunePage.Root);
            contentDeck.Children.Add(verifyPage.Root);
            Grid.SetRow(contentDeck, 1);
            rightGrid.Children.Add(contentDeck);

            // Animated Toast Banner
            var toastStack = new StackPanel();
            toastTitle = Theme.Text("", 13.5, Theme.Green, true);
            toastBody = Theme.Text("", 12, Theme.Ink);
            toastBody.Margin = new Thickness(0, 3, 0, 0);
            toastStack.Children.Add(toastTitle);
            toastStack.Children.Add(toastBody);
            toastCard = new Border {
                Child = toastStack,
                Background = Theme.Brush(Theme.CardAltBg),
                BorderBrush = Theme.Brush(Theme.Green),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(16, 10, 16, 10),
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

        Button CaptionBtn(string label, string tip, Action act) {
            var b = new Button {
                Content = label,
                ToolTip = tip,
                Foreground = Theme.Brush(Theme.Muted),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                FontSize = 12,
                Padding = new Thickness(10, 5, 10, 5),
                Cursor = Cursors.Hand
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
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;
            return tpl;
        }

        public void Navigate(int index) {
            currentPage = index;
            for (int i = 0; i < 3; i++) {
                bool active = (i == index);
                contentDeck.Children[i].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                navButtons[i].Background = Theme.Brush(active ? Theme.AccentSoft : Theme.SidebarBg);
                navButtons[i].Foreground = Theme.Brush(active ? Theme.Accent : Theme.Muted);
            }
            if (index == 1) tunePage.RefreshAudits();
            if (index == 2) verifyPage.ReloadHistory();
        }

        public void SaveConfig() {
            AppPaths.SaveConfig(Config);
        }

        public void RefreshAll() {
            tunePage.RefreshAudits();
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

        public void SyncWorkerPolicy() {
            if (!isolator.IsRunning) return;
            var st = isolator.Sync(BuildPolicy());
            UpdateIsolationUi(true, st);
        }

        public void ToggleIsolation() {
            if (isolator.IsRunning) {
                bool ok = isolator.Stop();
                UpdateIsolationUi(false, null);
                ShowToast(ok ? "核心隔离已停止" : "停止提醒",
                    ok ? "已还原全部进程的 CPU 核绑定、限速与优先级。" : "部分进程未能确认还原，如异常请重启伴侣。", !ok);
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
            try {
                isolator.Start(BuildPolicy(), elevate);
                var st = isolator.Sync(BuildPolicy());
                UpdateIsolationUi(true, st);
                ShowToast("核心隔离已开启", "隔离区：" + Topology.IsolatedRangeLabel + " · MediaSDK 推流受保护。", false);
            } catch (Exception ex) {
                isolator.Stop();
                UpdateIsolationUi(false, null);
                ShowToast("未能开启核心隔离", ex.Message, true);
            }
        }

        public void SafeLaunch() {
            string msg = MateOptimizer.SafeLaunchSequence(Config.UseLive2D);
            ShowToast("安全启动编排完成", msg, false);
        }

        void UpdateIsolationUi(bool running, IsolationStatus st) {
            homePage.UpdateIsolation(running, st);
            if (!running) {
                sidebarStatus.Text = "●  核心隔离未开启";
                sidebarStatus.Foreground = Theme.Brush(Theme.Muted);
            } else {
                sidebarStatus.Text = "●  " + (st != null ? st.State : "运行中");
                sidebarStatus.Foreground = Theme.Brush(st != null && st.Errors > 0 && st.IsolatedProcesses == 0 ? Theme.Amber : Theme.Green);
            }
        }

        void PollTick() {
            if (isolator.IsRunning) {
                var st = isolator.Sync(BuildPolicy());
                UpdateIsolationUi(isolator.IsRunning, st);
            }
            if (!IsVisible || WindowState == WindowState.Minimized) return;
            if (currentPage == 0) {
                var snap = telemetry.Sample(Config.GameProcess, Config.UseLive2D);
                homePage.UpdateTelemetry(snap);
            }
        }

        public void ShowToast(string title, string body, bool warning) {
            toastTitle.Text = title;
            toastTitle.Foreground = Theme.Brush(warning ? Theme.Amber : Theme.Green);
            toastBody.Text = body;
            toastCard.BorderBrush = Theme.Brush(warning ? Theme.Amber : Theme.Green);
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
                trayMenu.Items.Add("打开伴侣轻跑 2.0", null, (s, e) => Dispatcher.BeginInvoke(new Action(RestoreFromTray)));
                trayMenu.Items.Add("极速验证", null, (s, e) => Dispatcher.BeginInvoke(new Action(() => { RestoreFromTray(); Navigate(2); })));
                trayMenu.Items.Add(new Forms.ToolStripSeparator());
                trayMenu.Items.Add("退出并还原调度", null, (s, e) => Dispatcher.BeginInvoke(new Action(Close)));
                tray = new Forms.NotifyIcon { Icon = trayIcon, Text = "伴侣轻跑 · MateLite 2.0", ContextMenuStrip = trayMenu };
                tray.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) Dispatcher.BeginInvoke(new Action(RestoreFromTray)); };
            } catch { }
        }

        public void FoldToTray() {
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
