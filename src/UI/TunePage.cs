using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using MateLite.Core;

namespace MateLite.UI {
    /// <summary>
    /// Airy, minimalist 01-04 segmented configuration page (0.6.6):
    /// - Unified macOS-style pill segmented bar (no cluttered sub-labels or extra dots).
    /// - Hairline-divided setting rows with large 2K-friendly fonts and zero raw internal variable names.
    /// - Raw technical audit details & OBS parity cleanly tucked under Debug Mode.
    /// </summary>
    public sealed class TunePage {
        public Grid Root { get; private set; }
        readonly MainWindow host;

        readonly Border[] tabCards = new Border[4];
        readonly Button[] tabBtns = new Button[4];
        readonly TextBlock[] tabTitles = new TextBlock[4];
        ScrollViewer tabScroller;
        int activeTab = 0;

        TextBlock mateSummaryText, vtsSummaryText, sysSummaryText;
        TextBlock mateDebugText, vtsDebugText, obsDebugText;
        Border mateDebugWell, vtsDebugWell, obsDebugWell;
        Border feedbackBanner;
        TextBlock feedbackIcon, feedbackTitle, feedbackDetail;
        Button restoreAllBtn, gameModeBtn;
        ComboBox camResBox;
        bool loading;

        public int ActiveTab { get { return activeTab; } }

        public TunePage(MainWindow owner) {
            host = owner;
            Build();
            RefreshAudits();
        }

        void Build() {
            Root = new Grid { Background = Theme.Brush(Theme.Bg) };
            Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Fixed Header + Sleek Unified Pill Segmented Control
            var topChrome = new StackPanel { Margin = new Thickness(32, 12, 32, 14) };

            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var refreshBtn = Theme.ActionButton("刷新", Theme.CardBg, Theme.InkSoft, RefreshAudits, 14, 9);
            refreshBtn.Margin = new Thickness(0, 0, 10, 0);
            restoreAllBtn = Theme.ActionButton("一键恢复默认", Theme.AmberSoft, Theme.Amber, RestoreEverything, 16, 9);
            restoreAllBtn.Margin = new Thickness(0, 0, 10, 0);
            var applyAll = Theme.PrimaryButton("一键应用配置", ApplyEverything, 18, 9);
            applyAll.ToolTip = "应用所选伴侣与 VTS 配置，并在需要时开启 Windows 游戏模式。不会启动隔离实验。";
            btns.Children.Add(refreshBtn);
            btns.Children.Add(restoreAllBtn);
            btns.Children.Add(applyAll);
            DockPanel.SetDock(btns, Dock.Right);
            top.Children.Add(btns);

            var titleBox = new StackPanel();
            titleBox.Children.Add(Theme.Text("优化配置", 26, Theme.Ink, true));
            var sub = Theme.Text("按模块切换设置 · 修改前自动留存原始快照，随时可一键还原", 13.5, Theme.Muted);
            sub.Margin = new Thickness(0, 4, 0, 0);
            titleBox.Children.Add(sub);
            top.Children.Add(titleBox);
            topChrome.Children.Add(top);

            // Unified Segmented Pill Track (01 - 04)
            var segGrid = new UniformGrid { Columns = 4 };
            string[] names = { "01  调度实验", "02  抖音伴侣", "03  VTS 降载", "04  系统环境" };
            for (int i = 0; i < 4; i++) {
                int idx = i;
                var lbl = Theme.Text(names[i], 14.5, Theme.Muted, true);
                lbl.HorizontalAlignment = HorizontalAlignment.Center;
                tabTitles[i] = lbl;

                var b = new Button {
                    Content = lbl,
                    Padding = new Thickness(12, 10, 12, 10),
                    Cursor = System.Windows.Input.Cursors.Hand,
                    BorderThickness = new Thickness(0),
                    Template = BuildSegmentTemplate()
                };
                b.Click += delegate { SelectTab(idx); };
                tabBtns[i] = b;
                segGrid.Children.Add(b);
            }
            var segTrack = new Border {
                Child = segGrid,
                Background = Theme.Brush(Theme.WellBg),
                BorderBrush = Theme.Brush(Theme.BorderSoft),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(4)
            };
            topChrome.Children.Add(segTrack);

            // Prominent persistent operation feedback banner (stays visible until next action or manual dismiss!)
            var fbDock = new DockPanel();
            var closeFb = Theme.ActionButton("关闭", Theme.WellBg, Theme.Muted, () => { feedbackBanner.Visibility = Visibility.Collapsed; }, 10, 4);
            closeFb.FontSize = 12;
            closeFb.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(closeFb, Dock.Right);
            fbDock.Children.Add(closeFb);

            var fbLeft = new DockPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            feedbackIcon = Theme.Glyph(0xE73E, Theme.Emerald, 16);
            feedbackIcon.Margin = new Thickness(0, 0, 12, 0);
            fbLeft.Children.Add(feedbackIcon);
            var fbTexts = new StackPanel();
            feedbackTitle = Theme.Text("", 14, Theme.Emerald, true);
            feedbackDetail = Theme.Text("", 13, Theme.InkSoft);
            feedbackDetail.Margin = new Thickness(0, 2, 0, 0);
            fbTexts.Children.Add(feedbackTitle);
            fbTexts.Children.Add(feedbackDetail);
            fbLeft.Children.Add(fbTexts);
            fbDock.Children.Add(fbLeft);

            feedbackBanner = new Border {
                Child = fbDock,
                Background = Theme.Brush(Theme.EmeraldSoft),
                BorderBrush = Theme.Brush(Theme.Emerald),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(16, 11, 16, 11),
                Margin = new Thickness(0, 12, 0, 0),
                Visibility = Visibility.Collapsed
            };
            topChrome.Children.Add(feedbackBanner);

            Grid.SetRow(topChrome, 0);
            Root.Children.Add(topChrome);

            // Single Active Card Area
            var deckHost = new Grid { Margin = new Thickness(32, 4, 32, 28) };
            CheckBox dummy;

            // === Tab 01: Core Isolation ===
            var c1 = new StackPanel();
            c1.Children.Add(CardBanner("核心隔离与网页限速", "高级实验", Theme.AmberSoft, Theme.Amber));
            bool supported = host.Topology.IsolatedCpuSetIds.Length > 0;
            bool allowVts = host.Topology.SupportsLive2DExperiment;
            string scope = !supported ? "未识别可用的隔离核心，本机仅使用系统调度。"
                : (allowVts ? "建议保持 Windows 默认调度。" : "本机仅开放网页渲染实验，VTS 与面捕保留系统调度。")
                    + "选择目标后，在调试模式首页手动开启。";
            c1.Children.Add(SummaryStrip(Theme.Text(scope, 13.5, Theme.InkSoft)));
            CheckBox renderer, cap, priority, always;
            c1.Children.Add(Theme.CleanSettingRow(
                "隔离伴侣网页渲染进程",
                "实验范围为" + host.Topology.IsolatedRangeLabel + "，不调整采集合成和音频进程。",
                supported && host.Config.IsolateMateUi, v => SavePolicy(c => c.IsolateMateUi = v), out renderer));
            c1.Children.Add(Theme.CleanSettingRow(
                "限制网页渲染 CPU 上限（" + host.Config.ElectronCpuCapPercent + "%）",
                "仅在网页隔离生效时限速。请同时检查直播界面的响应速度。",
                host.Config.CapElectronCpu, v => SavePolicy(c => c.CapElectronCpu = v), out cap));
            if (allowVts) c1.Children.Add(Theme.CleanSettingRow(
                "隔离 VTube Studio 与面捕进程",
                "仅在启用 Live2D 时可用。高负载下可能影响游戏帧时间。",
                host.Config.IsolateLive2D, v => SavePolicy(c => c.IsolateLive2D = v), out dummy));
            c1.Children.Add(Theme.CleanSettingRow(
                "降低网页渲染进程优先级",
                "仅在网页隔离生效时调整，停止隔离后恢复。",
                host.Config.LowerBackgroundPriority, v => SavePolicy(c => c.LowerBackgroundPriority = v), out priority));
            c1.Children.Add(Theme.CleanSettingRow(
                "持续隔离模式（不限游戏）",
                "默认只在目标游戏位于前台时隔离。开启后，只要伴侣在后台就持续隔离。",
                host.Config.IsolateAlways, v => SavePolicy(c => c.IsolateAlways = v), out always, true));
            renderer.IsEnabled = always.IsEnabled = supported;
            Action updateDependent = delegate {
                cap.IsEnabled = priority.IsEnabled = renderer.IsEnabled && renderer.IsChecked == true;
                cap.Opacity = priority.Opacity = cap.IsEnabled ? 1 : 0.45;
            };
            renderer.Checked += delegate { updateDependent(); };
            renderer.Unchecked += delegate { updateDependent(); };
            updateDependent();
            tabCards[0] = Theme.Card(c1, 26, 20);
            tabCards[0].VerticalAlignment = VerticalAlignment.Top;
            deckHost.Children.Add(tabCards[0]);

            // === Tab 02: Douyin Live Companion ===
            var c2 = new StackPanel();
            c2.Children.Add(CardBanner("抖音直播伴侣 · 捕获与编码", "退出伴侣后应用", Theme.CyanSoft, Theme.Cyan));
            mateSummaryText = Theme.Text("正在读取直播伴侣状态…", 13.5, Theme.InkSoft);
            c2.Children.Add(SummaryStrip(mateSummaryText));

            c2.Children.Add(Theme.CleanSettingRow(
                "游戏与皮套捕获源对齐输出帧率",
                "仅调整游戏进程素材（30 / 60 FPS），不改变独立窗口素材或游戏自身的帧率。",
                host.Config.AlignCapture60, v => SavePolicy(c => c.AlignCapture60 = v), out dummy));
            c2.Children.Add(Theme.CleanSettingRow(
                "高级编码 · NVIDIA 预设 P4",
                "可选调整编码预设并关闭前瞻与心理视觉调优。可能影响画质，默认保留原编码设置。",
                host.Config.OptimizeNvencPreset, v => SavePolicy(c => c.OptimizeNvencPreset = v), out dummy));
            c2.Children.Add(Theme.CleanSettingRow(
                "关闭后台 AI 分析与消息动效",
                "可选关闭精彩时刻、AI 评论和礼物消息等功能。伴侣重启后请核对实际状态。",
                host.Config.DisableAiAndGifts, v => SavePolicy(c => c.DisableAiAndGifts = v), out dummy, true));

            var b2 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
            var applyMate = Theme.PrimaryButton("应用伴侣优化", ApplyMateOnly, 18, 9);
            applyMate.Margin = new Thickness(0, 0, 12, 0);
            b2.Children.Add(applyMate);
            b2.Children.Add(Theme.ActionButton("还原伴侣原配置", Theme.WellBg, Theme.Muted, RestoreMateOnly, 16, 9));
            c2.Children.Add(b2);

            mateDebugText = Theme.Mono("", 12, Theme.Muted);
            mateDebugWell = DebugWell("底层配置详情（调试模式）", mateDebugText);
            c2.Children.Add(mateDebugWell);
            tabCards[1] = Theme.Card(c2, 26, 20);
            tabCards[1].VerticalAlignment = VerticalAlignment.Top;
            deckHost.Children.Add(tabCards[1]);

            // === Tab 03: VTube Studio ===
            var c3 = new StackPanel();
            c3.Children.Add(CardBanner("VTube Studio & 面捕降载", "退出 VTS 后应用", Theme.AmberSoft, Theme.Amber));
            vtsSummaryText = Theme.Text("正在读取 VTube Studio 状态…", 13.5, Theme.InkSoft);
            c3.Children.Add(SummaryStrip(vtsSummaryText));

            c3.Children.Add(Theme.CleanSettingRow(
                "强制窗口化 720p（消除自动 2K 全屏）",
                "同步调整软件配置与 Unity 窗口记录，避免每次打开自动全屏浪费显卡合成算力。",
                host.Config.LimitVtsWindow720p, v => SavePolicy(c => c.LimitVtsWindow720p = v), out dummy));
            c3.Children.Add(Theme.CleanSettingRow(
                "取消 VTS 高显卡优先级",
                "避免 VTS 与大型游戏争抢显卡渲染调度优先权。",
                host.Config.DisableVtsGpuPriority, v => SavePolicy(c => c.DisableVtsGpuPriority = v), out dummy));
            c3.Children.Add(Theme.CleanSettingRow(
                "高级选项 · 降低摄像头输入分辨率",
                "保留原面捕引擎。请先确认摄像头支持目标分辨率、帧率和格式，否则可能无法启动面捕。",
                host.Config.DownscaleVtsWebcam, v => SavePolicy(c => c.DownscaleVtsWebcam = v), out dummy));
            c3.Children.Add(Theme.CleanSettingRow(
                "压缩闲置模型遮罩显存（8K → 4K）",
                "仅当日志确认模型遮罩数 ≤ 64 时才安全压缩；无日志时自动跳过。",
                host.Config.CompressVtsMask64, v => SavePolicy(c => c.CompressVtsMask64 = v), out dummy));
            c3.Children.Add(Theme.CleanSettingRow(
                "关闭闲置麦克风录音标记",
                "在未使用麦克风口型时关闭多余的录音标记。",
                host.Config.DisableUnusedVtsMicRecord, v => SavePolicy(c => c.DisableUnusedVtsMicRecord = v), out dummy));
            c3.Children.Add(Theme.CleanSettingRow(
                "启用 VTS 的 Spout2 发送",
                "只开启发送，接收端需另选素材。关闭此项会保留 VTS 原设置。",
                host.Config.ManageVtsSpout && host.Config.EnableVtsSpout, v => SavePolicy(c => { c.ManageVtsSpout = v; c.EnableVtsSpout = v; }), out dummy, true));

            var resRow = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
            var b3 = new StackPanel { Orientation = Orientation.Horizontal };
            var applyVts = Theme.PrimaryButton("应用 VTS 降载", ApplyVtsOnly, 18, 9);
            applyVts.Margin = new Thickness(0, 0, 12, 0);
            b3.Children.Add(applyVts);
            b3.Children.Add(Theme.ActionButton("还原 VTS 原配置", Theme.WellBg, Theme.Muted, RestoreVtsOnly, 16, 9));
            DockPanel.SetDock(b3, Dock.Left);
            resRow.Children.Add(b3);

            var resPick = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var rl = Theme.Text("面捕目标分辨率", 13.5, Theme.Muted); rl.Margin = new Thickness(0, 0, 10, 0);
            resPick.Children.Add(rl);
            camResBox = Theme.DarkComboBox(146);
            camResBox.Items.Add("1280 x 720");
            camResBox.Items.Add("640 x 480");
            camResBox.SelectedItem = host.Config.TargetWebcamRes == "640 x 480" ? "640 x 480" : "1280 x 720";
            camResBox.SelectionChanged += delegate {
                if (!loading && camResBox.SelectedItem != null) {
                    host.Config.TargetWebcamRes = camResBox.SelectedItem.ToString();
                    host.SaveConfig();
                }
            };
            resPick.Children.Add(camResBox);
            resRow.Children.Add(resPick);
            c3.Children.Add(resRow);

            vtsDebugText = Theme.Mono("", 12, Theme.Muted);
            vtsDebugWell = DebugWell("底层 VTS 参数详情（调试模式）", vtsDebugText);
            c3.Children.Add(vtsDebugWell);
            tabCards[2] = Theme.Card(c3, 26, 20);
            tabCards[2].VerticalAlignment = VerticalAlignment.Top;
            deckHost.Children.Add(tabCards[2]);

            // === Tab 04: Windows System Environment ===
            var c4 = new StackPanel();
            c4.Children.Add(CardBanner("Windows 直播环境", "系统级设置", Theme.WellBg, Theme.Cyan));
            sysSummaryText = Theme.Text("正在检测系统环境…", 14, Theme.InkSoft);
            sysSummaryText.LineHeight = 24;
            c4.Children.Add(SummaryStrip(sysSummaryText));

            var b4 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            gameModeBtn = Theme.PrimaryButton("一键开启 Windows 游戏模式", ToggleGameMode, 18, 10);
            b4.Children.Add(gameModeBtn);
            c4.Children.Add(b4);

            obsDebugText = Theme.Mono("", 12.5, Theme.Muted);
            obsDebugWell = DebugWell("OBS 参数对照基准（调试模式）", obsDebugText);
            c4.Children.Add(obsDebugWell);

            tabCards[3] = Theme.Card(c4, 26, 20);
            tabCards[3].VerticalAlignment = VerticalAlignment.Top;
            deckHost.Children.Add(tabCards[3]);

            tabScroller = Theme.DarkScroll(deckHost);
            Grid.SetRow(tabScroller, 1);
            Root.Children.Add(tabScroller);

            SelectTab(0);
        }

        static ControlTemplate BuildSegmentTemplate() {
            var tpl = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;
            return tpl;
        }

        static DockPanel CardBanner(string title, string badgeText, string badgeBg, string badgeFg) {
            var d = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            var b = Theme.Pill(badgeText, badgeBg, badgeFg, 12);
            DockPanel.SetDock(b, Dock.Right);
            d.Children.Add(b);
            d.Children.Add(Theme.Text(title, 18, Theme.Ink, true));
            return d;
        }

        static Border SummaryStrip(TextBlock content) {
            return new Border {
                Child = content,
                Background = Theme.Brush(Theme.WellBg),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(16, 12, 16, 12),
                Margin = new Thickness(0, 2, 0, 8)
            };
        }

        static Border DebugWell(string title, TextBlock body) {
            var sp = new StackPanel();
            sp.Children.Add(Theme.Text(title, 12.5, Theme.Cyan, true));
            body.Margin = new Thickness(0, 6, 0, 0);
            body.LineHeight = 20;
            sp.Children.Add(body);
            return new Border {
                Child = sp,
                Background = Theme.Brush(Theme.WellBg),
                BorderBrush = Theme.Brush(Theme.BorderSoft),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 16, 0, 0),
                Visibility = Visibility.Collapsed
            };
        }

        public void SelectTab(int index) {
            if (index < 0 || index >= 4) index = 0;
            activeTab = index;
            for (int i = 0; i < 4; i++) {
                bool on = (i == index);
                tabCards[i].Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                tabBtns[i].Background = on ? Theme.Brush(Theme.CardAltBg) : Brushes.Transparent;
                tabTitles[i].Foreground = Theme.Brush(on ? Theme.Ink : Theme.Muted);
            }
            if (tabScroller != null) tabScroller.ScrollToTop();
        }

        public void SetDebugMode(bool enabled) {
            var vis = enabled ? Visibility.Visible : Visibility.Collapsed;
            if (mateDebugWell != null) mateDebugWell.Visibility = vis;
            if (vtsDebugWell != null) vtsDebugWell.Visibility = vis;
            if (obsDebugWell != null) obsDebugWell.Visibility = vis;
        }

        void SavePolicy(Action<AppConfig> edit) {
            if (loading) return;
            edit(host.Config);
            host.SaveConfig();
            host.SyncWorkerPolicy();
        }

        public void RefreshAudits() {
            loading = true;
            try {
                var m = MateOptimizer.Inspect();
                string flyTxt = !m.UseLynxFlyMicGift.HasValue ? "未知" : (m.UseLynxFlyMicGift.Value ? "开启" : "已关闭");
                mateSummaryText.Text = m.Installed
                    ? string.Format("当前配置  {0} · 预设 {1} · 输出 {2} @ {3} FPS · 飞行礼物{4}",
                        m.Encoder == "HEVC_NVENC_EX" ? "HEVC 硬件编码" : m.Encoder, m.Preset, m.Resolution, m.Fps >= 0 ? m.Fps.ToString() : "未知", flyTxt)
                    : "未检测到抖音直播伴侣配置目录。";
                mateDebugText.Text = m.Installed
                    ? string.Format("版本 {0} · 码率 {1} · AI 流 {2} · 礼物动效 {3} · 捕获：{4}{5}",
                        string.IsNullOrEmpty(m.Version) ? "未知" : m.Version,
                        m.Bitrate >= 0 ? m.Bitrate + " kbps" : "未知",
                        m.EnabledAiCount >= 0 ? m.EnabledAiCount + "/5" : "未知",
                        m.EnabledGiftAnimCount >= 0 ? m.EnabledGiftAnimCount + "/8" : "未知",
                        m.CaptureSummary,
                        string.IsNullOrEmpty(m.AuditWarning) ? "" : "\n⚠ " + m.AuditWarning)
                    : "无伴侣配置信息";

                var v = VtsOptimizer.Inspect();
                var unityWin = SystemTuner.InspectVtsUnityWindow();
                string trackLabel = VtsOptimizer.FormatTrackingQuality(v.TrackingQuality);
                vtsSummaryText.Text = v.Installed
                    ? string.Format("当前窗口：{0} · 面捕：{1} ({2}) · 显卡高优先{3}",
                        unityWin.Summary, trackLabel, v.WebcamRes,
                        !v.SetGpuPriority.HasValue ? "未知" : (v.SetGpuPriority.Value ? "已开" : "已关"))
                    : "未检测到 VTube Studio（不使用 Live2D 无需关注）。";
                string maskPeak = v.ObservedMaxMasks < 0 ? "无日志" : v.ObservedMaxMasks.ToString();
                vtsDebugText.Text = v.Installed
                    ? string.Format("面捕帧率 {0} ({1} / {2}) · 配置文件窗口 {3} · 遮罩 {4} (峰值 {5}) · Spout2 {6}{7}",
                        v.WebcamFps, trackLabel, v.TrackingQuality,
                        v.WindowResX > 0 && v.WindowResY > 0 ? (v.WindowResX + "×" + v.WindowResY) : "未知",
                        v.MaskRes > 0 && v.MaskCount > 0 ? (v.MaskRes + "/" + v.MaskCount) : "未知",
                        maskPeak,
                        !v.SpoutOn.HasValue ? "未知" : (v.SpoutOn.Value ? "开" : "关"),
                        string.IsNullOrEmpty(v.AuditWarning) ? "" : "\n⚠ " + v.AuditWarning)
                    : "无 VTS 配置信息";

                int layers = BackupStore.CountActiveUndoLayers(AppPaths.MateAppData, AppPaths.FindVtsStreamingAssets());
                if (layers > 0) {
                    restoreAllBtn.Content = "一键恢复默认 (" + layers + ")";
                    restoreAllBtn.Background = Theme.Brush(Theme.AmberSoft);
                    restoreAllBtn.Foreground = Theme.Brush(Theme.Amber);
                } else {
                    restoreAllBtn.Content = "已是默认状态";
                    restoreAllBtn.Background = Theme.Brush(Theme.CardBg);
                    restoreAllBtn.Foreground = Theme.Brush(Theme.Subtle);
                }

                var s = SystemTuner.Inspect();
                sysSummaryText.Text = string.Format("Windows 游戏模式：{0}\n硬件加速 GPU 计划：{1} · 电源计划：{2}",
                    !s.GameModeKnown ? "查询失败" : (s.GameModeOn ? "已开启" : "未开启（建议开启）"),
                    s.HagsState, s.PowerPlan);
                obsDebugText.Text = s.ObsBaseline + "\nGameDVR：" + s.GameDvrState + " · 伴侣 SpoutPlugin：" + (s.MateSpoutAvailable ? "已内置，接收状态待核对" : "未检测到");

                gameModeBtn.Content = s.GameModeOn ? "关闭 Windows 游戏模式" : "一键开启 Windows 游戏模式";
                if (s.GameModeOn) {
                    gameModeBtn.Background = Theme.Brush(Theme.WellBg);
                    gameModeBtn.Foreground = Theme.Brush(Theme.Muted);
                } else {
                    gameModeBtn.Background = Theme.Grad("#38BDF8", "#60A5FA", 15);
                    gameModeBtn.Foreground = Theme.Brush(Theme.CyanInk);
                }
            } finally { loading = false; }
        }

        void ShowFeedback(string title, string detail, bool warning) {
            feedbackIcon.Text = char.ConvertFromUtf32(warning ? 0xE7BA : 0xE73E);
            feedbackIcon.Foreground = Theme.Brush(warning ? Theme.Amber : Theme.Emerald);
            feedbackTitle.Text = title;
            feedbackTitle.Foreground = Theme.Brush(warning ? Theme.Amber : Theme.Emerald);
            feedbackDetail.Text = detail;
            feedbackBanner.Background = Theme.Brush(warning ? Theme.AmberSoft : Theme.EmeraldSoft);
            feedbackBanner.BorderBrush = Theme.Brush(warning ? Theme.Amber : Theme.Emerald);
            feedbackBanner.Visibility = Visibility.Visible;
            host.ShowToast(title, detail, warning);
        }

        void ApplyMateOnly() { string msg = MateOptimizer.Apply(host.Config); RefreshAudits(); host.Home.RefreshCleanOverview(); ShowFeedback("伴侣配置操作完成", msg, false); }
        void RestoreMateOnly() { string msg = MateOptimizer.RestoreLatest(); RefreshAudits(); host.Home.RefreshCleanOverview(); ShowFeedback("伴侣配置还原完成", msg, false); }
        void ApplyVtsOnly() { string msg = VtsOptimizer.Apply(host.Config); RefreshAudits(); host.Home.RefreshCleanOverview(); ShowFeedback("VTS 配置操作完成", msg, false); }
        void RestoreVtsOnly() { string msg = VtsOptimizer.RestoreLatest(); RefreshAudits(); host.Home.RefreshCleanOverview(); ShowFeedback("VTS 配置还原完成", msg, false); }
        void ToggleGameMode() {
            bool cur = SystemTuner.ReadGameMode();
            SystemTuner.SetGameMode(!cur, true);
            RefreshAudits();
            host.Home.RefreshCleanOverview();
            ShowFeedback("系统设置已更新", !cur ? "已开启 Windows 游戏模式（已记录原注册表状态）。" : "已关闭 Windows 游戏模式。", false);
        }
        void ApplyEverything() {
            string msg = BatchOptimizer.ApplyAll(host.Config);
            RefreshAudits();
            host.Home.RefreshCleanOverview();
            ShowFeedback("批量配置处理完成", msg, false);
        }
        void RestoreEverything() {
            string msg = BatchOptimizer.RestoreAllToInitial();
            RefreshAudits();
            host.Home.RefreshCleanOverview();
            ShowFeedback("已执行彻底恢复默认", msg, false);
        }
    }
}
