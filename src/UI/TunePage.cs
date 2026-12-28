using System;
using System.Windows;
using System.Windows.Controls;
using MateLite.Core;

namespace MateLite.UI {
    public sealed class TunePage {
        public ScrollViewer Root { get; private set; }
        readonly MainWindow host;

        TextBlock mateAuditText, vtsAuditText, sysAuditText;
        Button gameModeBtn;
        CheckBox cbIsolateUi, cbIsolateVts, cbCapElectron, cbLowerPrio, cbAlways, cbAdmin;
        CheckBox cbPreset, cbEffect, cbAiGift, cbCap60;
        CheckBox cbVtsGpu, cbVtsCam, cbVtsWin, cbVtsMask, cbVtsSpout;
        ComboBox camResBox;
        bool loading;

        public TunePage(MainWindow owner) {
            host = owner;
            Build();
            RefreshAudits();
        }

        void Build() {
            var page = new StackPanel { Margin = new Thickness(28, 12, 28, 24) };

            // Header
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
            var btns = new StackPanel { Orientation = Orientation.Horizontal };
            var refreshBtn = Theme.ActionButton("刷新体检", Theme.CardAltBg, Theme.Ink, RefreshAudits, 13, 7);
            refreshBtn.Margin = new Thickness(0, 0, 8, 0);
            var restoreAll = Theme.ActionButton("一键还原全部", Theme.CardAltBg, Theme.Amber, RestoreEverything, 13, 7);
            restoreAll.Margin = new Thickness(0, 0, 8, 0);
            var applyAll = Theme.ActionButton("应用全部推荐优化", Theme.Accent, Theme.AccentDark, ApplyEverything, 15, 7);
            btns.Children.Add(refreshBtn);
            btns.Children.Add(restoreAll);
            btns.Children.Add(applyAll);
            DockPanel.SetDock(btns, Dock.Right);
            top.Children.Add(btns);

            var titleBox = new StackPanel();
            titleBox.Children.Add(Theme.Text("核心优化", 24, Theme.Ink, true));
            titleBox.Children.Add(Theme.Text("只保留实测高收益项 · 所有文件修改均自动保留字节级原备份，随时一键还原", 12.5, Theme.Muted));
            top.Children.Add(titleBox);
            page.Children.Add(top);

            // Card 1: CPU Core Isolation
            var c1 = new StackPanel();
            c1.Children.Add(SectionHeader("01  多核 CPU 隔离与 Electron 网页限速", "实时生效 · 无需重启", Theme.GreenSoft, Theme.Green));
            c1.Children.Add(Theme.Text(host.Topology.BrandName + "  ·  " + host.Topology.StrategySummary + "（隔离区：" + host.Topology.IsolatedRangeLabel + "）", 12.5, Theme.Accent, true));
            var g1 = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            cbIsolateUi = Theme.Toggle("隔离伴侣 Electron 渲染与辅助进程", host.Config.IsolateMateUi, v => SavePolicy(c => c.IsolateMateUi = v));
            cbIsolateVts = Theme.Toggle("隔离 VTS 与 NVIDIA 面捕至隔离核", host.Config.IsolateLive2D, v => SavePolicy(c => c.IsolateLive2D = v));
            cbCapElectron = Theme.Toggle("Electron 网页渲染进程 CPU 硬上限 15%", host.Config.CapElectronCpu, v => SavePolicy(c => c.CapElectronCpu = v));
            cbLowerPrio = Theme.Toggle("降低后台界面优先级 + EcoQoS", host.Config.LowerBackgroundPriority, v => SavePolicy(c => c.LowerBackgroundPriority = v));
            cbAlways = Theme.Toggle("持续隔离（伴侣退到后台即生效，不限游戏）", host.Config.IsolateAlways, v => SavePolicy(c => c.IsolateAlways = v));
            cbAdmin = Theme.Toggle("隔离进程请求管理员权限", host.Config.WorkerAsAdmin, v => SavePolicy(c => c.WorkerAsAdmin = v));
            foreach (var cb in new[] { cbIsolateUi, cbIsolateVts, cbCapElectron, cbLowerPrio, cbAlways, cbAdmin }) g1.Children.Add(cb);
            c1.Children.Add(g1);
            c1.Children.Add(Theme.Text("严密保护 MediaSDK_Server（视频编码合成）、RemoteAudioHost（音频）与目标游戏进程，不降速、不限核。", 12, Theme.Muted));
            page.Children.Add(Theme.Card(c1));

            // Card 2: Douyin Live Companion
            var c2 = new StackPanel();
            c2.Children.Add(SectionHeader("02  抖音直播伴侣 · 编码与合成瘦身", "动态适配版本 · 退出伴侣后应用", Theme.AccentSoft, Theme.Accent));
            mateAuditText = Theme.Text("正在读取直播伴侣配置…", 12.5, Theme.Ink);
            mateAuditText.Margin = new Thickness(0, 6, 0, 8);
            c2.Children.Add(mateAuditText);
            var g2 = new WrapPanel();
            cbPreset = Theme.Toggle("NVENC 预设 p6 → p4（减少 CUDA/3D 抢占）", host.Config.OptimizeNvencPreset, v => SavePolicy(c => c.OptimizeNvencPreset = v));
            cbEffect = Theme.Toggle("停用常驻特效合成器（useEffectComposer）与飞行礼物", host.Config.DisableEffectComposer, v => SavePolicy(c => c.DisableEffectComposer = v));
            cbAiGift = Theme.Toggle("关闭 5 项后台 AI 流与花哨礼物/活动动效", host.Config.DisableAiAndGifts, v => SavePolicy(c => c.DisableAiAndGifts = v));
            cbCap60 = Theme.Toggle("游戏与 VTS 捕获源对齐 60 FPS", host.Config.AlignCapture60, v => SavePolicy(c => c.AlignCapture60 = v));
            foreach (var cb in new[] { cbPreset, cbEffect, cbAiGift, cbCap60 }) g2.Children.Add(cb);
            c2.Children.Add(g2);
            var b2 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            var applyMate = Theme.ActionButton("应用伴侣优化", Theme.AccentSoft, Theme.Accent, ApplyMateOnly, 14, 6);
            applyMate.Margin = new Thickness(0, 0, 10, 0);
            b2.Children.Add(applyMate);
            b2.Children.Add(Theme.ActionButton("还原伴侣原配置", Theme.CardAltBg, Theme.Muted, RestoreMateOnly, 14, 6));
            c2.Children.Add(b2);
            page.Children.Add(Theme.Card(c2));

            // Card 3: VTS & NVIDIA Face Tracking
            var c3 = new StackPanel();
            c3.Children.Add(SectionHeader("03  VTube Studio & NVIDIA 面捕减负", "头号 CPU/3D 耗电大户 · 退出 VTS 后应用", Theme.AmberSoft, Theme.Amber));
            vtsAuditText = Theme.Text("正在读取 VTube Studio 配置…", 12.5, Theme.Ink);
            vtsAuditText.Margin = new Thickness(0, 6, 0, 8);
            c3.Children.Add(vtsAuditText);
            var g3 = new WrapPanel();
            cbVtsGpu = Theme.Toggle("关闭 VTS 抢占高 GPU 优先级（SetGPUPriority）", host.Config.DisableVtsGpuPriority, v => SavePolicy(c => c.DisableVtsGpuPriority = v));
            cbVtsCam = Theme.Toggle("降低面捕输入分辨率与追踪档位（大幅降 3D/CPU）", host.Config.DownscaleVtsWebcam, v => SavePolicy(c => c.DownscaleVtsWebcam = v));
            cbVtsWin = Theme.Toggle("窗口分辨率上限 1280×720（避免 2K 缩放开销）", host.Config.LimitVtsWindow720p, v => SavePolicy(c => c.LimitVtsWindow720p = v));
            cbVtsMask = Theme.Toggle("单模型遮罩显存 8K/256 → 4K/64", host.Config.CompressVtsMask64, v => SavePolicy(c => c.CompressVtsMask64 = v));
            cbVtsSpout = Theme.Toggle("开启 Spout2 透明直通（伴侣已内置 SpoutPlugin）", host.Config.EnableVtsSpout, v => SavePolicy(c => c.EnableVtsSpout = v));
            foreach (var cb in new[] { cbVtsGpu, cbVtsCam, cbVtsWin, cbVtsMask, cbVtsSpout }) g3.Children.Add(cb);
            c3.Children.Add(g3);

            var resRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var rl = Theme.Text("目标面捕分辨率：", 12.5, Theme.Muted);
            rl.Margin = new Thickness(0, 0, 8, 0);
            resRow.Children.Add(rl);
            camResBox = Theme.DarkComboBox(150, false);
            camResBox.Items.Add("1280 x 720");
            camResBox.Items.Add("640 x 480");
            camResBox.SelectedItem = host.Config.TargetWebcamRes == "640 x 480" ? "640 x 480" : "1280 x 720";
            camResBox.SelectionChanged += delegate {
                if (!loading && camResBox.SelectedItem != null) {
                    host.Config.TargetWebcamRes = camResBox.SelectedItem.ToString();
                    host.SaveConfig();
                }
            };
            resRow.Children.Add(camResBox);
            c3.Children.Add(resRow);

            var b3 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            var applyVts = Theme.ActionButton("应用 VTS 降载", Theme.AmberSoft, Theme.Amber, ApplyVtsOnly, 14, 6);
            applyVts.Margin = new Thickness(0, 0, 10, 0);
            b3.Children.Add(applyVts);
            b3.Children.Add(Theme.ActionButton("还原 VTS 原配置", Theme.CardAltBg, Theme.Muted, RestoreVtsOnly, 14, 6));
            c3.Children.Add(b3);
            page.Children.Add(Theme.Card(c3));

            // Card 4: Windows System Health & OBS Parity
            var c4 = new StackPanel();
            c4.Children.Add(SectionHeader("04  Windows 直播环境与 OBS 参数对照", "系统级体检", Theme.CardAltBg, Theme.Blue));
            sysAuditText = Theme.Text("正在检测系统环境…", 12.5, Theme.Ink);
            sysAuditText.Margin = new Thickness(0, 6, 0, 10);
            c4.Children.Add(sysAuditText);
            var b4 = new StackPanel { Orientation = Orientation.Horizontal };
            gameModeBtn = Theme.ActionButton("一键开启 Windows 游戏模式", Theme.GreenSoft, Theme.Green, ToggleGameMode, 14, 6);
            b4.Children.Add(gameModeBtn);
            c4.Children.Add(b4);
            page.Children.Add(Theme.Card(c4));

            Root = new ScrollViewer {
                Content = page,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
        }

        static DockPanel SectionHeader(string title, string badgeText, string badgeBg, string badgeFg) {
            var d = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var b = Theme.Badge(badgeText, badgeBg, badgeFg);
            DockPanel.SetDock(b, Dock.Right);
            d.Children.Add(b);
            d.Children.Add(Theme.Text(title, 16, Theme.Ink, true));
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
                mateAuditText.Text = m.Installed
                    ? string.Format("检测到版本 {0} · 输出 {1} @ {2} FPS · {3} ({4} kbps) · 预设 {5}\n特效合成器：{6} · AI 流开启：{7}/5 · 礼物动效：{8}/8 · 捕获：{9}{10}",
                        string.IsNullOrEmpty(m.Version) ? "未知" : m.Version,
                        m.Resolution, m.Fps, m.Encoder, m.Bitrate, m.Preset,
                        m.UseEffectComposer ? "开（建议关闭）" : "关",
                        m.EnabledAiCount, m.EnabledGiftAnimCount, m.CaptureSummary,
                        m.DuplicateGameSources > 0 ? "  [警告：发现重复游戏源]" : "")
                    : "未检测到抖音直播伴侣配置目录（%APPDATA%\\webcast_mate）。";

                var v = VtsOptimizer.Inspect();
                vtsAuditText.Text = v.Installed
                    ? string.Format("GPU 优先权：{0} · 面捕输入：{1} @ {2} FPS（{3}）\n渲染窗口：{4}×{5} · 遮罩：{6}/{7}（日志峰值 {8}）· Spout2：{9}",
                        v.SetGpuPriority ? "开（正与游戏抢卡，强烈建议关闭）" : "关",
                        v.WebcamRes, v.WebcamFps, v.TrackingQuality,
                        v.WindowResX, v.WindowResY, v.MaskRes, v.MaskCount, v.ObservedMaxMasks,
                        v.SpoutOn ? "开" : "关")
                    : "未检测到 VTube Studio（普通游戏直播无需关注此项）。";

                var s = SystemTuner.Inspect();
                sysAuditText.Text = string.Format("Windows 游戏模式：{0} · HAGS：{1} · GameDVR：{2}\n电源计划：{3} · 伴侣内置 SpoutPlugin：{4}\n{5}",
                    s.GameModeOn ? "已开启" : "已关闭（建议开启）",
                    s.HagsState,
                    s.GameDvrOff ? "已关闭" : "已开启",
                    s.PowerPlan,
                    s.MateSpoutAvailable ? "支持" : "未检测到",
                    s.ObsBaseline);
                gameModeBtn.Content = s.GameModeOn ? "Windows 游戏模式已开启（点击关闭）" : "一键开启 Windows 游戏模式";
                gameModeBtn.Background = Theme.Brush(s.GameModeOn ? Theme.CardAltBg : Theme.GreenSoft);
                gameModeBtn.Foreground = Theme.Brush(s.GameModeOn ? Theme.Muted : Theme.Green);
            } finally {
                loading = false;
            }
        }

        void ApplyMateOnly() {
            string msg = MateOptimizer.Apply(host.Config);
            RefreshAudits();
            host.ShowToast("伴侣配置已更新", msg, false);
        }

        void RestoreMateOnly() {
            string msg = MateOptimizer.RestoreAll();
            RefreshAudits();
            host.ShowToast("伴侣配置已还原", msg, false);
        }

        void ApplyVtsOnly() {
            string msg = VtsOptimizer.Apply(host.Config);
            RefreshAudits();
            host.ShowToast("VTS 配置已更新", msg, false);
        }

        void RestoreVtsOnly() {
            string msg = VtsOptimizer.RestoreAll();
            RefreshAudits();
            host.ShowToast("VTS 配置已还原", msg, false);
        }

        void ToggleGameMode() {
            bool cur = SystemTuner.ReadGameMode();
            SystemTuner.SetGameMode(!cur);
            RefreshAudits();
            host.ShowToast("系统设置已更新", !cur ? "已开启 Windows 游戏模式。" : "已关闭 Windows 游戏模式。", false);
        }

        void ApplyEverything() {
            if (!SystemTuner.ReadGameMode()) SystemTuner.SetGameMode(true);
            string mMsg = MateOptimizer.Apply(host.Config);
            string vMsg = host.Config.UseLive2D && VtsOptimizer.Inspect().Installed
                ? " | " + VtsOptimizer.Apply(host.Config)
                : "";
            RefreshAudits();
            host.ShowToast("全部推荐优化已应用", mMsg + vMsg, false);
        }

        void RestoreEverything() {
            string mMsg = MateOptimizer.RestoreAll();
            string vMsg = VtsOptimizer.Inspect().Installed ? " | " + VtsOptimizer.RestoreAll() : "";
            RefreshAudits();
            host.ShowToast("已执行全部还原", mMsg + vMsg, false);
        }
    }
}
