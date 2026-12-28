using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using MateLite.Core;

namespace MateLite.UI {
    /// <summary>
    /// Native WPF vector charts: smooth gradient area chart, mini KPI sparkline,
    /// CPU core topology visual grid, inline progress bars, and grouped bar comparison chart.
    /// </summary>
    public static class Charts {
        /// <summary>
        /// Real-time dual-series gradient-filled area chart (e.g., Streaming CPU% & GPU 3D%).
        /// </summary>
        public sealed class LiveAreaChart : Border {
            readonly Canvas canvas = new Canvas { ClipToBounds = true };
            readonly Queue<double> seriesA = new Queue<double>();
            readonly Queue<double> seriesB = new Queue<double>();
            readonly string colorA, colorB;
            const int MaxPoints = 32;

            public LiveAreaChart(string hexA, string hexB, double height = 148) {
                colorA = hexA;
                colorB = hexB;
                Height = height;
                Background = Theme.Brush(Theme.WellBg);
                BorderBrush = Theme.Brush(Theme.BorderSoft);
                BorderThickness = new Thickness(1);
                CornerRadius = new CornerRadius(10);
                Padding = new Thickness(10, 10, 10, 8);
                Child = canvas;
                SizeChanged += delegate { Render(); };
            }

            public void Push(double valA, double valB) {
                seriesA.Enqueue(valA < 0 || double.IsNaN(valA) ? 0 : valA);
                seriesB.Enqueue(valB < 0 || double.IsNaN(valB) ? 0 : valB);
                while (seriesA.Count > MaxPoints) seriesA.Dequeue();
                while (seriesB.Count > MaxPoints) seriesB.Dequeue();
                Render();
            }

            public void SeedDemoIfEmpty(double a, double b) {
                if (seriesA.Count > 0) return;
                seriesA.Enqueue(Math.Max(0, a));
                seriesB.Enqueue(Math.Max(0, b));
                Render();
            }

            void Render() {
                canvas.Children.Clear();
                double w = canvas.ActualWidth;
                double h = canvas.ActualHeight;
                if (w < 40 || h < 30) return;

                double padL = 34, padR = 8, padT = 8, padB = 18;
                double plotW = w - padL - padR;
                double plotH = h - padT - padB;
                if (plotW <= 10 || plotH <= 10) return;

                double peak = 20.0;
                foreach (var v in seriesA) if (v > peak) peak = v;
                foreach (var v in seriesB) if (v > peak) peak = v;
                double maxY = Math.Ceiling(peak / 10.0) * 10.0;
                if (maxY < 20) maxY = 20;

                // Horizontal grid lines & Y axis labels
                for (int i = 0; i <= 3; i++) {
                    double frac = i / 3.0;
                    double y = padT + plotH * (1.0 - frac);
                    var line = new Line {
                        X1 = padL, X2 = padL + plotW, Y1 = y, Y2 = y,
                        Stroke = Theme.Brush("#1E283B"),
                        StrokeThickness = 1,
                        StrokeDashArray = i == 0 ? null : new DoubleCollection { 3, 4 }
                    };
                    canvas.Children.Add(line);
                    var lbl = Theme.Mono(((int)Math.Round(maxY * frac)) + "%", 10, Theme.Subtle);
                    Canvas.SetLeft(lbl, 0);
                    Canvas.SetTop(lbl, y - 7);
                    canvas.Children.Add(lbl);
                }

                // Time axis hints
                var tLeft = Theme.Mono("-60s", 10, Theme.Subtle);
                Canvas.SetLeft(tLeft, padL); Canvas.SetTop(tLeft, padT + plotH + 3);
                canvas.Children.Add(tLeft);
                var tRight = Theme.Mono("实时", 10, Theme.Subtle);
                Canvas.SetLeft(tRight, padL + plotW - 24); Canvas.SetTop(tRight, padT + plotH + 3);
                canvas.Children.Add(tRight);

                DrawSeries(seriesB.ToArray(), colorB, padL, padT, plotW, plotH, maxY);
                DrawSeries(seriesA.ToArray(), colorA, padL, padT, plotW, plotH, maxY);
            }

            void DrawSeries(double[] vals, string hex, double padL, double padT, double plotW, double plotH, double maxY) {
                if (vals.Length == 0) return;
                var pts = new PointCollection();
                int count = vals.Length;
                for (int i = 0; i < count; i++) {
                    double x = count == 1 ? padL + plotW : padL + plotW * (MaxPoints - count + i) / (double)(MaxPoints - 1);
                    double y = padT + plotH * (1.0 - Math.Min(1.0, Math.Max(0.0, vals[i] / maxY)));
                    pts.Add(new Point(x, y));
                }
                if (count == 1) {
                    pts.Insert(0, new Point(padL + plotW - 14, pts[0].Y));
                }

                // Gradient area fill
                var areaPts = new PointCollection(pts);
                areaPts.Add(new Point(pts[pts.Count - 1].X, padT + plotH));
                areaPts.Add(new Point(pts[0].X, padT + plotH));
                var baseCol = (Color)ColorConverter.ConvertFromString(hex);
                var fill = new LinearGradientBrush(
                    Color.FromArgb(62, baseCol.R, baseCol.G, baseCol.B),
                    Color.FromArgb(0, baseCol.R, baseCol.G, baseCol.B),
                    90);
                fill.Freeze();
                canvas.Children.Add(new Polygon { Points = areaPts, Fill = fill });

                // Crisp stroke line
                canvas.Children.Add(new Polyline {
                    Points = pts,
                    Stroke = Theme.Brush(hex),
                    StrokeThickness = 2.0,
                    StrokeLineJoin = PenLineJoin.Round
                });

                // Glowing latest point dot
                var last = pts[pts.Count - 1];
                var dot = new Ellipse {
                    Width = 6, Height = 6,
                    Fill = Theme.Brush(hex),
                    Stroke = Theme.Brush(Theme.WellBg),
                    StrokeThickness = 1.5
                };
                Canvas.SetLeft(dot, last.X - 3);
                Canvas.SetTop(dot, last.Y - 3);
                canvas.Children.Add(dot);
            }
        }

        /// <summary>
        /// Compact sparkline inside KPI cards.
        /// </summary>
        public sealed class Sparkline : Canvas {
            readonly Queue<double> values = new Queue<double>();
            readonly string hex;
            const int Max = 20;

            public Sparkline(string colorHex, double width = 68, double height = 26) {
                hex = colorHex;
                Width = width;
                Height = height;
                VerticalAlignment = VerticalAlignment.Bottom;
            }

            public void Push(double v) {
                values.Enqueue(v < 0 || double.IsNaN(v) ? 0 : v);
                while (values.Count > Max) values.Dequeue();
                Redraw();
            }

            void Redraw() {
                Children.Clear();
                var arr = values.ToArray();
                if (arr.Length < 2) return;
                double max = Math.Max(10.0, arr.Max());
                var pts = new PointCollection();
                for (int i = 0; i < arr.Length; i++) {
                    double x = Width * i / (double)(arr.Length - 1);
                    double y = Height - 2 - (Height - 4) * Math.Min(1.0, arr[i] / max);
                    pts.Add(new Point(x, y));
                }
                var area = new PointCollection(pts);
                area.Add(new Point(Width, Height));
                area.Add(new Point(0, Height));
                var c = (Color)ColorConverter.ConvertFromString(hex);
                var fill = new LinearGradientBrush(Color.FromArgb(50, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B), 90);
                fill.Freeze();
                Children.Add(new Polygon { Points = area, Fill = fill });
                Children.Add(new Polyline { Points = pts, Stroke = Theme.Brush(hex), StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round });
            }
        }

        /// <summary>
        /// Visual CPU physical core allocation grid (e.g., C0..C5 Game Exclusive vs C6..C7 Isolated).
        /// </summary>
        public static WrapPanel CoreTopologyGrid(CpuTopologyInfo topo, bool active) {
            var wrap = new WrapPanel { Margin = new Thickness(0, 8, 0, 2) };
            int phys = Math.Max(1, Math.Min(32, topo.PhysicalCores));
            int threadsPerCore = Math.Max(1, topo.LogicalProcessors / phys);
            var isoSet = new HashSet<int>(topo.IsolatedLogicalIds);

            for (int c = 0; c < phys; c++) {
                int firstLogical = c * threadsPerCore;
                bool isIso = isoSet.Contains(firstLogical);
                string bg = isIso ? (active ? Theme.IndigoSoft : "#181B30") : (active ? Theme.EmeraldSoft : "#111C24");
                string bd = isIso ? (active ? Theme.Indigo : "#333A63") : (active ? Theme.Emerald : "#1F3642");
                string fg = isIso ? (active ? Theme.Indigo : "#A5B4FC") : (active ? Theme.Emerald : Theme.InkSoft);
                string role = isIso ? "隔离区" : "游戏核";

                var st = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                st.Children.Add(Theme.Mono("C" + c, 11.5, fg, true));
                var rt = Theme.Text(role, 9.5, isIso ? Theme.Muted : Theme.Subtle);
                rt.HorizontalAlignment = HorizontalAlignment.Center;
                st.Children.Add(rt);

                wrap.Children.Add(new Border {
                    Width = 52,
                    Height = 38,
                    Margin = new Thickness(0, 0, 6, 6),
                    CornerRadius = new CornerRadius(7),
                    Background = Theme.Brush(bg),
                    BorderBrush = Theme.Brush(bd),
                    BorderThickness = new Thickness(1),
                    Child = st,
                    ToolTip = isIso
                        ? string.Format("物理核 C{0}：后台隔离区（伴侣网页渲染 / VTS / 面捕）", c)
                        : string.Format("物理核 C{0}：游戏独占清洁区（保护帧时间与 3D V-Cache）", c)
                });
            }
            return wrap;
        }

        /// <summary>
        /// Inline horizontal meter bar for bottleneck breakdown table.
        /// </summary>
        public static Grid InlineMeter(double value, double maxScale, string unit, string barHex) {
            var g = new Grid { VerticalAlignment = VerticalAlignment.Center };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });

            var track = new Border {
                Height = 6,
                CornerRadius = new CornerRadius(3),
                Background = Theme.Brush("#1A2233"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            if (value > 0) {
                double frac = Math.Min(1.0, Math.Max(0.03, value / maxScale));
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

            var lbl = Theme.Mono(BenchStorage.Fmt(value, unit), 12, value >= 0 ? Theme.InkSoft : Theme.Subtle, value >= 4.0);
            lbl.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(lbl, 1);
            g.Children.Add(lbl);
            return g;
        }

        /// <summary>
        /// Visual grouped horizontal bar chart comparing Baseline A vs Comparison B.
        /// </summary>
        public static StackPanel ComparisonChart(BenchSummary a, BenchSummary b) {
            var root = new StackPanel();
            if (a == null || b == null) {
                root.Children.Add(Theme.Text("完成两次 60 秒验证（如优化前 A 与优化后 B）后，这里将自动渲染可视化柱状收益对比图。", 13, Theme.Muted));
                return root;
            }

            // Legend header
            var leg = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            leg.Children.Add(LegendDot("#475569", "基线 A：" + a.Id + (string.IsNullOrEmpty(a.Label) ? "" : " · " + a.Label)));
            var lb = LegendDot(Theme.Cyan, "对比 B：" + b.Id + (string.IsNullOrEmpty(b.Label) ? "" : " · " + b.Label));
            lb.Margin = new Thickness(18, 0, 0, 0);
            leg.Children.Add(lb);
            root.Children.Add(leg);

            var rows = new List<Tuple<string, double, double, string, bool>> {
                Tuple.Create("直播链路 CPU", a.StreamCpuTotal, b.StreamCpuTotal, "%", false),
                Tuple.Create("直播链路 GPU 3D", a.Stream3DTotal, b.Stream3DTotal, "%", false),
                Tuple.Create("采集合成 3D", a.MediaSdk3D, b.MediaSdk3D, "%", false),
                Tuple.Create("伴侣界面 CPU", a.MateUiCpu, b.MateUiCpu, "%", false),
                Tuple.Create("VTS + 面捕 CPU", SumPos(a.VtsCpu, a.FaceCpu), SumPos(b.VtsCpu, b.FaceCpu), "%", false),
                Tuple.Create("VTS + 面捕 3D", SumPos(a.Vts3D, a.Face3D), SumPos(b.Vts3D, b.Face3D), "%", false),
                Tuple.Create("系统总 CPU", a.SystemCpu, b.SystemCpu, "%", false),
                Tuple.Create("整卡 GPU 3D", a.TotalGpu3D, b.TotalGpu3D, "%", false)
            };
            if (a.AvgFps > 0 && b.AvgFps > 0) {
                rows.Add(Tuple.Create("游戏平均帧率", a.AvgFps, b.AvgFps, " FPS", true));
                rows.Add(Tuple.Create("游戏 1% Low", a.Low1Fps, b.Low1Fps, " FPS", true));
            }

            foreach (var r in rows) {
                if (r.Item2 < 0 && r.Item3 < 0) continue;
                double va = Math.Max(0, r.Item2), vb = Math.Max(0, r.Item3);
                double max = Math.Max(1.0, Math.Max(va, vb) * 1.15);
                double diff = (r.Item2 >= 0 && r.Item3 >= 0) ? (r.Item3 - r.Item2) : 0;
                bool hasDiff = r.Item2 >= 0 && r.Item3 >= 0;
                bool meaningful = hasDiff && Math.Abs(diff) >= (r.Item4 == "%" ? 0.3 : 1.0);
                bool improved = r.Item5 ? diff > 0 : diff < 0;

                var rowGrid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });

                var lbl = Theme.Text(r.Item1, 12.5, Theme.InkSoft, true);
                Grid.SetColumn(lbl, 0);
                rowGrid.Children.Add(lbl);

                var bars = new StackPanel { Margin = new Thickness(8, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
                bars.Children.Add(SingleBar(va, max, "#475569", BenchStorage.Fmt(r.Item2, r.Item4)));
                var barB = SingleBar(vb, max, meaningful ? (improved ? Theme.Emerald : Theme.Rose) : Theme.Cyan, BenchStorage.Fmt(r.Item3, r.Item4));
                barB.Margin = new Thickness(0, 4, 0, 0);
                bars.Children.Add(barB);
                Grid.SetColumn(bars, 1);
                rowGrid.Children.Add(bars);

                string deltaStr = hasDiff ? diff.ToString("+0.00;-0.00;0.00") + (r.Item4 == "%" ? " pp" : r.Item4) : "—";
                string pBg = meaningful ? (improved ? Theme.EmeraldSoft : Theme.RoseSoft) : Theme.WellBg;
                string pFg = meaningful ? (improved ? Theme.Emerald : Theme.Rose) : Theme.Muted;
                var badge = Theme.Pill(deltaStr, pBg, pFg, 11.5);
                badge.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(badge, 2);
                rowGrid.Children.Add(badge);

                root.Children.Add(rowGrid);
            }
            return root;
        }

        static Grid SingleBar(double val, double max, string hex, string label) {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(66) });

            var track = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = Theme.Brush("#171F30"), VerticalAlignment = VerticalAlignment.Center };
            double frac = Math.Min(1.0, Math.Max(0.02, val / max));
            var ig = new Grid();
            ig.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(frac, GridUnitType.Star) });
            ig.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0 - frac, GridUnitType.Star) });
            var fill = new Border { CornerRadius = new CornerRadius(4), Background = Theme.Brush(hex) };
            Grid.SetColumn(fill, 0);
            ig.Children.Add(fill);
            track.Child = ig;
            Grid.SetColumn(track, 0);
            g.Children.Add(track);

            var txt = Theme.Mono(label, 11, Theme.Muted);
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

        static double SumPos(double a, double b) {
            if (a < 0 && b < 0) return -1;
            return Math.Max(0, a) + Math.Max(0, b);
        }
    }
}
