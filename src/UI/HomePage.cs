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
    /// - Clean Mode (default): Click-only capture checklist, one-click preview control and no polling.
    /// - Debug Mode: Full KPI sparklines, 60s dual area chart, CPU topology map, and per-component breakdown.
    /// </summary>
    public sealed class HomePage {
        public ScrollViewer Root { get; private set; }
        readonly MainWindow host;
        ComboBox gamePicker;
        CheckBox live2dToggle;
        TextBlock heroTitle, heroSubtitle;

        StackPanel cleanContainer;
        internal CapturePanel Capture { get; private set; }
        Button stopIsolation;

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
        TextBlock bottleneckHint, otherCpu;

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
            heroSubtitle = Theme.Text("检查游戏画面与直播输出", 13.5, Theme.Muted);
            heroSubtitle.Margin = new Thickness(0, 4, 0, 0);
            tBox.Children.Add(heroTitle);
            tBox.Children.Add(heroSubtitle);
            header.Children.Add(tBox);
            page.Children.Add(header);

            // =========================================================================
            // 1. CLEAN MODE VIEW (Default — Ultra-Minimal, Spacious, High-Readability)
            // =========================================================================
            cleanContainer = new StackPanel();

            Capture = new CapturePanel(host);
            cleanContainer.Children.Add(Capture.Root);

            stopIsolation = Theme.ActionButton("停止隔离实验并还原", Theme.AmberSoft, Theme.Amber, host.ToggleIsolation);
            stopIsolation.HorizontalAlignment = HorizontalAlignment.Left;
            stopIsolation.Margin = new Thickness(0, 0, 0, 10);
            cleanContainer.Children.Add(stopIsolation);

            // Quiet Footer Strip
            var footRow = new DockPanel { Margin = new Thickness(4, 2, 4, 0) };
            var dbgJump = Theme.ActionButton("开启调试与评测 →", Theme.WellBg, Theme.Muted, () => host.SetDebugMode(true, true), 14, 7);
            dbgJump.FontSize = 13;
            DockPanel.SetDock(dbgJump, Dock.Right);
            footRow.Children.Add(dbgJump);
            var footNote = Theme.Text("零监控模式  ·  仅在点击时读取捕获日志", 13, Theme.Muted);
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
            dbgIsoBadge = Theme.Pill("系统调度", Theme.WellBg, Theme.Muted, 12);
            DockPanel.SetDock(dbgIsoBadge, Dock.Right);
            isoHead.Children.Add(dbgIsoBadge);
            isoHead.Children.Add(Theme.Text("CPU 调度", 15, Theme.Ink, true));
            isoBody.Children.Add(isoHead);

            dbgIsoDetail = Theme.Text(host.Topology.StrategySummary, 13, Theme.Muted);
            isoBody.Children.Add(dbgIsoDetail);

            coreMapHost = new ContentControl {
                Content = Charts.CoreTopologyGrid(host.Topology, false),
                Margin = new Thickness(0, 6, 0, 10)
            };
            isoBody.Children.Add(coreMapHost);

            var isoActions = new DockPanel();
            var tuneLink = Theme.ActionButton("调度选项", Theme.WellBg, Theme.InkSoft, () => host.NavigateToTuneTab(0), 14, 8);
            DockPanel.SetDock(tuneLink, Dock.Left);
            isoActions.Children.Add(tuneLink);
            dbgIsoBtn = Theme.PrimaryButton("捕获体检", () => {
                if (host.IsIsolationRunning || host.HasIsolationTargets) host.ToggleIsolation();
                else host.Navigate(3);
            }, 18, 8);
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
            otherCpu = Theme.Text("", 13, Theme.Muted);
            otherCpu.Margin = new Thickness(0, 6, 0, 0);
            breakCardBody.Children.Add(otherCpu);
            debugContainer.Children.Add(Theme.Card(breakCardBody, 20, 16));

            page.Children.Add(debugContainer);

            Root = Theme.DarkScroll(page);
            UpdateIsolation(false, null);
            ReloadGames();
        }

        string BuildSimpleCoreSummary() {
            if (host.HasIsolationTargets) return host.Topology.StrategySummary + "，需手动开启";
            return string.Format("{0} 核 {1} 线程 · 未限制伴侣与面捕的可用核心",
                host.Topology.PhysicalCores, host.Topology.LogicalProcessors);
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
                heroSubtitle.Text = "每 2 秒更新直播链路与系统资源占用";
                cleanContainer.Visibility = Visibility.Collapsed;
                debugContainer.Visibility = Visibility.Visible;
            } else {
                heroTitle.Text = "轻跑控制台";
                heroSubtitle.Text = "检查游戏画面与直播输出";
                cleanContainer.Visibility = Visibility.Visible;
                debugContainer.Visibility = Visibility.Collapsed;
                RefreshCleanOverview();
            }
        }

        public void RefreshCleanOverview() {
            if (!host.Config.DebugMode) Capture.Overview();
        }

        static StackPanel LegendChip(string hex, string text) {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = Theme.Brush(hex), Margin = new Thickness(0, 0, 5, 0) });
            sp.Children.Add(Theme.Text(text, 12.5, Theme.Muted));
            return sp;
        }

        static Grid MetricGrid() {
            var g = new Grid();
            double[] ws = { 2.1, 1.15, 1.1, 1.1, 1, 1, 1, 1, 1.28 };
            foreach (var w in ws) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
            return g;
        }

        static Grid BuildTableHeader() {
            var g = MetricGrid();
            g.Margin = new Thickness(0, 2, 0, 8);
            string[] cols = { "组件", "进程", "CPU", "3D", "复制", "计算", "编码", "解码", "内存" };
            for (int i = 0; i < cols.Length; i++) {
                var t = Theme.Text(cols[i], 13, Theme.Muted, true);
                if (i >= 2) t.HorizontalAlignment = HorizontalAlignment.Right;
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
                RefreshCleanOverview();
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
            stopIsolation.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            if (!running) {
                dbgIsoBtn.Content = host.HasIsolationTargets ? "开启隔离实验" : "捕获体检";
                dbgIsoBtn.Background = Theme.Grad("#38BDF8", "#60A5FA", 15);
                dbgIsoBtn.Foreground = Theme.Brush(Theme.CyanInk);
                SetPill(dbgIsoBadge, "系统调度", Theme.WellBg, Theme.Muted);
                dbgIsoDetail.Text = BuildSimpleCoreSummary();
            } else {
                bool warn = st != null && ((st.Errors > 0 && st.IsolatedProcesses == 0) || !st.FullyRestored || st.ExternalConflicts > 0);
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
                if (c.Key == "mate_ui" || c.Key == "media_sdk" || c.Key == "vts" || c.Key == "face" || c.Key == "obs") {
                    if (c.Running && (c.CpuSampleFailed || c.GpuSampleFailed)) anySampleFail = true;
                    if (!c.CpuSampleFailed && c.CpuPercent > maxCpu) { maxCpu = c.CpuPercent; topCpu = c; }
                    if (!c.GpuSampleFailed && c.Gpu3DPercent > max3D) { max3D = c.Gpu3DPercent; top3D = c; }
                }

                var g = MetricGrid();

                var nameEl = Theme.Text(c.Name, 14, c.Running ? Theme.Ink : Theme.Muted, true);
                Grid.SetColumn(nameEl, 0); g.Children.Add(nameEl);

                var stPill = Theme.Text(c.Running ? "× " + c.ProcessCount : "未启动",
                    13, c.Running ? Theme.Emerald : Theme.Subtle);
                Grid.SetColumn(stPill, 1); g.Children.Add(stPill);
                double[] metrics = { c.CpuSampleFailed ? -1 : c.CpuPercent, c.GpuSampleFailed ? -1 : c.Gpu3DPercent,
                    c.GpuCopyPercent, c.GpuComputePercent, c.GpuEncodePercent, c.GpuDecodePercent, c.MemoryMB };
                for (int i = 0; i < metrics.Length; i++) {
                    string color = metrics[i] < 0 ? Theme.Subtle : (i == 0 ? Theme.Cyan : (i == 1 ? Theme.Indigo : Theme.InkSoft));
                    var value = Theme.Mono(BenchStorage.Fmt(metrics[i], i == 6 ? " MB" : "%"), 13, color);
                    value.HorizontalAlignment = HorizontalAlignment.Right;
                    Grid.SetColumn(value, i + 2);
                    g.Children.Add(value);
                }
                breakdownRows.Children.Add(new Border {
                    Child = g,
                    BorderBrush = Theme.Brush(Theme.BorderSoft),
                    BorderThickness = new Thickness(0, 1, 0, 0),
                    Padding = new Thickness(0, 10, 0, 10)
                });
            }
            otherCpu.Text = "其余 CPU（含统计残差） " + BenchStorage.Fmt(snap.OtherCpu, "%") +
                "    ·    横线表示缺测或未启动。各 GPU 引擎可并行工作。";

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
