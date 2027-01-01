using System;
using System.Windows;
using System.Windows.Controls;
using MateLite.Core;

namespace MateLite.UI {
    // Display only the parser's bounded, structured observations. Never show raw log lines.
    internal sealed class PipelinePage {
        public ScrollViewer Root { get; private set; }
        readonly TextBlock status, target;
        readonly Button preview;
        readonly TextBlock[] values = new TextBlock[6];
        readonly TextBlock[] hints = new TextBlock[6];

        public PipelinePage(MainWindow host) {
            var page = new StackPanel { Margin = new Thickness(32, 12, 32, 24) };
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            var refresh = Theme.ActionButton("刷新", Theme.CardAltBg, Theme.InkSoft, host.RefreshPipeline, 16, 9);
            refresh.Margin = new Thickness(0, 0, 10, 0);
            actions.Children.Add(refresh);
            preview = Theme.ActionButton("", Theme.CyanSoft, Theme.Cyan, () => host.Home.Capture.Run(true), 16, 9);
            preview.Margin = new Thickness(0, 0, 10, 0);
            UpdateAction(host.Home.Capture);
            actions.Children.Add(preview);
            actions.Children.Add(Theme.PrimaryButton("前往评测", () => host.Navigate(2), 18, 9));
            DockPanel.SetDock(actions, Dock.Right);
            top.Children.Add(actions);
            top.Children.Add(Theme.Text("捕获体检", 26, Theme.Ink, true));
            page.Children.Add(top);
            target = Theme.Text("", 13.5, Theme.Muted);
            target.Margin = new Thickness(0, 0, 0, 22);
            page.Children.Add(target);

            var list = new StackPanel();
            status = Theme.Text("", 14, Theme.Cyan, true);
            status.Margin = new Thickness(0, 0, 0, 8);
            list.Children.Add(status);
            string[] labels = { "游戏捕获", "VTS 画面", "实时预览", "画质增强", "音频采样", "面捕输入" };
            for (int i = 0; i < labels.Length; i++) {
                var row = new DockPanel();
                var title = Theme.Text(labels[i], 15, Theme.InkSoft, true);
                title.Width = 132;
                title.VerticalAlignment = VerticalAlignment.Top;
                DockPanel.SetDock(title, Dock.Left);
                row.Children.Add(title);
                var body = new StackPanel();
                values[i] = Theme.Text("", 15, Theme.Ink, true);
                hints[i] = Theme.Text("", 13.5, Theme.Muted);
                hints[i].Margin = new Thickness(0, 5, 0, 0);
                body.Children.Add(values[i]);
                body.Children.Add(hints[i]);
                row.Children.Add(body);
                list.Children.Add(new Border {
                    Child = row, Padding = new Thickness(0, 14, 0, 14),
                    BorderBrush = Theme.Brush(Theme.BorderHex), BorderThickness = new Thickness(0, 1, 0, 0)
                });
            }
            page.Children.Add(Theme.Card(list, 24, 18));
            page.Children.Add(Theme.Text("一键轻跑只最小化伴侣并核对清屏结果，不改写画布。帧率变化请用多轮满载游戏评测判断。", 13, Theme.Muted));
            Root = Theme.DarkScroll(page);
            Display(null, host.Config.GameProcess);
            status.Text = "等待读取伴侣日志…";
        }

        internal void UpdateAction(CapturePanel panel) {
            preview.Content = panel.ActionLabel;
            preview.IsEnabled = !panel.Busy;
            preview.ToolTip = "最小化或还原伴侣主窗口，不影响画布配置";
        }

        void SetRow(int i, string text, string hint, string color) {
            values[i].Text = string.IsNullOrWhiteSpace(text) ? "暂无证据" : text;
            values[i].Foreground = Theme.Brush(color);
            hints[i].Text = hint;
        }

        internal void Display(PipelineSnapshot s, string game) {
            target.Text = "目标游戏  " + (string.IsNullOrWhiteSpace(game) ? "未选择" : game) + "    ·    此页打开时每 2 秒更新";
            bool logged = s != null && s.HasLog;
            bool history = logged && s.IsHistorical;
            string color = logged && !history ? Theme.Ink : Theme.Muted;
            status.Text = s == null ? "未能读取日志，稍后自动重试" : s.StatusText;
            if (logged && !history && !s.IsCatchingUp) status.Text += "    ·    " + BenchmarkCheck.Output(s);
            status.Foreground = Theme.Brush(!logged || history ? Theme.Amber : Theme.Cyan);
            SetRow(0, logged ? s.GameText + TargetFps(s.Game) : null,
                logged && s.Game.TimeoutSeconds > 0 && !s.Game.FirstFrameSeen
                    ? "保留反作弊兼容，在测试场景通过「添加素材 → 窗口」选择游戏，核对旧源是否已停止。"
                    : logged && !history && s.Game.Mode == "WGC" && s.Game.SourceKind == "window" && !s.Game.Closed
                        ? "独立窗口素材。请核对画面和声音，避免同时采集旧的游戏进程素材。"
                        : "按目标游戏单独匹配。仅出现窗口捕获启动记录，无法判定最终模式。",
                logged && s.GameWarning ? Theme.Rose : color);
            SetRow(1, logged ? s.VtsText + TargetFps(s.Vts) : null,
                logged && s.SpoutInputRequested ? "会话有 Spout 接收请求，尚需核对发送端和画面。"
                    : "游戏捕获的共享纹理与 Spout 接收是两条路径。未见 Spout 接收请求。", color);
            SetRow(2, logged ? s.PreviewText : null,
                logged && s.DisplayAverage.HasValue && s.OutputAverage.HasValue
                    ? string.Format("{0}  SDK 显示 / 输出均值 {1} / {2}（原始值）。清屏无法证明 GPU 停绘。", s.ProfileTime, s.DisplayAverage, s.OutputAverage)
                    : "最小化伴侣主窗口可请求隐藏预览。目标尺寸和清屏记录无法证明 GPU 停绘。", color);
            SetRow(3, logged ? s.StreamText : null,
                "按素材分别列出曾创建的滤镜。游戏进程转为 WGC 后仍可能保留增强，逐帧处理未知。", color);
            SetRow(4, logged ? s.AudioText : null,
                logged && s.Audio192To48 ? "可单独测试播放设备共享模式 48 kHz，并检查监听和录音。本工具不修改声卡。"
                : "按同一音频通道核对输入与输出采样率。", logged && s.AudioWarning ? Theme.Amber : color);
            var camera = s == null ? null : s.Camera;
            SetRow(5, camera == null ? null : camera.Describe(),
                camera != null && camera.Unmatched != "" ? "曾找不到对应摄像头模式。请在 VTS 中选用设备列出的分辨率、帧率和格式组合。"
                    : "以 NVIDIA Broadcast 的最终相机配置为准。调整 VTS 窗口不会同步改变摄像头输入。",
                camera != null && camera.IsCurrentSession && !camera.Stopped ? Theme.Ink : Theme.Muted);
        }

        static string TargetFps(PipelineCapture source) {
            return source != null && source.CaptureFpsTarget.HasValue
                ? " · 目标 " + source.CaptureFpsTarget.Value + " FPS" : "";
        }
    }
}
