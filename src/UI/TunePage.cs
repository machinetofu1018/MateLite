using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using MateLite.Core;

namespace MateLite.UI {
    /// <summary>
    /// Tabbed 01-04 configuration page: eliminates long vertical scrolling by letting users switch directly between sections.
    /// </summary>
    public sealed class TunePage {
        public Grid Root { get; private set; }
        readonly MainWindow host;

        readonly Border[] tabCards = new Border[4];
        readonly Button[] tabBtns = new Button[4];
        readonly Border[] tabAccents = new Border[4];
        readonly TextBlock[] tabTitles = new TextBlock[4];
        readonly TextBlock[] tabSubtitles = new TextBlock[4];
        readonly Ellipse[] tabDots = new Ellipse[4];
        ScrollViewer tabScroller;
        int activeTab = 0;

        TextBlock mateAuditText, vtsAuditText, sysAuditText, obsAuditText;
        Border obsAuditWell;
        Button gameModeBtn;
        ComboBox camResBox;
        bool loading;
        bool debugMode;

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

            // Fixed Top Header + 01-04 Segmented Tab Bar
            var topChrome = new StackPanel { Margin = new Thickness(26, 16, 26, 10) };

            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var refreshBtn = Theme.ActionButton("刷新体检", Theme.CardAltBg, Theme.InkSoft, RefreshAudits, 13, 8);
            refreshBtn.Margin = new Thickness(0, 0, 8, 0);
            var restoreAll = Theme.ActionButton("一键还原全部", Theme.AmberSoft, Theme.Amber, RestoreEverything, 13, 8);
            restoreAll.Margin = new Thickness(0, 0, 8, 0);
            var applyAll = Theme.PrimaryButton("应用全部推荐优化", ApplyEverything, 16, 8);
            btns.Children.Add(refreshBtn);
            btns.Children.Add(restoreAll);
            btns.Children.Add(applyAll);
            DockPanel.SetDock(btns, Dock.Right);
            top.Children.Add(btns);

            var titleBox = new StackPanel();
            titleBox.Children.Add(Theme.Text("核心优化配置", 22, Theme.Ink, true));
            titleBox.Children.Add(Theme.Text("按模块分页切换 · 逐项可选 · 字节级快照校验与可逆还原", 12, Theme.Muted));
            top.Children.Add(titleBox);
            topChrome.Children.Add(top);

            // 01 - 04 Horizontal Segmented Tabs
            var tabBar = new UniformGrid { Columns = 4 };
            string[] nums = { "01", "02", "03", "04" };
            string[] names = { "核心隔离与限速", "抖音伴侣瘦身", "VTube Studio", "系统调优" };
            string[] subs = { "实时生效 · 无需重启", "编码与合成瘦身", "Live2D 降载与窗口", "Windows 环境体检" };
            string[] dotHex = { Theme.Emerald, Theme.Cyan, Theme.Amber, Theme.Indigo };

            for (int i = 0; i < 4; i++) {
                int idx = i;
                var inner = new DockPanel();
                var accent = new Border { Height = 2.5, CornerRadius = new CornerRadius(1.5), Background = Brushes.Transparent, Margin = new Thickness(0, 8, 0, 0) };
                tabAccents[i] = accent;
                DockPanel.SetDock(accent, Dock.Bottom);
                inner.Children.Add(accent);

                var rowTop = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var numBadge = Theme.Mono(nums[i], 11.5, dotHex[i], true);
                numBadge.Margin = new Thickness(0, 0, 7, 0);
                rowTop.Children.Add(numBadge);
                var titleEl = Theme.Text(names[i], 13.5, Theme.InkSoft, true);
                tabTitles[i] = titleEl;
                rowTop.Children.Add(titleEl);
                var dot = new Ellipse { Width = 6, Height = 6, Fill = Theme.Brush(dotHex[i]), Margin = new Thickness(7, 1, 0, 0) };
                tabDots[i] = dot;
                rowTop.Children.Add(dot);

                var contentStack = new StackPanel();
                contentStack.Children.Add(rowTop);
                var subEl = Theme.Text(subs[i], 11, Theme.Subtle);
                subEl.Margin = new Thickness(0, 3, 0, 0);
                tabSubtitles[i] = subEl;
                contentStack.Children.Add(subEl);
                inner.Children.Add(contentStack);

                var b = new Button {
                    Content = inner,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(14, 10, 14, 8),
                    Margin = new Thickness(i == 0 ? 0 : 5, 0, i == 3 ? 0 : 5, 0),
                    Cursor = System.Windows.Input.Cursors.Hand,
                    BorderThickness = new Thickness(1),
                    Template = BuildTabTemplate()
                };
                b.Click += delegate { SelectTab(idx); };
                tabBtns[i] = b;
                tabBar.Children.Add(b);
            }
            topChrome.Children.Add(tabBar);
            Grid.SetRow(topChrome, 0);
            Root.Children.Add(topChrome);

            // Body deck inside ScrollViewer (only 1 card visible at a time!)
            var deckHost = new Grid { Margin = new Thickness(26, 4, 26, 24) };
            CheckBox dummy;

            // Tab 01: CPU Core Isolation
            var c1 = new StackPanel();
            c1.Children.Add(SectionHeader("01  多核 CPU 软隔离与 Electron 网页限速", "实时生效 · 无需重启", Theme.EmeraldSoft, Theme.Emerald));
            c1.Children.Add(Theme.SettingRow(
                "隔离伴侣 Electron 渲染与辅助进程",
                "将 Chromium 网页/弹幕子进程软绑定至隔离区（" + host.Topology.IsolatedRangeLabel + "），保护 MediaSDK 推流与音频。",
                "核心隔离", Theme.CyanSoft, Theme.Cyan,
                host.Config.IsolateMateUi, v => SavePolicy(c => c.IsolateMateUi = v), out dummy));
            c1.Children.Add(Theme.SettingRow(
                "Electron 网页渲染进程 CPU 硬上限 15%（需同时开启伴侣隔离）",
                "通过命名 Win32 Job Object 限制网页渲染进程突刺，不影响 MediaSDK 编码；关闭伴侣隔离时同步解除限速。",
                "Job 限速", Theme.EmeraldSoft, Theme.Emerald,
                host.Config.CapElectronCpu, v => SavePolicy(c => c.CapElectronCpu = v), out dummy));
            c1.Children.Add(Theme.SettingRow(
                "隔离 VTube Studio 与 NVIDIA 面捕至隔离核",
                "将 VTS 与面捕进程软绑定至隔离区，减少与游戏线程的核心争抢。",
                "Live2D 可选", Theme.IndigoSoft, Theme.Indigo,
                host.Config.IsolateLive2D, v => SavePolicy(c => c.IsolateLive2D = v), out dummy));
            c1.Children.Add(Theme.SettingRow(
                "降低后台界面优先级 + EcoQoS 节能调度",
                "仅调整伴侣后台界面与辅助进程，停止时按原始状态回读还原。",
                "调度辅助", Theme.WellBg, Theme.Muted,
                host.Config.LowerBackgroundPriority, v => SavePolicy(c => c.LowerBackgroundPriority = v), out dummy));
            c1.Children.Add(Theme.SettingRow(
                "持续隔离模式（伴侣退到后台即生效，不限游戏）",
                "关闭时仅在选定游戏处于前台才触发隔离；开启后切离伴侣窗口即保持隔离。",
                "触发条件", Theme.WellBg, Theme.Muted,
                host.Config.IsolateAlways, v => SavePolicy(c => c.IsolateAlways = v), out dummy));
            tabCards[0] = Theme.Card(c1, 20, 18);
            deckHost.Children.Add(tabCards[0]);

            // Tab 02: Douyin Live Companion
            var c2 = new StackPanel();
            c2.Children.Add(SectionHeader("02  抖音直播伴侣 · 编码与合成瘦身", "动态适配版本 · 退出伴侣后应用", Theme.CyanSoft, Theme.Cyan));
            mateAuditText = Theme.Mono("正在读取直播伴侣配置…", 11.5, Theme.InkSoft);
            mateAuditText.LineHeight = 20;
            var auditWell2 = Theme.Card(mateAuditText, 12, 9, Theme.WellBg, Theme.BorderSoft);
            auditWell2.Margin = new Thickness(0, 4, 0, 12);
            c2.Children.Add(auditWell2);

            c2.Children.Add(Theme.SettingRow(
                "NVENC 编码预设 p5/p6/p7 → p4（仅限确认 NVENC）",
                "关闭 Look-ahead 与 PsychoVisualTuning，降低编码器对 GPU 3D/CUDA 的附加消耗（不修改 x264 或更低预设）。",
                "编码预设", Theme.CyanSoft, Theme.Cyan,
                host.Config.OptimizeNvencPreset, v => SavePolicy(c => c.OptimizeNvencPreset = v), out dummy));
            c2.Children.Add(Theme.SettingRow(
                "关闭 5 项后台 AI 分析流、飞行礼物与消息动效",
                "关闭精彩时刻/AI 评论/语音触发、useLynxFlyMicGift 及消息动效渲染开关。",
                "界面精简", Theme.WellBg, Theme.InkSoft,
                host.Config.DisableAiAndGifts, v => SavePolicy(c => c.DisableAiAndGifts = v), out dummy));
            c2.Children.Add(Theme.SettingRow(
                "游戏与 VTS 捕获源对齐输出帧率（仅限精确 30/60 FPS）",
                "将当前场景中已存在的游戏捕获源限帧对齐到伴侣整数输出帧率。",
                "捕获对齐", Theme.WellBg, Theme.InkSoft,
                host.Config.AlignCapture60, v => SavePolicy(c => c.AlignCapture60 = v), out dummy));

            var b2 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            var applyMate = Theme.ActionButton("应用伴侣优化", Theme.CyanSoft, Theme.Cyan, ApplyMateOnly, 14, 8);
            applyMate.Margin = new Thickness(0, 0, 10, 0);
            b2.Children.Add(applyMate);
            b2.Children.Add(Theme.ActionButton("还原伴侣原配置", Theme.WellBg, Theme.Muted, RestoreMateOnly, 14, 8));
            c2.Children.Add(b2);
            tabCards[1] = Theme.Card(c2, 20, 18);
            deckHost.Children.Add(tabCards[1]);

            // Tab 03: VTS & NVIDIA Face Tracking
            var c3 = new StackPanel();
            c3.Children.Add(SectionHeader("03  VTube Studio & NVIDIA 面捕配置", "退出 VTS 后应用 · 文件与注册表联合事务", Theme.AmberSoft, Theme.Amber));
            vtsAuditText = Theme.Mono("正在读取 VTube Studio 配置…", 11.5, Theme.InkSoft);
            vtsAuditText.LineHeight = 20;
            var auditWell3 = Theme.Card(vtsAuditText, 12, 9, Theme.WellBg, Theme.BorderSoft);
            auditWell3.Margin = new Thickness(0, 4, 0, 10);
            c3.Children.Add(auditWell3);

            c3.Children.Add(Theme.SettingRow(
                "关闭 VTS 高 GPU 优先级（Config_SetGPUPriority）",
                "取消 VTS 向显卡请求的高调度优先级，减少与游戏渲染队列争抢。",
                "GPU 优先级", Theme.RoseSoft, Theme.Rose,
                host.Config.DisableVtsGpuPriority, v => SavePolicy(c => c.DisableVtsGpuPriority = v), out dummy));
            c3.Children.Add(Theme.SettingRow(
                "降低面捕输入分辨率（宽高双校验，仅降不升）",
                "仅当当前宽高均大于等于目标值时才下调至 720p/480p（绝不拉宽竖屏摄像头）。",
                "面捕分辨率", Theme.EmeraldSoft, Theme.Emerald,
                host.Config.DownscaleVtsWebcam, v => SavePolicy(c => c.DownscaleVtsWebcam = v), out dummy));
            c3.Children.Add(Theme.SettingRow(
                "降低面捕追踪档位（Level_6 → Level_4）",
                "独立于分辨率的追踪质量开关；应用后请核对眨眼与口型精度。",
                "追踪档位", Theme.WellBg, Theme.InkSoft,
                host.Config.LowerVtsTrackingQuality, v => SavePolicy(c => c.LowerVtsTrackingQuality = v), out dummy));
            c3.Children.Add(Theme.SettingRow(
                "强制 VTS 窗口化 720p（同步托管 Unity 全屏注册表）",
                "等比缩至 720p 上限并退出 Unity 全屏模式，避免每次打开自动 2K 全屏渲染。",
                "消除 2K 全屏", Theme.CyanSoft, Theme.Cyan,
                host.Config.LimitVtsWindow720p, v => SavePolicy(c => c.LimitVtsWindow720p = v), out dummy));
            c3.Children.Add(Theme.SettingRow(
                "单模型遮罩显存 8K/256 → 4K/64（需有效日志峰值 ≤ 64）",
                "仅当 VTS 日志确有记录且峰值 ≤ 64 时才安全压缩；缺失日志时自动跳过。",
                "省显存", Theme.WellBg, Theme.InkSoft,
                host.Config.CompressVtsMask64, v => SavePolicy(c => c.CompressVtsMask64 = v), out dummy));
            c3.Children.Add(Theme.SettingRow(
                "关闭闲置麦克风录音标记（Config_RecordMicrophone）",
                "仅在未开启麦克风口型（Config_UseMicrophone=false）时关闭闲置录音标记。",
                "独立项", Theme.WellBg, Theme.Muted,
                host.Config.DisableUnusedVtsMicRecord, v => SavePolicy(c => c.DisableUnusedVtsMicRecord = v), out dummy));
            c3.Children.Add(Theme.SettingRow(
                "由轻跑托管并开启 Spout2 透明直通（关闭此项则保留原设置不动）",
                "伴侣底层已内置 SpoutPlugin.dll；仅在开启本开关时写入 Config_Spout_On=true。",
                "零冲突透明", Theme.IndigoSoft, Theme.Indigo,
                host.Config.ManageVtsSpout && host.Config.EnableVtsSpout, v => SavePolicy(c => { c.ManageVtsSpout = v; c.EnableVtsSpout = v; }), out dummy));

            var resRow = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var b3 = new StackPanel { Orientation = Orientation.Horizontal };
            var applyVts = Theme.ActionButton("应用 VTS 降载", Theme.AmberSoft, Theme.Amber, ApplyVtsOnly, 14, 8);
            applyVts.Margin = new Thickness(0, 0, 10, 0);
            b3.Children.Add(applyVts);
            b3.Children.Add(Theme.ActionButton("还原 VTS 原配置", Theme.WellBg, Theme.Muted, RestoreVtsOnly, 14, 8));
            DockPanel.SetDock(b3, Dock.Left);
            resRow.Children.Add(b3);

            var resPick = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var rl = Theme.Text("面捕目标分辨率：", 12, Theme.Muted); rl.Margin = new Thickness(0, 0, 8, 0);
            resPick.Children.Add(rl);
            camResBox = Theme.DarkComboBox(140);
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
            tabCards[2] = Theme.Card(c3, 20, 18);
            deckHost.Children.Add(tabCards[2]);

            // Tab 04: Windows System Health (+ OBS Parity in Debug Mode ONLY)
            var c4 = new StackPanel();
            c4.Children.Add(SectionHeader("04  Windows 直播环境调优", "系统级体检", Theme.WellBg, Theme.Cyan));
            sysAuditText = Theme.Mono("正在检测系统环境…", 11.5, Theme.InkSoft);
            sysAuditText.LineHeight = 22;
            var auditWell4 = Theme.Card(sysAuditText, 14, 11, Theme.WellBg, Theme.BorderSoft);
            auditWell4.Margin = new Thickness(0, 4, 0, 12);
            c4.Children.Add(auditWell4);

            var b4 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            gameModeBtn = Theme.ActionButton("一键开启 Windows 游戏模式", Theme.EmeraldSoft, Theme.Emerald, ToggleGameMode, 14, 8);
            b4.Children.Add(gameModeBtn);
            c4.Children.Add(b4);

            var obsBox = new StackPanel();
            obsBox.Children.Add(Theme.Text("OBS 基准参数对照（调试模式）", 12.5, Theme.Cyan, true));
            obsAuditText = Theme.Mono("正在读取 OBS 配置…", 11.5, Theme.Muted);
            obsAuditText.Margin = new Thickness(0, 5, 0, 0);
            obsBox.Children.Add(obsAuditText);
            obsAuditWell = Theme.Card(obsBox, 14, 10, Theme.WellBg, Theme.BorderSoft);
            obsAuditWell.Margin = new Thickness(0);
            obsAuditWell.Visibility = Visibility.Collapsed;
            c4.Children.Add(obsAuditWell);

            tabCards[3] = Theme.Card(c4, 20, 18);
            deckHost.Children.Add(tabCards[3]);

            tabScroller = Theme.DarkScroll(deckHost);
            Grid.SetRow(tabScroller, 1);
            Root.Children.Add(tabScroller);

            SelectTab(0);
        }

        static ControlTemplate BuildTabTemplate() {
            var tpl = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            bd.AppendChild(cp);
            tpl.VisualTree = bd;
            return tpl;
        }

        public void SelectTab(int index) {
            if (index < 0 || index >= 4) index = 0;
            activeTab = index;
            for (int i = 0; i < 4; i++) {
                bool on = (i == index);
                tabCards[i].Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                tabBtns[i].Background = Theme.Brush(on ? Theme.CardAltBg : Theme.CardBg);
                tabBtns[i].BorderBrush = Theme.Brush(on ? Theme.Cyan : Theme.BorderSoft);
                tabTitles[i].Foreground = Theme.Brush(on ? Theme.Ink : Theme.InkSoft);
                tabAccents[i].Background = on ? Theme.Brush(Theme.Cyan) : Brushes.Transparent;
            }
            if (tabScroller != null) tabScroller.ScrollToTop();
        }

        public void SetDebugMode(bool enabled) {
            debugMode = enabled;
            if (obsAuditWell != null) obsAuditWell.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
            if (tabTitles[3] != null) tabTitles[3].Text = enabled ? "系统与 OBS 基准" : "系统调优";
            if (tabSubtitles[3] != null) tabSubtitles[3].Text = enabled ? "环境体检与 OBS 对照" : "Windows 环境体检";
        }

        static DockPanel SectionHeader(string title, string badgeText, string badgeBg, string badgeFg) {
            var d = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var b = Theme.Pill(badgeText, badgeBg, badgeFg, 11);
            DockPanel.SetDock(b, Dock.Right);
            d.Children.Add(b);
            d.Children.Add(Theme.Text(title, 15.5, Theme.Ink, true));
            return d;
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
                string flyTxt = !m.UseLynxFlyMicGift.HasValue ? "未知" : (m.UseLynxFlyMicGift.Value ? "开" : "关");
                string mWarn = string.IsNullOrEmpty(m.AuditWarning) ? "" : "\n⚠ " + m.AuditWarning;
                mateAuditText.Text = m.Installed
                    ? string.Format("版本 {0} · 输出 {1} @ {2} · {3} ({4}) · 预设 {5}\n飞行礼物：{6} · AI 流：{7} · 礼物动效：{8} · 捕获：{9}{10}",
                        string.IsNullOrEmpty(m.Version) ? "未知" : m.Version,
                        m.Resolution, m.Fps >= 0 ? m.Fps + " FPS" : "未知",
                        m.Encoder, m.Bitrate >= 0 ? m.Bitrate + " kbps" : "未知", m.Preset,
                        flyTxt,
                        m.EnabledAiCount >= 0 ? m.EnabledAiCount + "/5" : "未知",
                        m.EnabledGiftAnimCount >= 0 ? m.EnabledGiftAnimCount + "/8" : "未知",
                        m.CaptureSummary, mWarn)
                    : "未检测到抖音直播伴侣配置目录（%APPDATA%\\webcast_mate）。";

                var v = VtsOptimizer.Inspect();
                var unityWin = SystemTuner.InspectVtsUnityWindow();
                string maskPeak = v.ObservedMaxMasks < 0 ? "未知（无日志，跳过自动压缩）" : v.ObservedMaxMasks.ToString();
                string vWarn = string.IsNullOrEmpty(v.AuditWarning) ? "" : "\n⚠ " + v.AuditWarning;
                vtsAuditText.Text = v.Installed
                    ? string.Format("GPU 优先权：{0} · 面捕输入：{1} @ {2} ({3})\nUnity 实际窗口：{4} · 配置窗口：{5} · 遮罩：{6} (日志峰值：{7}) · Spout2：{8}{9}",
                        !v.SetGpuPriority.HasValue ? "未知" : (v.SetGpuPriority.Value ? "开" : "关"),
                        v.WebcamRes, v.WebcamFps, v.TrackingQuality,
                        unityWin.Summary,
                        v.WindowResX > 0 && v.WindowResY > 0 ? (v.WindowResX + "×" + v.WindowResY) : "未知",
                        v.MaskRes > 0 && v.MaskCount > 0 ? (v.MaskRes + "/" + v.MaskCount) : "未知",
                        maskPeak,
                        !v.SpoutOn.HasValue ? "未知" : (v.SpoutOn.Value ? "开" : "关"),
                        vWarn)
                    : "未检测到 VTube Studio（普通游戏直播无需关注）。";

                var s = SystemTuner.Inspect();
                sysAuditText.Text = string.Format("Windows 游戏模式：{0} · HAGS：{1} · GameDVR：{2}\n电源计划：{3} · 伴侣 SpoutPlugin：{4}",
                    !s.GameModeKnown ? "查询失败" : (s.GameModeOn ? "已开启" : "已关闭（建议开启）"),
                    s.HagsState, s.GameDvrState,
                    s.PowerPlan, s.MateSpoutAvailable ? "已内置" : "未检测到");
                obsAuditText.Text = s.ObsBaseline;

                gameModeBtn.Content = s.GameModeOn ? "Windows 游戏模式已开启（点击关闭）" : "一键开启 Windows 游戏模式";
                gameModeBtn.Background = Theme.Brush(s.GameModeOn ? Theme.WellBg : Theme.EmeraldSoft);
                gameModeBtn.Foreground = Theme.Brush(s.GameModeOn ? Theme.Muted : Theme.Emerald);
            } finally { loading = false; }
        }

        void ApplyMateOnly() { string msg = MateOptimizer.Apply(host.Config); RefreshAudits(); host.Home.RefreshCleanOverview(); host.ShowToast("伴侣配置操作完成", msg, false); }
        void RestoreMateOnly() { string msg = MateOptimizer.RestoreLatest(); RefreshAudits(); host.Home.RefreshCleanOverview(); host.ShowToast("伴侣配置还原完成", msg, false); }
        void ApplyVtsOnly() { string msg = VtsOptimizer.Apply(host.Config); RefreshAudits(); host.Home.RefreshCleanOverview(); host.ShowToast("VTS 配置操作完成", msg, false); }
        void RestoreVtsOnly() { string msg = VtsOptimizer.RestoreLatest(); RefreshAudits(); host.Home.RefreshCleanOverview(); host.ShowToast("VTS 配置还原完成", msg, false); }
        void ToggleGameMode() {
            bool cur = SystemTuner.ReadGameMode();
            SystemTuner.SetGameMode(!cur, true);
            RefreshAudits();
            host.Home.RefreshCleanOverview();
            host.ShowToast("系统设置已更新", !cur ? "已开启 Windows 游戏模式（已记录原注册表状态）。" : "已关闭 Windows 游戏模式。", false);
        }
        void ApplyEverything() {
            string msg = BatchOptimizer.ApplyAll(host.Config);
            RefreshAudits();
            host.Home.RefreshCleanOverview();
            host.ShowToast("批量优化执行完成", msg, false);
        }
        void RestoreEverything() {
            string msg = BatchOptimizer.RestoreAll();
            RefreshAudits();
            host.Home.RefreshCleanOverview();
            host.ShowToast("还原操作执行完成", msg, false);
        }
    }
}
