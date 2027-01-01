using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using MateLite.Core;

namespace MateLite.UI {
    public static class Charts {
        public sealed class LiveAreaChart : Border {
            struct TimedPoint { public DateTime Utc; public double? A; public double? B; }
            readonly Canvas canvas = new Canvas { ClipToBounds = true };
            readonly List<TimedPoint> points = new List<TimedPoint>();
            readonly string colorA, colorB;
            const double WindowSeconds = 60.0;
            const double GapThresholdSeconds = 5.5;

            public LiveAreaChart(string hexA, string hexB, double height = 148) {
                colorA = hexA; colorB = hexB; Height = height;
                Background = Theme.Brush(Theme.WellBg);
                BorderBrush = Theme.Brush(Theme.BorderSoft);
                BorderThickness = new Thickness(1);
                CornerRadius = new CornerRadius(10);
                Padding = new Thickness(10, 10, 10, 8);
                Child = canvas;
                SizeChanged += delegate { Render(); };
            }

            public void PushGap() {
                DateTime now = DateTime.UtcNow;
                if (points.Count == 0 || points[points.Count - 1].A.HasValue || points[points.Count - 1].B.HasValue) {
                    points.Add(new TimedPoint { Utc = now, A = null, B = null });
                }
                DateTime cutoff = now.AddSeconds(-WindowSeconds - 4);
                points.RemoveAll(p => p.Utc < cutoff);
            }

            public void Push(DateTime utc, double valA, double valB) {
                double? a = valA >= 0 && !double.IsNaN(valA) ? (double?)valA : null;
                double? b = valB >= 0 && !double.IsNaN(valB) ? (double?)valB : null;
                points.Add(new TimedPoint { Utc = utc, A = a, B = b });
                DateTime cutoff = utc.AddSeconds(-WindowSeconds - 4);
                points.RemoveAll(p => p.Utc < cutoff);
                Render();
            }

            void Render() {
                canvas.Children.Clear();
                double w = canvas.ActualWidth, h = canvas.ActualHeight;
                if (w < 40 || h < 30) return;

                double padL = 34, padR = 8, padT = 8, padB = 18;
                double plotW = w - padL - padR, plotH = h - padT - padB;
                if (plotW <= 10 || plotH <= 10) return;

                double peak = 20.0;
                foreach (var p in points) {
                    if (p.A.HasValue && p.A.Value > peak) peak = p.A.Value;
                    if (p.B.HasValue && p.B.Value > peak) peak = p.B.Value;
                }
                double maxY = Math.Ceiling(peak / 10.0) * 10.0;
                if (maxY < 20) maxY = 20;

                for (int i = 0; i <= 3; i++) {
                    double frac = i / 3.0;
                    double y = padT + plotH * (1.0 - frac);
                    canvas.Children.Add(new Line {
                        X1 = padL, X2 = padL + plotW, Y1 = y, Y2 = y,
                        Stroke = Theme.Brush("#1E283B"), StrokeThickness = 1,
                        StrokeDashArray = i == 0 ? null : new DoubleCollection { 3, 4 }
                    });
                    var lbl = Theme.Mono(((int)Math.Round(maxY * frac)) + "%", 10, Theme.Subtle);
                    Canvas.SetLeft(lbl, 0); Canvas.SetTop(lbl, y - 7);
                    canvas.Children.Add(lbl);
                }

                var tLeft = Theme.Mono("-60s", 10, Theme.Subtle);
                Canvas.SetLeft(tLeft, padL); Canvas.SetTop(tLeft, padT + plotH + 3);
                canvas.Children.Add(tLeft);
                var tRight = Theme.Mono("实时", 10, Theme.Subtle);
                Canvas.SetLeft(tRight, padL + plotW - 24); Canvas.SetTop(tRight, padT + plotH + 3);
                canvas.Children.Add(tRight);

                if (points.Count == 0) return;
                DateTime latest = points[points.Count - 1].Utc;
                DrawSeries(latest, false, colorB, padL, padT, plotW, plotH, maxY);
                DrawSeries(latest, true, colorA, padL, padT, plotW, plotH, maxY);
            }

            void DrawSeries(DateTime latest, bool useA, string hex, double padL, double padT, double plotW, double plotH, double maxY) {
                var segments = new List<PointCollection>();
                PointCollection cur = null;
                DateTime? prevUtc = null;

                foreach (var p in points) {
                    double age = (latest - p.Utc).TotalSeconds;
                    if (age > WindowSeconds || age < 0) continue;
                    double? v = useA ? p.A : p.B;
                    if (!v.HasValue) { cur = null; prevUtc = null; continue; }
                    if (prevUtc.HasValue && (p.Utc - prevUtc.Value).TotalSeconds > GapThresholdSeconds) cur = null;
                    if (cur == null) { cur = new PointCollection(); segments.Add(cur); }
                    double x = padL + plotW * (1.0 - age / WindowSeconds);
                    double y = padT + plotH * (1.0 - Math.Min(1.0, Math.Max(0.0, v.Value / maxY)));
                    cur.Add(new Point(x, y));
                    prevUtc = p.Utc;
                }

                var baseCol = (Color)ColorConverter.ConvertFromString(hex);
                var fill = new LinearGradientBrush(Color.FromArgb(58, baseCol.R, baseCol.G, baseCol.B), Color.FromArgb(0, baseCol.R, baseCol.G, baseCol.B), 90);
                fill.Freeze();

                foreach (var seg in segments) {
                    if (seg.Count == 0) continue;
                    if (seg.Count >= 2) {
                        var areaPts = new PointCollection(seg);
                        areaPts.Add(new Point(seg[seg.Count - 1].X, padT + plotH));
                        areaPts.Add(new Point(seg[0].X, padT + plotH));
                        canvas.Children.Add(new Polygon { Points = areaPts, Fill = fill });
                        canvas.Children.Add(new Polyline { Points = seg, Stroke = Theme.Brush(hex), StrokeThickness = 2.0, StrokeLineJoin = PenLineJoin.Round });
                    }
                    var last = seg[seg.Count - 1];
                    var dot = new Ellipse { Width = 6, Height = 6, Fill = Theme.Brush(hex), Stroke = Theme.Brush(Theme.WellBg), StrokeThickness = 1.5 };
                    Canvas.SetLeft(dot, last.X - 3); Canvas.SetTop(dot, last.Y - 3);
                    canvas.Children.Add(dot);
                }
            }
        }

        /// <summary>
        /// Gap-aware mini sparkline (breaks across pause boundaries, fixes 低-02).
        /// </summary>
        public sealed class Sparkline : Canvas {
            readonly List<double?> values = new List<double?>();
            readonly string hex;
            const int Max = 20;

            public Sparkline(string colorHex, double width = 68, double height = 26) {
                hex = colorHex; Width = width; Height = height;
                VerticalAlignment = VerticalAlignment.Bottom;
            }

            public void PushGap() {
                if (values.Count > 0 && values[values.Count - 1].HasValue) {
                    values.Add(null);
                    while (values.Count > Max) values.RemoveAt(0);
                }
            }

            public void Push(double v) {
                if (v < 0 || double.IsNaN(v)) { PushGap(); return; }
                values.Add(v);
                while (values.Count > Max) values.RemoveAt(0);
                Redraw();
            }

            void Redraw() {
                Children.Clear();
                if (values.Count < 2) return;
                double max = 10.0;
                foreach (var v in values) if (v.HasValue && v.Value > max) max = v.Value;

                var c = (Color)ColorConverter.ConvertFromString(hex);
                var fill = new LinearGradientBrush(Color.FromArgb(50, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B), 90);
                fill.Freeze();

                PointCollection cur = null;
                var segs = new List<PointCollection>();
                for (int i = 0; i < values.Count; i++) {
                    if (!values[i].HasValue) { cur = null; continue; }
                    if (cur == null) { cur = new PointCollection(); segs.Add(cur); }
                    double x = Width * i / (double)(values.Count - 1);
                    double y = Height - 2 - (Height - 4) * Math.Min(1.0, values[i].Value / max);
                    cur.Add(new Point(x, y));
                }
                foreach (var seg in segs) {
                    if (seg.Count < 2) continue;
                    var area = new PointCollection(seg);
                    area.Add(new Point(seg[seg.Count - 1].X, Height));
                    area.Add(new Point(seg[0].X, Height));
                    Children.Add(new Polygon { Points = area, Fill = fill });
                    Children.Add(new Polyline { Points = seg, Stroke = Theme.Brush(hex), StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round });
                }
            }
        }

        /// <summary>
        /// Renders real physical core groups with explicit overflow badge if >32 cores (fixes 低-04).
        /// </summary>
        public static WrapPanel CoreTopologyGrid(CpuTopologyInfo topo, bool effectivelyActive) {
            var wrap = new WrapPanel { Margin = new Thickness(0, 8, 0, 2) };
            const int MaxTiles = 32;
            var groups = topo.CoreGroups.Take(MaxTiles).ToList();
            foreach (var g in groups) {
                bool isIso = effectivelyActive && g.IsIsolated;
                string bg = isIso ? (effectivelyActive ? Theme.IndigoSoft : "#181B30") : (effectivelyActive ? Theme.EmeraldSoft : "#111C24");
                string bd = isIso ? (effectivelyActive ? Theme.Indigo : "#333A63") : (effectivelyActive ? Theme.Emerald : "#1F3642");
                string fg = isIso ? (effectivelyActive ? Theme.Indigo : "#A5B4FC") : (effectivelyActive ? Theme.Emerald : Theme.InkSoft);
                string role = isIso ? (topo.IsHybrid ? "E-隔离" : "隔离区") : "系统";

                var st = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                st.Children.Add(Theme.Mono("C" + g.CoreIndex, 11.5, fg, true));
                var rt = Theme.Text(role, 9.5, isIso ? Theme.Muted : Theme.Subtle);
                rt.HorizontalAlignment = HorizontalAlignment.Center;
                st.Children.Add(rt);

                string lidList = string.Join(",", g.LogicalIds);
                wrap.Children.Add(new Border {
                    Width = 52, Height = 38, Margin = new Thickness(0, 0, 6, 6), CornerRadius = new CornerRadius(7),
                    Background = Theme.Brush(bg), BorderBrush = Theme.Brush(bd), BorderThickness = new Thickness(1),
                    Child = st,
                    ToolTip = isIso
                        ? string.Format("物理核 C{0}（组 {1} · 逻辑核 {2}）：后台软隔离区", g.CoreIndex, g.ProcessorGroup, lidList)
                        : string.Format("物理核 C{0}（组 {1} · 逻辑核 {2}）：系统调度", g.CoreIndex, g.ProcessorGroup, lidList)
                });
            }
            if (topo.CoreGroups.Count > MaxTiles) {
                int extra = topo.CoreGroups.Count - MaxTiles;
                var pill = Theme.Pill("+" + extra + " 核", Theme.WellBg, Theme.Muted, 11);
                pill.Margin = new Thickness(2, 0, 0, 6);
                wrap.Children.Add(pill);
            }
            return wrap;
        }

        public static Grid InlineMeter(double value, double maxScale, string unit, string barHex, bool failed = false) {
            var g = new Grid { VerticalAlignment = VerticalAlignment.Center };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });

            var track = new Border {
                Height = 6, CornerRadius = new CornerRadius(3), Background = Theme.Brush("#1A2233"),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0)
            };
            if (!failed && value > 0) {
                double frac = Math.Min(1.0, value / maxScale);
                var innerGrid = new Grid();
                innerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(frac, GridUnitType.Star) });
                innerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0 - frac, GridUnitType.Star) });
                var fill = new Border { CornerRadius = new CornerRadius(3), Background = Theme.Brush(barHex) };
                Grid.SetColumn(fill, 0);
                innerGrid.Children.Add(fill);
                track.Child = innerGrid;
            }
            Grid.SetColumn(track, 0);
            g.Children.Add(track);

            string text = failed ? "缺测" : BenchStorage.Fmt(value, unit);
            var lbl = Theme.Mono(text, 11.5, failed ? Theme.Amber : (value >= 0 ? Theme.InkSoft : Theme.Subtle), !failed && value >= 4.0);
            lbl.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(lbl, 1);
            g.Children.Add(lbl);
            return g;
        }

        /// <summary>
        /// Honest grouped comparison chart (fixes 中-13 & 低-04):
        /// - One pair is observational, even when the recorded conditions match.
        /// - Displays VTS & Face separately (never summing a missing partner as 0).
        /// - Renders 0% and missing values cleanly without fake 2% bars.
        /// </summary>
        public static StackPanel ComparisonChart(BenchSummary a, BenchSummary b) {
            var root = new StackPanel();
            if (a == null || b == null) {
                root.Children.Add(Theme.Text("完成两次 60 秒验证后，这里将自动渲染可视化柱状对比图。", 13, Theme.Muted));
                return root;
            }

            var warnings = BenchStorage.CheckParityWarnings(a, b);
            root.Children.Add(Theme.Text("单对记录仅供观测，请结合多轮满载 A/B 复测判断。", 13, Theme.Muted));
            if (warnings.Count > 0) {
                var warnBox = new Border {
                    Background = Theme.Brush(Theme.AmberSoft), BorderBrush = Theme.Brush(Theme.Amber),
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 0, 12),
                    Child = Theme.Text("测试条件提示  " + string.Join(" · ", warnings), 13, Theme.Amber, true)
                };
                root.Children.Add(warnBox);
            }

            var leg = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            leg.Children.Add(LegendDot("#475569", string.Format("基线 A：{0} [{1}] ({2:F1}s)", a.Id, a.StreamApp, a.DurationSeconds)));
            var lb = LegendDot(Theme.Cyan, string.Format("对比 B：{0} [{1}] ({2:F1}s)", b.Id, b.StreamApp, b.DurationSeconds));
            lb.Margin = new Thickness(18, 0, 0, 0);
            leg.Children.Add(lb);
            root.Children.Add(leg);

            var rows = new List<Tuple<string, double, double, string>> {
                Tuple.Create("直播链路合计 CPU", a.StreamCpuTotal, b.StreamCpuTotal, "%"),
                Tuple.Create("直播链路合计 3D", a.Stream3DTotal, b.Stream3DTotal, "%"),
                Tuple.Create("采集合成 3D", a.MediaSdk3D, b.MediaSdk3D, "%"),
                Tuple.Create("伴侣界面 CPU", a.MateUiCpu, b.MateUiCpu, "%"),
                Tuple.Create("OBS CPU", a.ObsCpu, b.ObsCpu, "%"),
                Tuple.Create("OBS 3D", a.Obs3D, b.Obs3D, "%"),
                Tuple.Create("VTS CPU", a.VtsCpu, b.VtsCpu, "%"),
                Tuple.Create("面捕 CPU", a.FaceCpu, b.FaceCpu, "%"),
                Tuple.Create("VTS 3D", a.Vts3D, b.Vts3D, "%"),
                Tuple.Create("面捕 3D", a.Face3D, b.Face3D, "%"),
                Tuple.Create("系统总 CPU", a.SystemCpu, b.SystemCpu, "%"),
                Tuple.Create("游戏 CPU", a.GameCpu, b.GameCpu, "%"),
                Tuple.Create("游戏每帧累计 CPU", a.GameCpuMsPerFrame, b.GameCpuMsPerFrame, " ms"),
                Tuple.Create("游戏 3D", a.Game3D, b.Game3D, "%"),
                Tuple.Create("DWM CPU", a.DwmCpu, b.DwmCpu, "%"),
                Tuple.Create("DWM 3D", a.Dwm3D, b.Dwm3D, "%"),
                Tuple.Create("系统音频 CPU", a.AudioDgCpu, b.AudioDgCpu, "%"),
                Tuple.Create("System 进程 CPU", a.SystemProcessCpu, b.SystemProcessCpu, "%"),
                Tuple.Create("RTSS CPU", a.RtssCpu, b.RtssCpu, "%"),
                Tuple.Create("轻跑 CPU", a.ToolCpu, b.ToolCpu, "%"),
                Tuple.Create("其余 CPU", a.OtherCpu, b.OtherCpu, "%"),
                Tuple.Create("整卡 GPU 活跃率", a.NvmlGpuActive, b.NvmlGpuActive, "%")
            };
            if (a.AvgFps > 0 && b.AvgFps > 0) {
                rows.Add(Tuple.Create("游戏平均帧率", a.AvgFps, b.AvgFps, " FPS"));
                rows.Add(Tuple.Create("游戏 1% Low", a.Low1Fps, b.Low1Fps, " FPS"));
                rows.Add(Tuple.Create("P99 帧时间", a.P99FrameMs, b.P99FrameMs, " ms"));
            }

            foreach (var r in rows) {
                if (r.Item2 < 0 && r.Item3 < 0) continue;
                double max = Math.Max(1.0, Math.Max(Math.Max(0, r.Item2), Math.Max(0, r.Item3)) * 1.15);
                bool hasDiff = r.Item2 >= 0 && r.Item3 >= 0;
                double diff = hasDiff ? (r.Item3 - r.Item2) : 0;

                var rowGrid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });

                var lbl = Theme.Text(r.Item1, 12.5, Theme.InkSoft, true);
                Grid.SetColumn(lbl, 0);
                rowGrid.Children.Add(lbl);

                var bars = new StackPanel { Margin = new Thickness(8, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
                bars.Children.Add(SingleBar(r.Item2, max, "#475569", BenchStorage.Fmt(r.Item2, r.Item4)));
                var barB = SingleBar(r.Item3, max, Theme.Cyan, BenchStorage.Fmt(r.Item3, r.Item4));
                barB.Margin = new Thickness(0, 4, 0, 0);
                bars.Children.Add(barB);
                Grid.SetColumn(bars, 1);
                rowGrid.Children.Add(bars);

                string deltaStr = hasDiff ? diff.ToString("+0.00;-0.00;0.00") + (r.Item4 == "%" ? " pp" : r.Item4) : "缺测";
                var badge = Theme.Pill(deltaStr, Theme.WellBg, Theme.InkSoft, 12);
                badge.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(badge, 2);
                rowGrid.Children.Add(badge);

                root.Children.Add(rowGrid);
            }
            return root;
        }

        static Grid SingleBar(double rawVal, double max, string hex, string label) {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });

            var track = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = Theme.Brush("#171F30"), VerticalAlignment = VerticalAlignment.Center };
            // 低-04: Zero or missing (<0) draws empty track — never fake 2% bar!
            if (rawVal > 0) {
                double frac = Math.Min(1.0, rawVal / max);
                var ig = new Grid();
                ig.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(frac, GridUnitType.Star) });
                ig.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0 - frac, GridUnitType.Star) });
                var fill = new Border { CornerRadius = new CornerRadius(4), Background = Theme.Brush(hex) };
                Grid.SetColumn(fill, 0);
                ig.Children.Add(fill);
                track.Child = ig;
            }
            Grid.SetColumn(track, 0);
            g.Children.Add(track);

            var txt = Theme.Mono(label, 11, rawVal >= 0 ? Theme.Muted : Theme.Subtle);
            txt.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(txt, 1);
            g.Children.Add(txt);
            return g;
        }

        static StackPanel LegendDot(string hex, string text) {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = Theme.Brush(hex), Margin = new Thickness(0, 0, 6, 0) });
            sp.Children.Add(Theme.Text(text, 12, Theme.Muted));
            return sp;
        }
    }
}
