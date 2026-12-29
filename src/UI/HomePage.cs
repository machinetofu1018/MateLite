using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Shapes;
using MateLite.Core;

namespace MateLite.UI {
    /// <summary>
    /// Flagship minimalist HomePage (0.6.6):
    /// - Clean Mode (default): Big calm Hero Isolation card + 3 spacious clickable status tiles (zero clutter, zero polling!).
    /// - Debug Mode: Full KPI sparklines, 60s dual area chart, CPU topology map, and per-component breakdown.
    /// </summary>
    public sealed class HomePage {
        public ScrollViewer Root { get; private set; }
        readonly MainWindow host;
        ComboBox gamePicker;
        CheckBox live2dToggle;
        TextBlock heroTitle, heroSubtitle;

        // Clean Mode Hero + 3 Status Cards
        StackPanel cleanContainer;
        Border heroStageCard, heroIconBox;
        TextBlock heroIsoTitle, heroIsoSub, heroIconGlyph;
        Button heroIsoBtn;
        Border matePill, vtsPill, sysPill;
        TextBlock mateCardDesc, vtsCardDesc, sysCardDesc;

        // Debug Mode Full Dashboard
        StackPanel debugContainer;
        Button dbgIsoBtn;
        TextBlock dbgIsoDetail;
        Border dbgIsoBadge;
        ContentControl coreMapHost;
        Charts.LiveAreaChart areaChart;
        TextBlock[] kpiValues = new TextBlock[4];
        TextBlock[] kpiSub = new TextBlock[4];
        Charts.Sparkline[] sparks = new Charts.Sparkline[4];
        StackPanel breakdownRows;
        TextBlock bottleneckHint;

        List<Tuple<string, string>> discoveredGames = new List<Tuple<string, string>>();
        bool bindingGames;

        public HomePage(MainWindow owner) {
            host = owner;
            Build();
        }

        void Build() {
            var page = new StackPanel { Margin = new Thickness(32, 12, 32, 28) };

            // Top Action Bar
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 22) };
            var rightTools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            gamePicker = Theme.DarkComboBox(200);
            gamePicker.SelectionChanged += delegate { OnGameChanged(); };
            gamePicker.Margin = new Thickness(0, 0, 14, 0);
            rightTools.Children.Add(gamePicker);

            live2dToggle = Theme.Switch("Live2D", host.Config.UseLive2D, v => {
                host.Config.UseLive2D = v;
                host.SaveConfig();
                host.SyncWorkerPolicy();
                host.RefreshAll();
            });
            live2dToggle.Margin = new Thickness(0, 0, 14, 0);
            rightTools.Children.Add(live2dToggle);

            var launchBtn = Theme.ActionButton("安全启动伴侣", Theme.CardAltBg, Theme.Ink, () => host.SafeLaunch(), 16, 9);
            rightTools.Children.Add(launchBtn);
            DockPanel.SetDock(rightTools, Dock.Right);
            header.Children.Add(rightTools);

            var tBox = new StackPanel();
            heroTitle = Theme.Text("轻跑控制台", 26, Theme.Ink, true);
            heroSubtitle = Theme.Text("一键释放直播后台占用，把游戏性能留给画面与帧率", 13.5, Theme.Muted);
            heroSubtitle.Margin = new Thickness(0, 4, 0, 0);
            tBox.Children.Add(heroTitle);
            tBox.Children.Add(heroSubtitle);
            header.Children.Add(tBox);
            page.Children.Add(header);

            // =========================================================================
            // 1. CLEAN MODE VIEW (Default — Ultra-Minimal, Spacious, High-Readability)
            // =========================================================================
            cleanContainer = new StackPanel();

            // Hero Isolation Stage Card
            var heroDock = new DockPanel();
            var heroBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var isoCfgBtn = Theme.ActionButton("隔离策略", Theme.WellBg, Theme.InkSoft, () => host.NavigateToTuneTab(0), 16, 12);
            isoCfgBtn.Margin = new Thickness(0, 0, 12, 0);
            heroIsoBtn = Theme.PrimaryButton("开启核心隔离", () => host.ToggleIsolation(), 28, 12);
            heroIsoBtn.FontSize = 15.5;
            heroBtns.Children.Add(isoCfgBtn);
            heroBtns.Children.Add(heroIsoBtn);
            DockPanel.SetDock(heroBtns, Dock.Right);
            heroDock.Children.Add(heroBtns);

            var heroLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 20, 0) };
            heroIconGlyph = Theme.Glyph(0xE945, Theme.Cyan, 24);
            heroIconBox = new Border {
                Width = 54, Height = 54,
                CornerRadius = new CornerRadius(15),
                Background = Theme.Brush(Theme.CyanSoft),
                Margin = new Thickness(0, 0, 18, 0),
                Child = heroIconGlyph
            };
            heroLeft.Children.Add(heroIconBox);

            var heroTextStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            heroIsoTitle = Theme.Text("核心隔离 · 待机中", 20, Theme.Ink, true);
            heroIsoSub = Theme.Text(BuildSimpleCoreSummary(), 14, Theme.Muted);
            heroIsoSub.Margin = new Thickness(0, 5, 0, 0);
            heroTextStack.Children.Add(heroIsoTitle);
            heroTextStack.Children.Add(heroIsoSub);
            heroLeft.Children.Add(heroTextStack);
            heroDock.Children.Add(heroLeft);

            heroStageCard = new Border {
                Child = heroDock,
                Background = Theme.Grad("#182131", "#141822", 15),
                BorderBrush = Theme.Brush("#27354D"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(26, 26, 26, 26),
                Margin = new Thickness(0, 0, 0, 20)
            };
            cleanContainer.Children.Add(heroStageCard);

            // 3 Equal-Width Minimal Status Cards (Click anywhere on card to jump to that tab!)
            var cardsGrid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 20) };
            var cardMate = BuildStatusTile(0xE714, Theme.Cyan, "抖音直播伴侣", out matePill, out mateCardDesc, () => host.NavigateToTuneTab(1));
            cardMate.Margin = new Thickness(0, 0, 8, 0);
            var cardVts = BuildStatusTile(0xE77B, Theme.Amber, "VTube Studio", out vtsPill, out vtsCardDesc, () => host.NavigateToTuneTab(2));
            cardVts.Margin = new Thickness(8, 0, 8, 0);
            var cardSys = BuildStatusTile(0xE7F4, Theme.Emerald, "系统环境", out sysPill, out sysCardDesc, () => host.NavigateToTuneTab(3));
            cardSys.Margin = new Thickness(8, 0, 0, 0);
            cardsGrid.Children.Add(cardMate);
            cardsGrid.Children.Add(cardVts);
            cardsGrid.Children.Add(cardSys);
            cleanContainer.Children.Add(cardsGrid);

            // Quiet Footer Strip
            var footRow = new DockPanel { Margin = new Thickness(4, 2, 4, 0) };
            var dbgJump = Theme.ActionButton("开启调试与评测 →", Theme.WellBg, Theme.Muted, () => host.SetDebugMode(true, true), 14, 7);
            dbgJump.FontSize = 13;
            DockPanel.SetDock(dbgJump, Dock.Right);
            footRow.Children.Add(dbgJump);
            var footNote = Theme.Text("当前处于零监控模式：不启动实时采样定时器与图表绘制，自身占用趋近于 0%。", 13, Theme.Subtle);
            footNote.VerticalAlignment = VerticalAlignment.Center;
            footRow.Children.Add(footNote);
            cleanContainer.Children.Add(footRow);

            page.Children.Add(cleanContainer);

            // =========================================================================
            // 2. DEBUG MODE VIEW (Full Telemetry, Sparklines, 60s Curve, Topology)
            // =========================================================================
            debugContainer = new StackPanel { Visibility = Visibility.Collapsed };

            var kpiGrid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 14) };
            string[] titles = { "直播链路 CPU", "直播链路 GPU 3D", "NVENC 编码器", "系统 CPU / GPU" };
            string[] colors = { Theme.Cyan, Theme.Amber, Theme.Emerald, Theme.Indigo };
            for (int i = 0; i < 4; i++) {
                var box = new StackPanel();
                var topRow = new DockPanel();
                var dot = new Ellipse { Width = 7, Height = 7, Fill = Theme.Brush(colors[i]) };
                DockPanel.SetDock(dot, Dock.Right);
                topRow.Children.Add(dot);
                topRow.Children.Add(Theme.Text(titles[i], 13, Theme.Muted, true));
                box.Children.Add(topRow);

                var mid = new DockPanel { Margin = new Thickness(0, 8, 0, 4) };
                sparks[i] = new Charts.Sparkline(colors[i], 64, 24);
                DockPanel.SetDock(sparks[i], Dock.Right);
                mid.Children.Add(sparks[i]);
                kpiValues[i] = Theme.Mono("—", 22, Theme.Ink, true);
                mid.Children.Add(kpiValues[i]);
                box.Children.Add(mid);

                kpiSub[i] = Theme.Text("等待采样…", 12, Theme.Subtle);
                box.Children.Add(kpiSub[i]);

                var card = Theme.Card(box, 16, 14);
                card.Margin = new Thickness(i == 0 ? 0 : 6, 0, i == 3 ? 0 : 6, 0);
                kpiGrid.Children.Add(card);
            }
            debugContainer.Children.Add(kpiGrid);

            var split = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });

            var chartCardBody = new StackPanel();
            var chHead = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var chLeg = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            chLeg.Children.Add(LegendChip(Theme.Cyan, "链路 CPU"));
            var l2 = LegendChip(Theme.Amber, "链路 3D");
            l2.Margin = new Thickness(12, 0, 0, 0);
            chLeg.Children.Add(l2);
            DockPanel.SetDock(chLeg, Dock.Right);
            chHead.Children.Add(chLeg);
            chHead.Children.Add(Theme.Text("实时资源曲线（最近 60 秒）", 15, Theme.Ink, true));
            chartCardBody.Children.Add(chHead);
            areaChart = new Charts.LiveAreaChart(Theme.Cyan, Theme.Amber, 152);
            chartCardBody.Children.Add(areaChart);
            var chartCard = Theme.Card(chartCardBody, 18, 16);
            chartCard.Margin = new Thickness(0);
            Grid.SetColumn(chartCard, 0);
            split.Children.Add(chartCard);

            var isoBody = new StackPanel();
            var isoHead = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            dbgIsoBadge = Theme.Pill("待机中", Theme.WellBg, Theme.Muted, 12);
            DockPanel.SetDock(dbgIsoBadge, Dock.Right);
            isoHead.Children.Add(dbgIsoBadge);
            isoHead.Children.Add(Theme.Text("CPU 核心隔离引擎", 15, Theme.Ink, true));
            isoBody.Children.Add(isoHead);

            dbgIsoDetail = Theme.Text(host.Topology.StrategySummary, 13, Theme.Muted);
            isoBody.Children.Add(dbgIsoDetail);

            coreMapHost = new ContentControl {
                Content = Charts.CoreTopologyGrid(host.Topology, false),
                Margin = new Thickness(0, 6, 0, 10)
            };
            isoBody.Children.Add(coreMapHost);

            var isoActions = new DockPanel();
            var tuneLink = Theme.ActionButton("调整隔离策略", Theme.WellBg, Theme.InkSoft, () => host.NavigateToTuneTab(0), 14, 8);
            DockPanel.SetDock(tuneLink, Dock.Left);
            isoActions.Children.Add(tuneLink);
            dbgIsoBtn = Theme.PrimaryButton("开启核心隔离", () => host.ToggleIsolation(), 18, 8);
            dbgIsoBtn.HorizontalAlignment = HorizontalAlignment.Right;
            isoActions.Children.Add(dbgIsoBtn);
            isoBody.Children.Add(isoActions);

            var isoCard = Theme.Card(isoBody, 18, 16, Theme.CardBg, "#25344E");
            isoCard.Margin = new Thickness(0);
            Grid.SetColumn(isoCard, 2);
            split.Children.Add(isoCard);
            debugContainer.Children.Add(split);

            var breakCardBody = new StackPanel();
            var bHead = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var goTune = Theme.ActionButton("前往优化 →", Theme.CyanSoft, Theme.Cyan, () => host.NavigateToTuneTab(1), 12, 6);
            DockPanel.SetDock(goTune, Dock.Right);
            bHead.Children.Add(goTune);
            bHead.Children.Add(Theme.Text("组件实时耗时拆解", 15.5, Theme.Ink, true));
            breakCardBody.Children.Add(bHead);

            bottleneckHint = Theme.Text("等待首次采样…", 13, Theme.Cyan);
            bottleneckHint.Margin = new Thickness(0, 0, 0, 10);
            breakCardBody.Children.Add(bottleneckHint);

            breakCardBody.Children.Add(BuildTableHeader());
            breakdownRows = new StackPanel();
            breakCardBody.Children.Add(breakdownRows);
            debugContainer.Children.Add(Theme.Card(breakCardBody, 20, 16));

            page.Children.Add(debugContainer);

            Root = Theme.DarkScroll(page);
            ReloadGames();
        }

        string BuildSimpleCoreSummary() {
            int isoCores = host.Topology.CoreGroups.Count(g => g.IsIsolated);
            int gameCores = Math.Max(0, host.Topology.PhysicalCores - isoCores);
            return string.Format("前 {0} 颗物理核优先给游戏 · 后台伴侣与 Live2D 隔离至末 {1} 核", gameCores, isoCores);
        }

        static Button BuildStatusTile(int glyph, string iconColor, string title, out Border statusPill, out TextBlock descBlock, Action onClick) {
            var stack = new StackPanel();
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
            statusPill = Theme.Pill("检测中", Theme.WellBg, Theme.Muted, 12);
            DockPanel.SetDock(statusPill, Dock.Right);
            top.Children.Add(statusPill);

            var icBox = new Border {
                Width = 38, Height = 38,
                CornerRadius = new CornerRadius(10),
                Background = Theme.Brush(Theme.WellBg),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = Theme.Glyph(glyph, iconColor, 18)
            };
            top.Children.Add(icBox);
            stack.Children.Add(top);

            stack.Children.Add(Theme.Text(title, 16.5, Theme.Ink, true));
            descBlock = Theme.Text("正在检查配置…", 13.5, Theme.Muted);
            descBlock.Margin = new Thickness(0, 6, 0, 0);
            descBlock.LineHeight = 20;
            stack.Children.Add(descBlock);

            return Theme.ClickableCard(stack, onClick, 22, 20);
        }

        static void SetPill(Border pill, string text, string bgHex, string fgHex) {
            pill.Background = Theme.Brush(bgHex);
            var tb = (TextBlock)pill.Child;
            tb.Text = text;
            tb.Foreground = Theme.Brush(fgHex);
        }

        public void SetDebugMode(bool enabled) {
            if (enabled) {
                heroTitle.Text = "实时监控与隔离";
                heroSubtitle.Text = "调试模式已开启 · 每 2 秒采集直播链路 CPU / GPU 3D 与编码占用";
                cleanContainer.Visibility = Visibility.Collapsed;
                debugContainer.Visibility = Visibility.Visible;
            } else {
                heroTitle.Text = "轻跑控制台";
                heroSubtitle.Text = "一键释放直播后台占用，把游戏性能留给画面与帧率";
                cleanContainer.Visibility = Visibility.Visible;
                debugContainer.Visibility = Visibility.Collapsed;
                RefreshCleanOverview();
            }
        }

        public void RefreshCleanOverview() {
            try {
                var m = MateOptimizer.Inspect();
                if (!m.Installed) {
                    SetPill(matePill, "未检测到", Theme.WellBg, Theme.Subtle);
                    mateCardDesc.Text = "未找到抖音直播伴侣配置";
                } else {
                    bool opt = string.Equals(m.Preset, "p4", StringComparison.OrdinalIgnoreCase);
                    SetPill(matePill, opt ? "已优化" : "可优化", opt ? Theme.EmeraldSoft : Theme.AmberSoft, opt ? Theme.Emerald : Theme.Amber);
                    mateCardDesc.Text = string.Format("编码预设 {0} · {1} {2} FPS", m.Preset, m.Resolution, m.Fps >= 0 ? m.Fps.ToString() : "?");
                }

                if (!host.Config.UseLive2D) {
                    SetPill(vtsPill, "已关闭", Theme.WellBg, Theme.Subtle);
                    vtsCardDesc.Text = "纯游戏直播模式（未启用 Live2D）";
                } else {
                    var v = VtsOptimizer.Inspect();
                    var uw = SystemTuner.InspectVtsUnityWindow();
                    if (!v.Installed) {
                        SetPill(vtsPill, "未安装", Theme.WellBg, Theme.Subtle);
                        vtsCardDesc.Text = "未检测到 VTube Studio";
                    } else {
                        bool isWin720 = uw.Found && uw.FullscreenMode == 3 && uw.Width <= 1280 && uw.Height <= 720;
                        SetPill(vtsPill, isWin720 ? "已降载" : "建议优化", isWin720 ? Theme.EmeraldSoft : Theme.AmberSoft, isWin720 ? Theme.Emerald : Theme.Amber);
                        vtsCardDesc.Text = string.Format("{0} · 面捕 {1}", uw.Summary, v.WebcamRes);
                    }
                }

                bool gmKnown;
                bool gmOn = SystemTuner.ReadGameMode(out gmKnown);
                if (!gmKnown) {
                    SetPill(sysPill, "未知", Theme.WellBg, Theme.Muted);
                    sysCardDesc.Text = "点击查看系统直播环境状态";
                } else {
                    SetPill(sysPill, gmOn ? "已开启" : "建议开启", gmOn ? Theme.EmeraldSoft : Theme.AmberSoft, gmOn ? Theme.Emerald : Theme.Amber);
                    sysCardDesc.Text = gmOn ? "Windows 游戏模式已就绪" : "Windows 游戏模式尚未开启";
                }
            } catch { }
        }

        static StackPanel LegendChip(string hex, string text) {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = Theme.Brush(hex), Margin = new Thickness(0, 0, 5, 0) });
            sp.Children.Add(Theme.Text(text, 12.5, Theme.Muted));
            return sp;
        }

        static Grid BuildTableHeader() {
            var g = new Grid { Margin = new Thickness(0, 2, 0, 8) };
            double[] ws = { 2.0, 1.0, 1.8, 1.8, 0.9, 1.0 };
            foreach (var w in ws) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
            string[] cols = { "组件", "状态", "CPU 占比", "GPU 3D 占比", "编码", "内存" };
            for (int i = 0; i < 6; i++) {
                var t = Theme.Text(cols[i], 12.5, Theme.Subtle, true);
                if (i >= 4) t.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(t, i);
                g.Children.Add(t);
            }
            return g;
        }

        public void ReloadGames() {
            bindingGames = true;
            try {
                discoveredGames = MateOptimizer.DiscoverGames();
                if (!string.IsNullOrWhiteSpace(host.Config.GameProcess) &&
                    !discoveredGames.Any(x => string.Equals(x.Item1, host.Config.GameProcess, StringComparison.OrdinalIgnoreCase))) {
                    discoveredGames.Insert(0, Tuple.Create(host.Config.GameProcess, host.Config.GameProcess + "（当前配置）"));
                }
                gamePicker.Items.Clear();
                foreach (var g in discoveredGames) gamePicker.Items.Add(g.Item2);
                var match = discoveredGames.FirstOrDefault(x => string.Equals(x.Item1, host.Config.GameProcess, StringComparison.OrdinalIgnoreCase));
                if (match != null) gamePicker.SelectedItem = match.Item2;
                else if (gamePicker.Items.Count > 0) gamePicker.SelectedIndex = 0;
            } finally { bindingGames = false; }
        }

        void OnGameChanged() {
            if (bindingGames || gamePicker.SelectedItem == null) return;
            string text = gamePicker.SelectedItem.ToString();
            var match = discoveredGames.FirstOrDefault(x => x.Item2 == text);
            string proc = match != null ? match.Item1 : text.Trim();
            if (!string.Equals(proc, host.Config.GameProcess, StringComparison.OrdinalIgnoreCase)) {
                host.Config.GameProcess = proc;
                host.Config.GameDisplayName = proc;
                host.SaveConfig();
                host.SyncWorkerPolicy();
            }
        }

        public void NotifySamplingPaused() {
            areaChart.PushGap();
            for (int i = 0; i < sparks.Length; i++) sparks[i].PushGap();
        }

        public void UpdateIsolation(bool running, IsolationStatus st) {
            bool effectivelyActive = running && st != null && st.Active && st.IsolatedProcesses > 0;
            coreMapHost.Content = Charts.CoreTopologyGrid(host.Topology, effectivelyActive);
            if (!running) {
                heroIsoBtn.Content = "开启核心隔离";
                heroIsoBtn.Background = Theme.Grad("#38BDF8", "#60A5FA", 15);
                heroIsoBtn.Foreground = Theme.Brush(Theme.CyanInk);
                heroIsoTitle.Text = "核心隔离 · 待机中";
                heroIsoSub.Text = BuildSimpleCoreSummary();
                heroIconBox.Background = Theme.Brush(Theme.CyanSoft);
                heroIconGlyph.Foreground = Theme.Brush(Theme.Cyan);
                heroStageCard.BorderBrush = Theme.Brush("#27354D");

                dbgIsoBtn.Content = "开启核心隔离";
                dbgIsoBtn.Background = Theme.Grad("#38BDF8", "#60A5FA", 15);
                dbgIsoBtn.Foreground = Theme.Brush(Theme.CyanInk);
                SetPill(dbgIsoBadge, "待机中", Theme.WellBg, Theme.Muted);
                dbgIsoDetail.Text = host.Topology.StrategySummary;
            } else {
                bool warn = st != null && ((st.Errors > 0 && st.IsolatedProcesses == 0) || !st.FullyRestored || st.ExternalConflicts > 0);
                heroIsoBtn.Content = "停止并还原";
                heroIsoBtn.Background = Theme.Brush(Theme.EmeraldSoft);
                heroIsoBtn.Foreground = Theme.Brush(Theme.Emerald);
                heroIsoTitle.Text = "核心隔离 · " + (st != null ? st.State : "运行中");
                heroIsoSub.Text = st != null && !string.IsNullOrEmpty(st.Detail) ? st.Detail : BuildSimpleCoreSummary();
                heroIconBox.Background = Theme.Brush(warn ? Theme.AmberSoft : Theme.EmeraldSoft);
                heroIconGlyph.Foreground = Theme.Brush(warn ? Theme.Amber : Theme.Emerald);
                heroStageCard.BorderBrush = Theme.Brush(warn ? "#5B431B" : "#1B4E3F");

                dbgIsoBtn.Content = "停止并还原";
                dbgIsoBtn.Background = Theme.Brush(Theme.EmeraldSoft);
                dbgIsoBtn.Foreground = Theme.Brush(Theme.Emerald);
                SetPill(dbgIsoBadge, st != null ? st.State : "运行中", warn ? Theme.AmberSoft : Theme.EmeraldSoft, warn ? Theme.Amber : Theme.Emerald);
                dbgIsoDetail.Text = st != null && !string.IsNullOrEmpty(st.Detail) ? st.Detail : host.Topology.StrategySummary;
            }
        }

        public void UpdateTelemetry(TelemetrySnapshot snap) {
            if (snap == null) return;

            kpiValues[0].Text = BenchStorage.Fmt(snap.StreamPipelineCpu, "%");
            kpiSub[0].Text = snap.StreamApp + (host.Config.UseLive2D ? " + Live2D" : "");
            sparks[0].Push(snap.StreamPipelineCpu);

            kpiValues[1].Text = BenchStorage.Fmt(snap.StreamPipelineGpu3D, "%");
            kpiSub[1].Text = snap.UsedVramMB >= 0 ? "已用显存 " + snap.UsedVramMB.ToString("F0") + " MB" : "主适配器 3D 引擎";
            sparks[1].Push(snap.StreamPipelineGpu3D);

            kpiValues[2].Text = BenchStorage.Fmt(snap.NvmlGpuEncode, "%");
            kpiSub[2].Text = "NVML 编码引擎";
            sparks[2].Push(snap.NvmlGpuEncode);

            kpiValues[3].Text = string.Format("{0} / {1}",
                snap.SystemCpu >= 0 ? snap.SystemCpu.ToString("F0") + "%" : "—",
                snap.NvmlGpuActive >= 0 ? snap.NvmlGpuActive.ToString("F0") + "%" : "—");
            kpiSub[3].Text = snap.FreeRamMB >= 0
                ? string.Format("可用内存 {0:F1} GB · 工具 {1}", snap.FreeRamMB / 1024.0, BenchStorage.Fmt(snap.ToolCpu, "%"))
                : "系统总负载";
            sparks[3].Push(snap.SystemCpu);

            areaChart.Push(snap.TimestampUtc, snap.StreamPipelineCpu, snap.StreamPipelineGpu3D);

            breakdownRows.Children.Clear();
            ComponentMetrics topCpu = null, top3D = null;
            double maxCpu = 0, max3D = 0;
            bool anySampleFail = false;

            foreach (var c in snap.Components) {
                if (c.Running && (c.CpuSampleFailed || c.GpuSampleFailed)) anySampleFail = true;
                if (c.Key != "game") {
                    if (!c.CpuSampleFailed && c.CpuPercent > maxCpu) { maxCpu = c.CpuPercent; topCpu = c; }
                    if (!c.GpuSampleFailed && c.Gpu3DPercent > max3D) { max3D = c.Gpu3DPercent; top3D = c; }
                }

                var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
                double[] ws = { 2.0, 1.0, 1.8, 1.8, 0.9, 1.0 };
                foreach (var w in ws) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });

                var nameEl = Theme.Text(c.Name, 14, c.Running ? Theme.Ink : Theme.Muted, true);
                Grid.SetColumn(nameEl, 0); g.Children.Add(nameEl);

                var stPill = Theme.Pill(c.Running ? "运行 ×" + c.ProcessCount : "未启动",
                    c.Running ? Theme.EmeraldSoft : Theme.WellBg,
                    c.Running ? Theme.Emerald : Theme.Subtle, 11.5);
                stPill.HorizontalAlignment = HorizontalAlignment.Left;
                Grid.SetColumn(stPill, 1); g.Children.Add(stPill);

                string cpuColor = c.CpuPercent >= 6 ? Theme.Rose : (c.CpuPercent >= 3 ? Theme.Amber : Theme.Cyan);
                var cpuBar = Charts.InlineMeter(c.CpuSampleFailed ? -1 : c.CpuPercent, 15.0, "%", cpuColor, c.Running && c.Key != "game" && c.CpuSampleFailed);
                cpuBar.Margin = new Thickness(0, 0, 14, 0);
                Grid.SetColumn(cpuBar, 2); g.Children.Add(cpuBar);

                string gpuColor = c.Gpu3DPercent >= 6 ? Theme.Rose : (c.Gpu3DPercent >= 3 ? Theme.Amber : Theme.Indigo);
                var gpuBar = Charts.InlineMeter(c.Gpu3DPercent, c.Key == "game" ? 100.0 : 15.0, "%", gpuColor, c.Running && c.GpuSampleFailed);
                gpuBar.Margin = new Thickness(0, 0, 14, 0);
                Grid.SetColumn(gpuBar, 3); g.Children.Add(gpuBar);

                var encTxt = Theme.Mono(BenchStorage.Fmt(c.GpuEncodePercent, "%"), 13, Theme.Muted);
                encTxt.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(encTxt, 4); g.Children.Add(encTxt);

                var memTxt = Theme.Mono(BenchStorage.Fmt(c.MemoryMB, " MB"), 13, Theme.Muted);
                memTxt.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(memTxt, 5); g.Children.Add(memTxt);

                breakdownRows.Children.Add(new Border {
                    Child = g,
                    Background = Theme.Brush(Theme.WellBg),
                    BorderBrush = Theme.Brush(Theme.BorderSoft),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(14, 8, 14, 8),
                    Margin = new Thickness(0, 0, 0, 6)
                });
            }

            if ((topCpu != null && maxCpu >= 0.5) || (top3D != null && max3D >= 0.5)) {
                var hints = new List<string>();
                if (topCpu != null && maxCpu >= 0.5) hints.Add(string.Format("CPU 最高：{0} ({1})", topCpu.Name, BenchStorage.Fmt(topCpu.CpuPercent, "%")));
                if (top3D != null && max3D >= 0.5) hints.Add(string.Format("GPU 3D 最高：{0} ({1})", top3D.Name, BenchStorage.Fmt(top3D.Gpu3DPercent, "%")));
                bottleneckHint.Text = "主要负载来源 — " + string.Join("  ·  ", hints);
                bottleneckHint.Foreground = Theme.Brush(Theme.Amber);
            } else if (anySampleFail) {
                bottleneckHint.Text = "部分组件计数器正在建立基线，等待下一次完整采样…";
                bottleneckHint.Foreground = Theme.Brush(Theme.Muted);
            } else {
                bottleneckHint.Text = "当前未检测到高负载直播组件；开启抖音直播伴侣、OBS 或 VTube Studio 后自动更新。";
                bottleneckHint.Foreground = Theme.Brush(Theme.Muted);
            }
        }
    }
}
