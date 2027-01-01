using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using MateLite.Core;

namespace MateLite.UI {
    // Ordinary mode reads only the saved canvas until a button is pressed.
    // No timers, telemetry objects or parsing sessions survive a check.
    internal sealed class CapturePanel {
        readonly MainWindow host;
        readonly PreviewWindow window = new PreviewWindow();
        readonly TextBlock heading, summary, evidence;
        readonly StackPanel rows = new StackPanel();
        readonly Button inspect, apply;
        internal readonly StackPanel Root = new StackPanel();
        internal bool Busy { get; private set; }
        internal string ActionLabel { get { return window.CanRestore ? "还原伴侣窗口" : "一键轻跑"; } }

        internal CapturePanel(MainWindow owner) {
            host = owner;
            var header = new DockPanel();
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            inspect = Theme.ActionButton("仅检查", Theme.WellBg, Theme.InkSoft, () => Run(false), 16, 11);
            inspect.Margin = new Thickness(0, 0, 10, 0);
            inspect.ToolTip = "读取一次当前捕获记录，不操作窗口";
            apply = Theme.PrimaryButton(ActionLabel, () => Run(true), 22, 11);
            apply.FontSize = 15;
            actions.Children.Add(inspect);
            actions.Children.Add(apply);
            DockPanel.SetDock(actions, Dock.Right);
            header.Children.Add(actions);
            var icon = new Border {
                Width = 50, Height = 50, Background = Theme.Brush(Theme.CyanSoft),
                CornerRadius = new CornerRadius(14), Child = Theme.Glyph(0xE945, Theme.Cyan, 23),
                Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(icon, Dock.Left);
            header.Children.Add(icon);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            heading = Theme.Text("", 19, Theme.Ink, true);
            summary = Theme.Text("", 13.5, Theme.Muted);
            summary.Margin = new Thickness(0, 5, 0, 0);
            text.Children.Add(heading);
            text.Children.Add(summary);
            header.Children.Add(text);
            var hero = Theme.Card(header, 24, 21, Theme.CardBg, "#27354D");
            hero.Background = Theme.Grad("#182131", "#141822", 15);
            Root.Children.Add(hero);

            var body = new StackPanel();
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            evidence = Theme.Text("", 13, Theme.Muted);
            DockPanel.SetDock(evidence, Dock.Right);
            top.Children.Add(evidence);
            top.Children.Add(Theme.Text("捕获清单", 16, Theme.Ink, true));
            body.Children.Add(top);
            body.Children.Add(rows);
            Root.Children.Add(Theme.Card(body, 24, 17));
        }

        internal void Overview() {
            if (Busy) return;
            MateAudit audit = null;
            try { audit = MateOptimizer.Inspect(); } catch { }
            Display(CapturePlan.Build(audit, null, host.Config.GameProcess, host.Config.UseLive2D), null, "");
        }

        internal void Display(CapturePlan plan, string checkedAt, string feedback, bool restoring = false) {
            bool checkedNow = checkedAt != null;
            heading.Text = !checkedNow ? "直播捕获与预览" : !plan.Current ? "未确认当前伴侣会话"
                : plan.Game.Warn || (plan.Vts != null && plan.Vts.Warn) ? "请核对捕获素材"
                : plan.Cleared ? "预览已清屏" : "捕获检查完成";
            summary.Text = restoring ? feedback : !checkedNow ? (window.CanRestore ? "只还原本次由轻跑最小化的伴侣窗口" : "检查捕获，最小化伴侣并核对清屏结果")
                : feedback + (!plan.Current ? "启动伴侣并确认画面后，再点「仅检查」。"
                : plan.Cleared ? "清屏已确认，画布和面捕设置保持不变。"
                : "尚未确认清屏，可稍后点「仅检查」。");
            evidence.Text = !checkedNow ? "已保存的画布  ·  未检查运行状态"
                : (plan.Current ? "本次会话" : "仅参考已保存配置") + "  ·  " + checkedAt;
            rows.Children.Clear();
            Row(0xE7FC, "游戏画面", plan.Game);
            if (plan.Vts != null) Row(0xE77B, "虚拟人", plan.Vts);
            Row(0xE790, "画质增强", plan.Filters);
            Row(0xE7F4, "伴侣预览", plan.Preview);
            Row(0xE714, "直播输出", plan.Output);
            UpdateButtons();
        }

        void Row(int glyph, string title, CaptureLine line) {
            var row = new DockPanel();
            var icon = Theme.Glyph(glyph, Theme.Muted, 16);
            icon.Margin = new Thickness(0, 0, 12, 0);
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            var name = Theme.Text(title, 15, Theme.InkSoft, true);
            name.Width = 96;
            DockPanel.SetDock(name, Dock.Left);
            row.Children.Add(name);
            var tag = Theme.Pill(line.Tag, line.Warn ? Theme.AmberSoft : line.Confirmed ? Theme.EmeraldSoft : Theme.CardAltBg,
                line.Warn ? Theme.Amber : line.Confirmed ? Theme.Emerald : Theme.InkSoft, 13);
            tag.Margin = new Thickness(14, 0, 0, 0);
            tag.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(tag, Dock.Right);
            row.Children.Add(tag);
            row.Children.Add(Theme.Text(line.Detail, 13.5, line.Warn ? Theme.Amber : Theme.Muted));
            rows.Children.Add(new Border {
                Child = row, BorderBrush = Theme.Brush(Theme.BorderHex), BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(0, 13, 0, 13)
            });
        }

        void UpdateButtons() {
            inspect.IsEnabled = apply.IsEnabled = !Busy;
            apply.Content = ActionLabel;
            apply.ToolTip = window.CanRestore ? "还原由轻跑最小化的同一主窗口" : "仅最小化伴侣主窗口并检查日志，不改写画布";
            if (host.Pipeline != null) host.Pipeline.UpdateAction(this);
        }

        internal async void Run(bool changeWindow) {
            if (Busy) return;
            if (host.Verify.IsRunning) {
                host.ShowToast("评测进行中", "请在本轮结束后再调整预览。", true);
                return;
            }
            string game = host.Config.GameProcess;
            bool vts = host.Config.UseLive2D;
            bool restore = changeWindow && window.CanRestore;
            Busy = true;
            UpdateButtons();
            heading.Text = restore ? "正在还原伴侣窗口…" : "正在检查捕获…";
            summary.Text = "本次检查完成后即停止读取";
            try {
                string result = "";
                var reader = new PipelineDiagnostics();
                // With limited process rights the SDK needs a new log event after the first
                // observation. Keep one reader for this click only, including the window change.
                var before = await Task.Run(() => reader.ReadWithCamera(game, false));
                if (host.Dispatcher.HasShutdownStarted || game != host.Config.GameProcess || vts != host.Config.UseLive2D) return;
                if (changeWindow) result = await (restore ? window.RestoreAsync() : window.MinimizeAsync());
                else if (before.IsHistorical && before.StatusText.Contains("进程查询受限")) await Task.Delay(500);
                var plan = await Task.Run(() => {
                    var log = changeWindow || before.IsHistorical ? reader.ReadWithCamera(game, false) : before;
                    var view = CapturePlan.Build(MateOptimizer.Inspect(), log, game, vts);
                    if (changeWindow) view.VerifyNewDisplay(before, log, restore, window.ChangeConfirmed);
                    return view;
                });
                if (game != host.Config.GameProcess || vts != host.Config.UseLive2D) {
                    host.ShowToast("目标已更改", result + "请重新检查当前目标。", true);
                    return;
                }
                Display(plan, DateTime.Now.ToString("HH:mm:ss"), result, restore);
                if (host.Config.DebugMode) {
                    host.ShowToast(heading.Text, summary.Text, !plan.Current || plan.Game.Warn || (!restore && !plan.Cleared));
                    host.RefreshPipeline();
                }
            } catch (Exception) {
                heading.Text = "未能完成捕获检查";
                summary.Text = "请核对伴侣窗口及画面，再点「仅检查」。";
                evidence.Text = "暂无本次结果";
                rows.Children.Clear();
                if (host.Config.DebugMode) host.ShowToast(heading.Text, summary.Text, true);
            } finally {
                Busy = false;
                UpdateButtons();
                if (game != host.Config.GameProcess || vts != host.Config.UseLive2D) Overview();
            }
        }
    }
}
