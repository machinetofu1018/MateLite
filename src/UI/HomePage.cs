using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using MateLite.Core;

namespace MateLite.UI {
    public sealed class HomePage {
        public ScrollViewer Root { get; private set; }
        readonly MainWindow host;
        ComboBox gamePicker;
        CheckBox live2dToggle;
        Button isolateBtn;
        TextBlock isoStatusTitle, isoStatusDetail, topoBanner;
        TextBlock[] kpiValues = new TextBlock[4];
        TextBlock[] kpiSub = new TextBlock[4];
        StackPanel breakdownRows;
        TextBlock bottleneckHint;
        List<Tuple<string, string>> discoveredGames = new List<Tuple<string, string>>();
        bool bindingGames;

        public HomePage(MainWindow owner) {
            host = owner;
            Build();
        }

        void Build() {
            var page = new StackPanel { Margin = new Thickness(28, 12, 28, 24) };

            // Top header bar
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
            var safeLaunch = Theme.ActionButton("安全启动伴侣", Theme.CardAltBg, Theme.Ink, () => host.SafeLaunch());
            DockPanel.SetDock(safeLaunch, Dock.Right);
            header.Children.Add(safeLaunch);

            var titleStack = new StackPanel();
            titleStack.Children.Add(Theme.Text("一键轻跑", 24, Theme.Ink, true));
            titleStack.Children.Add(Theme.Text("隔离后台干扰核 · 减少 3D 渲染抢占 · 让抖音直播伴侣更接近 OBS 手感", 12.5, Theme.Muted));
            header.Children.Add(titleStack);
            page.Children.Add(header);

            // Scenario bar
            var sceneRow = new DockPanel();
            var rightScene = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            live2dToggle = Theme.Toggle("Live2D + 面捕场景", host.Config.UseLive2D, v => {
                host.Config.UseLive2D = v;
                host.SaveConfig();
                host.SyncWorkerPolicy();
                host.RefreshAll();
            });
            live2dToggle.Margin = new Thickness(0, 0, 14, 0);
            rightScene.Children.Add(live2dToggle);
            var refreshGamesBtn = Theme.ActionButton("刷新游戏", Theme.CardAltBg, Theme.Muted, ReloadGames, 12, 5);
            rightScene.Children.Add(refreshGamesBtn);
            DockPanel.SetDock(rightScene, Dock.Right);
            sceneRow.Children.Add(rightScene);

            var leftScene = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var lbl = Theme.Text("当前游戏", 13, Theme.Muted, true);
            lbl.Margin = new Thickness(0, 0, 10, 0);
            leftScene.Children.Add(lbl);
            gamePicker = Theme.DarkComboBox(240, false);
            gamePicker.SelectionChanged += delegate { OnGameChanged(); };
            leftScene.Children.Add(gamePicker);
            sceneRow.Children.Add(leftScene);
            page.Children.Add(Theme.Card(sceneRow, 18, 12));

            // Hero Isolation Control Card
            var hero = new DockPanel();
            isolateBtn = Theme.ActionButton("开启实时核心隔离", Theme.Accent, Theme.AccentDark, () => host.ToggleIsolation(), 22, 12);
            isolateBtn.FontSize = 14;
            isolateBtn.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(isolateBtn, Dock.Right);
            hero.Children.Add(isolateBtn);

            var heroLeft = new StackPanel { Margin = new Thickness(0, 0, 20, 0) };
            isoStatusTitle = Theme.Text("实时核心隔离未开启", 18, Theme.Ink, true);
            isoStatusDetail = Theme.Text("开启后在游戏前台自动将伴侣 Electron 渲染与 Live2D 圈养至隔离核，保护 MediaSDK 推流不掉帧。", 13, Theme.Muted);
            isoStatusDetail.Margin = new Thickness(0, 6, 0, 6);
            topoBanner = Theme.Text(host.Topology.BrandName + "  ·  " + host.Topology.StrategySummary, 12, Theme.Accent, true);
            heroLeft.Children.Add(isoStatusTitle);
            heroLeft.Children.Add(isoStatusDetail);
            heroLeft.Children.Add(topoBanner);
            hero.Children.Add(heroLeft);
            page.Children.Add(Theme.Card(hero, 22, 18, Theme.CardAltBg));

            // 4 KPI Cards
            var kpiGrid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 14) };
            string[] titles = { "直播链路 CPU", "直播链路 GPU 3D", "整卡编码器", "系统 CPU / 整卡 GPU" };
            string[] colors = { Theme.Accent, Theme.Amber, Theme.Green, Theme.Blue };
            for (int i = 0; i < 4; i++) {
                var box = new StackPanel();
                box.Children.Add(Theme.Text(titles[i], 12.5, Theme.Muted, true));
                kpiValues[i] = Theme.Text("—", 24, colors[i], true);
                kpiValues[i].Margin = new Thickness(0, 6, 0, 4);
                kpiSub[i] = Theme.Text("采样中…", 11.5, Theme.Muted);
                box.Children.Add(kpiValues[i]);
                box.Children.Add(kpiSub[i]);
                var card = Theme.Card(box, 16, 14);
                card.Margin = new Thickness(i == 0 ? 0 : 6, 0, i == 3 ? 0 : 6, 0);
                kpiGrid.Children.Add(card);
            }
            page.Children.Add(kpiGrid);

            // Live Pipeline Breakdown Card
            var breakCard = new StackPanel();
            var bHead = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var goTune = Theme.ActionButton("去优化瓶颈 →", Theme.AccentSoft, Theme.Accent, () => host.Navigate(1), 12, 5);
            DockPanel.SetDock(goTune, Dock.Right);
            bHead.Children.Add(goTune);
            bHead.Children.Add(Theme.Text("实时瓶颈拆解（谁在吃掉您的性能？）", 16, Theme.Ink, true));
            breakCard.Children.Add(bHead);

            bottleneckHint = Theme.Text("等待首次采样…", 12.5, Theme.Amber);
            bottleneckHint.Margin = new Thickness(0, 0, 0, 10);
            breakCard.Children.Add(bottleneckHint);

            // Table header
            breakCard.Children.Add(BuildRow("组件", "状态", "CPU", "GPU 3D", "编码", "内存", true, Theme.Muted));
            breakdownRows = new StackPanel();
            breakCard.Children.Add(breakdownRows);
            page.Children.Add(Theme.Card(breakCard, 20, 16));

            Root = new ScrollViewer {
                Content = page,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };

            ReloadGames();
        }

        public void ReloadGames() {
            bindingGames = true;
            try {
                discoveredGames = MateOptimizer.DiscoverGames();
                gamePicker.Items.Clear();
                foreach (var g in discoveredGames) gamePicker.Items.Add(g.Item2);
                var match = discoveredGames.FirstOrDefault(x => string.Equals(x.Item1, host.Config.GameProcess, StringComparison.OrdinalIgnoreCase));
                if (match != null) {
                    gamePicker.SelectedItem = match.Item2;
                } else {
                    gamePicker.Text = host.Config.GameProcess;
                }
            } finally {
                bindingGames = false;
            }
        }

        void OnGameChanged() {
            if (bindingGames) return;
            string text = (gamePicker.SelectedItem as string) ?? gamePicker.Text ?? "";
            if (string.IsNullOrWhiteSpace(text)) return;
            var match = discoveredGames.FirstOrDefault(x => x.Item2 == text);
            string proc = match != null ? match.Item1 : text.Trim();
            if (proc.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) proc = proc.Substring(0, proc.Length - 4);
            if (!string.Equals(proc, host.Config.GameProcess, StringComparison.OrdinalIgnoreCase)) {
                host.Config.GameProcess = proc;
                host.Config.GameDisplayName = proc;
                host.SaveConfig();
                host.SyncWorkerPolicy();
            }
        }

        public void UpdateIsolation(bool running, IsolationStatus st) {
            if (!running) {
                isolateBtn.Content = "开启实时核心隔离";
                isolateBtn.Background = Theme.Brush(Theme.Accent);
                isolateBtn.Foreground = Theme.Brush(Theme.AccentDark);
                isoStatusTitle.Text = "实时核心隔离未开启";
                isoStatusTitle.Foreground = Theme.Brush(Theme.Ink);
                isoStatusDetail.Text = "开启后自动将伴侣 Electron 渲染与 Live2D 圈养至隔离核，并对网页渲染施加 15% 软限速，严密保护 MediaSDK 推流。";
            } else {
                isolateBtn.Content = "停止并还原调度";
                isolateBtn.Background = Theme.Brush(Theme.GreenSoft);
                isolateBtn.Foreground = Theme.Brush(Theme.Green);
                isoStatusTitle.Text = "●  " + (st != null ? st.State : "运行中");
                isoStatusTitle.Foreground = Theme.Brush(st != null && st.Errors > 0 && st.IsolatedProcesses == 0 ? Theme.Amber : Theme.Green);
                isoStatusDetail.Text = st != null && !string.IsNullOrEmpty(st.Detail) ? st.Detail : "正在监测游戏前台状态…";
            }
        }

        public void UpdateTelemetry(TelemetrySnapshot snap) {
            if (snap == null) return;
            kpiValues[0].Text = BenchStorage.Fmt(snap.StreamPipelineCpu, "%");
            kpiSub[0].Text = host.Config.UseLive2D ? "伴侣 + 合成 + VTS + 面捕" : "伴侣界面 + 采集合成";

            kpiValues[1].Text = BenchStorage.Fmt(snap.StreamPipelineGpu3D, "%");
            kpiSub[1].Text = snap.UsedVramMB >= 0 ? "整卡已用显存 " + snap.UsedVramMB.ToString("F0") + " MB" : "3D 渲染合成占比";

            kpiValues[2].Text = BenchStorage.Fmt(snap.TotalGpuEncode, "%");
            kpiSub[2].Text = "NVENC 独立硬件编码引擎";

            kpiValues[3].Text = string.Format("{0} / {1}",
                snap.SystemCpu >= 0 ? snap.SystemCpu.ToString("F0") + "%" : "—",
                snap.TotalGpu3D >= 0 ? snap.TotalGpu3D.ToString("F0") + "%" : "—");
            kpiSub[3].Text = snap.FreeRamMB >= 0
                ? string.Format("可用内存 {0:F1} GB · 工具自身 {1}", snap.FreeRamMB / 1024.0, BenchStorage.Fmt(snap.ToolCpu, "%"))
                : "系统总资源占用";

            breakdownRows.Children.Clear();
            ComponentMetrics topHog = null;
            double topScore = 0;

            foreach (var c in snap.Components) {
                double score = Math.Max(0, c.CpuPercent) + Math.Max(0, c.Gpu3DPercent);
                if (c.Key != "game" && c.Key != "obs" && score > topScore) {
                    topScore = score;
                    topHog = c;
                }
                string status = c.Running ? string.Format("运行中 ×{0}", c.ProcessCount) : "未启动";
                string color = c.Running ? Theme.Ink : Theme.Muted;
                if (c.Key != "game" && (c.CpuPercent >= 4.0 || c.Gpu3DPercent >= 4.0)) color = Theme.Amber;
                breakdownRows.Children.Add(BuildRow(
                    c.Name,
                    status,
                    BenchStorage.Fmt(c.CpuPercent, "%"),
                    BenchStorage.Fmt(c.Gpu3DPercent, "%"),
                    BenchStorage.Fmt(c.GpuEncodePercent, "%"),
                    BenchStorage.Fmt(c.MemoryMB, " MB"),
                    false,
                    color));
            }

            if (topHog != null && topScore >= 1.0) {
                bottleneckHint.Text = string.Format("当前头号直播耗电来源：{0}（CPU {1} · GPU 3D {2}）— 建议在「核心优化」中针对性降载。",
                    topHog.Name, BenchStorage.Fmt(topHog.CpuPercent, "%"), BenchStorage.Fmt(topHog.Gpu3DPercent, "%"));
            } else {
                bottleneckHint.Text = "当前未检测到高负载直播组件；开启抖音直播伴侣或 VTube Studio 后将实时定位瓶颈。";
            }
        }

        static Grid BuildRow(string c1, string c2, string c3, string c4, string c5, string c6, bool header, string color) {
            var g = new Grid { Margin = new Thickness(0, header ? 2 : 5, 0, header ? 6 : 5) };
            double[] widths = { 2.4, 1.3, 1.0, 1.0, 1.0, 1.1 };
            foreach (var w in widths) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
            string[] vals = { c1, c2, c3, c4, c5, c6 };
            for (int i = 0; i < 6; i++) {
                var t = Theme.Text(vals[i], header ? 12 : 13, color, header || i == 0);
                if (i >= 2) t.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(t, i);
                g.Children.Add(t);
            }
            return g;
        }
    }
}
