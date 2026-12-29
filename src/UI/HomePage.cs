using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Shapes;
using MateLite.Core;

namespace MateLite.UI {
    public sealed class HomePage {
        public ScrollViewer Root { get; private set; }
        readonly MainWindow host;
        ComboBox gamePicker;
        CheckBox live2dToggle;
        Button isolateBtn;
        TextBlock isoStatusTitle, isoStatusDetail;
        Border isoBadge;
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
            var page = new StackPanel { Margin = new Thickness(26, 16, 26, 24) };

            // Top action bar: Title + Game Picker + Live2D switch + Safe Launch
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            var rightTools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            gamePicker = Theme.DarkComboBox(210);
            gamePicker.SelectionChanged += delegate { OnGameChanged(); };
            gamePicker.Margin = new Thickness(0, 0, 12, 0);
            rightTools.Children.Add(gamePicker);

            live2dToggle = Theme.Switch("Live2D", host.Config.UseLive2D, v => {
                host.Config.UseLive2D = v;
                host.SaveConfig();
                host.SyncWorkerPolicy();
                host.RefreshAll();
            });
            live2dToggle.Margin = new Thickness(0, 0, 12, 0);
            rightTools.Children.Add(live2dToggle);

            var launchBtn = Theme.ActionButton("安全启动伴侣", Theme.CardAltBg, Theme.Ink, () => host.SafeLaunch(), 14, 7);
            rightTools.Children.Add(launchBtn);
            DockPanel.SetDock(rightTools, Dock.Right);
            header.Children.Add(rightTools);

            var tBox = new StackPanel();
            tBox.Children.Add(Theme.Text("实时监控与核心隔离", 22, Theme.Ink, true));
            tBox.Children.Add(Theme.Text("直观透视直播链路开销 · 隔离干扰核心 · 守护游戏帧时间", 12, Theme.Muted));
            header.Children.Add(tBox);
            page.Children.Add(header);

            // 4 KPI Cards with mini vector sparklines
            var kpiGrid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 14) };
            string[] titles = { "直播链路 CPU", "直播链路 GPU 3D", "NVENC 编码器", "系统 CPU / GPU 活跃率" };
            string[] colors = { Theme.Cyan, Theme.Amber, Theme.Emerald, Theme.Indigo };
            for (int i = 0; i < 4; i++) {
                var box = new StackPanel();
                var topRow = new DockPanel();
                var dot = new Ellipse { Width = 7, Height = 7, Fill = Theme.Brush(colors[i]) };
                DockPanel.SetDock(dot, Dock.Right);
                topRow.Children.Add(dot);
                topRow.Children.Add(Theme.Text(titles[i], 12, Theme.Muted, true));
                box.Children.Add(topRow);

                var mid = new DockPanel { Margin = new Thickness(0, 8, 0, 4) };
                sparks[i] = new Charts.Sparkline(colors[i], 64, 24);
                DockPanel.SetDock(sparks[i], Dock.Right);
                mid.Children.Add(sparks[i]);
                kpiValues[i] = Theme.Mono("—", 22, Theme.Ink, true);
                mid.Children.Add(kpiValues[i]);
                box.Children.Add(mid);

                kpiSub[i] = Theme.Text("等待采样…", 11, Theme.Subtle);
                box.Children.Add(kpiSub[i]);

                var card = Theme.Card(box, 16, 13);
                card.Margin = new Thickness(i == 0 ? 0 : 6, 0, i == 3 ? 0 : 6, 0);
                kpiGrid.Children.Add(card);
            }
            page.Children.Add(kpiGrid);

            // Middle 2-Column Split: Left = Real-Time Dual Area Chart | Right = CPU Core Topology & Isolation Control
            var split = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });

            // Left: Live Dual Area Chart Card
            var chartCardBody = new StackPanel();
            var chHead = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var chLeg = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            chLeg.Children.Add(LegendChip(Theme.Cyan, "链路 CPU"));
            var l2 = LegendChip(Theme.Amber, "链路 3D");
            l2.Margin = new Thickness(12, 0, 0, 0);
            chLeg.Children.Add(l2);
            DockPanel.SetDock(chLeg, Dock.Right);
            chHead.Children.Add(chLeg);
            chHead.Children.Add(Theme.Text("实时资源曲线（最近 60 秒）", 14.5, Theme.Ink, true));
            chartCardBody.Children.Add(chHead);

            areaChart = new Charts.LiveAreaChart(Theme.Cyan, Theme.Amber, 152);
            chartCardBody.Children.Add(areaChart);
            var chartCard = Theme.Card(chartCardBody, 18, 14);
            chartCard.Margin = new Thickness(0);
            Grid.SetColumn(chartCard, 0);
            split.Children.Add(chartCard);

            // Right: CPU Topology Visual Grid + Primary Isolation Control
            var isoBody = new StackPanel();
            var isoHead = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            isoBadge = Theme.Pill("待机中", Theme.WellBg, Theme.Muted, 11);
            DockPanel.SetDock(isoBadge, Dock.Right);
            isoHead.Children.Add(isoBadge);
            isoStatusTitle = Theme.Text("CPU 核心隔离引擎", 14.5, Theme.Ink, true);
            isoHead.Children.Add(isoStatusTitle);
            isoBody.Children.Add(isoHead);

            isoStatusDetail = Theme.Text(host.Topology.StrategySummary, 12, Theme.Muted);
            isoBody.Children.Add(isoStatusDetail);

            coreMapHost = new ContentControl {
                Content = Charts.CoreTopologyGrid(host.Topology, false),
                Margin = new Thickness(0, 4, 0, 8)
            };
            isoBody.Children.Add(coreMapHost);

            var isoActions = new DockPanel();
            var tuneLink = Theme.ActionButton("调整隔离策略", Theme.WellBg, Theme.InkSoft, () => host.Navigate(1), 12, 8);
            DockPanel.SetDock(tuneLink, Dock.Left);
            isoActions.Children.Add(tuneLink);
            isolateBtn = Theme.PrimaryButton("开启实时核心隔离", () => host.ToggleIsolation(), 18, 8);
            isolateBtn.HorizontalAlignment = HorizontalAlignment.Right;
            isoActions.Children.Add(isolateBtn);
            isoBody.Children.Add(isoActions);

            var isoCard = Theme.Card(isoBody, 18, 14, Theme.CardBg, "#25344E");
            isoCard.Margin = new Thickness(0);
            Grid.SetColumn(isoCard, 2);
            split.Children.Add(isoCard);

            page.Children.Add(split);

            // Bottom Card: Visual Bottleneck Breakdown with Inline Progress Meters
            var breakCard = new StackPanel();
            var bHead = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var goTune = Theme.ActionButton("前往优化瓶颈 →", Theme.CyanSoft, Theme.Cyan, () => host.Navigate(1), 12, 5);
            DockPanel.SetDock(goTune, Dock.Right);
            bHead.Children.Add(goTune);
            bHead.Children.Add(Theme.Text("组件实时耗时拆解（含比例进度条）", 15, Theme.Ink, true));
            breakCard.Children.Add(bHead);

            bottleneckHint = Theme.Text("等待首次采样…", 12, Theme.Cyan);
            bottleneckHint.Margin = new Thickness(0, 0, 0, 10);
            breakCard.Children.Add(bottleneckHint);

            breakCard.Children.Add(BuildTableHeader());
            breakdownRows = new StackPanel();
            breakCard.Children.Add(breakdownRows);
            page.Children.Add(Theme.Card(breakCard, 20, 16));

            Root = Theme.DarkScroll(page);
            ReloadGames();
        }

        static StackPanel LegendChip(string hex, string text) {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = Theme.Brush(hex), Margin = new Thickness(0, 0, 5, 0) });
            sp.Children.Add(Theme.Text(text, 11.5, Theme.Muted));
            return sp;
        }

        static Grid BuildTableHeader() {
            var g = new Grid { Margin = new Thickness(0, 2, 0, 8) };
            double[] ws = { 2.0, 1.0, 1.8, 1.8, 0.9, 1.0 };
            foreach (var w in ws) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
            string[] cols = { "组件", "状态", "CPU 占比", "GPU 3D 占比", "编码", "内存" };
            for (int i = 0; i < 6; i++) {
                var t = Theme.Text(cols[i], 11.5, Theme.Subtle, true);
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
                // L-R06: Always include currently configured game if not auto-discovered so UI & config never diverge!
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
                isolateBtn.Content = "开启实时核心隔离";
                isolateBtn.Background = Theme.Grad("#38BDF8", "#60A5FA", 15);
                isolateBtn.Foreground = Theme.Brush(Theme.CyanInk);
                isoBadge.Background = Theme.Brush(Theme.WellBg);
                ((TextBlock)isoBadge.Child).Text = "待机中";
                ((TextBlock)isoBadge.Child).Foreground = Theme.Brush(Theme.Muted);
                isoStatusDetail.Text = host.Topology.StrategySummary;
            } else {
                bool warn = st != null && st.Errors > 0 && st.IsolatedProcesses == 0;
                isolateBtn.Content = "停止并还原";
                isolateBtn.Background = Theme.Brush(Theme.EmeraldSoft);
                isolateBtn.Foreground = Theme.Brush(Theme.Emerald);
                isoBadge.Background = Theme.Brush(warn ? Theme.AmberSoft : Theme.EmeraldSoft);
                ((TextBlock)isoBadge.Child).Text = st != null ? st.State : "运行中";
                ((TextBlock)isoBadge.Child).Foreground = Theme.Brush(warn ? Theme.Amber : Theme.Emerald);
                isoStatusDetail.Text = st != null && !string.IsNullOrEmpty(st.Detail) ? st.Detail : host.Topology.StrategySummary;
            }
        }

        public void UpdateTelemetry(TelemetrySnapshot snap) {
            if (snap == null) return;

            kpiValues[0].Text = BenchStorage.Fmt(snap.StreamPipelineCpu, "%");
            kpiSub[0].Text = snap.StreamApp + (host.Config.UseLive2D ? " + Live2D" : "");
            sparks[0].Push(snap.StreamPipelineCpu); // L-R03: Push <0 as explicit gap break

            kpiValues[1].Text = BenchStorage.Fmt(snap.StreamPipelineGpu3D, "%");
            kpiSub[1].Text = snap.UsedVramMB >= 0 ? "已用显存 " + snap.UsedVramMB.ToString("F0") + " MB（主适配器 3D）" : "主适配器 3D 引擎占比";
            sparks[1].Push(snap.StreamPipelineGpu3D);

            kpiValues[2].Text = BenchStorage.Fmt(snap.NvmlGpuEncode, "%");
            kpiSub[2].Text = "NVML 编码引擎（设备 0）";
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

            foreach (var c in snap.Components) {
                // 低-03: Include OBS in streaming component ranking; separate CPU vs 3D leaders (no "耗电" claim)
                if (c.Key != "game") {
                    if (!c.CpuSampleFailed && c.CpuPercent > maxCpu) { maxCpu = c.CpuPercent; topCpu = c; }
                    if (!c.GpuSampleFailed && c.Gpu3DPercent > max3D) { max3D = c.Gpu3DPercent; top3D = c; }
                }

                var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
                double[] ws = { 2.0, 1.0, 1.8, 1.8, 0.9, 1.0 };
                foreach (var w in ws) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });

                var nameEl = Theme.Text(c.Name, 13, c.Running ? Theme.Ink : Theme.Muted, true);
                Grid.SetColumn(nameEl, 0); g.Children.Add(nameEl);

                var stPill = Theme.Pill(c.Running ? "运行 ×" + c.ProcessCount : "未启动",
                    c.Running ? Theme.EmeraldSoft : Theme.WellBg,
                    c.Running ? Theme.Emerald : Theme.Subtle, 10.5);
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

                var encTxt = Theme.Mono(BenchStorage.Fmt(c.GpuEncodePercent, "%"), 12, Theme.Muted);
                encTxt.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(encTxt, 4); g.Children.Add(encTxt);

                var memTxt = Theme.Mono(BenchStorage.Fmt(c.MemoryMB, " MB"), 12, Theme.Muted);
                memTxt.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(memTxt, 5); g.Children.Add(memTxt);

                breakdownRows.Children.Add(new Border {
                    Child = g,
                    Background = Theme.Brush(Theme.WellBg),
                    BorderBrush = Theme.Brush(Theme.BorderSoft),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(12, 7, 12, 7),
                    Margin = new Thickness(0, 0, 0, 6)
                });
            }

            if ((topCpu != null && maxCpu >= 0.5) || (top3D != null && max3D >= 0.5)) {
                var hints = new List<string>();
                if (topCpu != null && maxCpu >= 0.5) hints.Add(string.Format("CPU 最高：{0} ({1})", topCpu.Name, BenchStorage.Fmt(topCpu.CpuPercent, "%")));
                if (top3D != null && max3D >= 0.5) hints.Add(string.Format("GPU 3D 最高：{0} ({1})", top3D.Name, BenchStorage.Fmt(top3D.Gpu3DPercent, "%")));
                bottleneckHint.Text = "当前直播组件主要负载来源 — " + string.Join("  ·  ", hints);
                bottleneckHint.Foreground = Theme.Brush(Theme.Amber);
            } else {
                bottleneckHint.Text = "当前未检测到高负载直播组件；开启抖音直播伴侣、OBS 或 VTube Studio 后将自动绘制曲线。";
                bottleneckHint.Foreground = Theme.Brush(Theme.Muted);
            }
        }
    }
}
