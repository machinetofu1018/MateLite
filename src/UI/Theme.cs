using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace MateLite.UI {
    public static class Theme {
        // Refined Obsidian Charcoal + Luminous Sky / Mint Emerald flagship dark palette
        public const string Bg = "#0D0F14";
        public const string SidebarBg = "#11141B";
        public const string CardBg = "#161A23";
        public const string CardAltBg = "#1E2432";
        public const string WellBg = "#12161F";
        public const string BorderHex = "#242C3D";
        public const string BorderSoft = "#1D2332";

        public const string Ink = "#F8FAFC";
        public const string InkSoft = "#D6DEE9";
        public const string Muted = "#9AA6B8";
        public const string Subtle = "#6B788E";

        public const string Cyan = "#38BDF8";
        public const string CyanDeep = "#0EA5E9";
        public const string CyanInk = "#051420";
        public const string CyanSoft = "#12293C";

        public const string Indigo = "#818CF8";
        public const string IndigoSoft = "#1E2242";

        public const string Emerald = "#34D399";
        public const string EmeraldSoft = "#102C24";

        public const string Amber = "#FBBF24";
        public const string AmberSoft = "#302411";

        public const string Rose = "#FB7185";
        public const string RoseSoft = "#341622";

        public static SolidColorBrush Brush(string hex) {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        public static LinearGradientBrush Grad(string c1, string c2, double angle = 0) {
            var g = new LinearGradientBrush(
                (Color)ColorConverter.ConvertFromString(c1),
                (Color)ColorConverter.ConvertFromString(c2),
                angle);
            g.Freeze();
            return g;
        }

        public static TextBlock Text(string text, double size, string colorHex, bool bold = false) {
            return new TextBlock {
                Text = text,
                FontSize = size,
                Foreground = Brush(colorHex),
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        public static TextBlock Mono(string text, double size, string colorHex, bool bold = false) {
            var t = Text(text, size, colorHex, bold);
            t.FontFamily = new FontFamily("Cascadia Mono, Consolas, Segoe UI");
            return t;
        }

        public static TextBlock Glyph(int codePoint, string colorHex, double size = 15) {
            return new TextBlock {
                Text = char.ConvertFromUtf32(codePoint),
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = size,
                Foreground = Brush(colorHex),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
        }

        public static Border Card(UIElement child, double padX = 22, double padY = 18, string bg = CardBg, string border = BorderSoft) {
            return new Border {
                Child = child,
                Background = Brush(bg),
                BorderBrush = Brush(border),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(padX, padY, padX, padY),
                Margin = new Thickness(0, 0, 0, 14)
            };
        }

        public static Button ClickableCard(UIElement child, Action onClick, double padX = 20, double padY = 18) {
            var btn = new Button {
                Content = child,
                Background = Brush(CardBg),
                BorderBrush = Brush(BorderSoft),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(padX, padY, padX, padY),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Cursor = Cursors.Hand,
                Template = BuildClickableCardTemplate()
            };
            WireClick(btn, onClick);
            return btn;
        }

        static ControlTemplate BuildClickableCardTemplate() {
            var tpl = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "CardBd";
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, Brush(CardAltBg), "CardBd"));
            hover.Setters.Add(new Setter(Border.BorderBrushProperty, Brush("#32425D"), "CardBd"));
            tpl.Triggers.Add(hover);
            return tpl;
        }

        public static Border Pill(string text, string bgHex, string fgHex, double fontSize = 12) {
            return new Border {
                Background = Brush(bgHex),
                CornerRadius = new CornerRadius(99),
                Padding = new Thickness(12, 5, 12, 5),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock {
                    Text = text,
                    FontSize = fontSize,
                    Foreground = Brush(fgHex),
                    FontWeight = FontWeights.SemiBold
                }
            };
        }

        public static Button PrimaryButton(string label, Action onClick, double padX = 22, double padY = 11) {
            var btn = new Button {
                Content = label,
                Foreground = Brush(CyanInk),
                Background = Grad("#38BDF8", "#60A5FA", 15),
                BorderThickness = new Thickness(0),
                FontSize = 14.5,
                FontWeight = FontWeights.Bold,
                Padding = new Thickness(padX, padY, padX, padY),
                Cursor = Cursors.Hand,
                Template = BuildButtonTemplate(10)
            };
            WireClick(btn, onClick);
            return btn;
        }

        public static Button ActionButton(string label, string bgHex, string fgHex, Action onClick, double padX = 16, double padY = 8) {
            var btn = new Button {
                Content = label,
                Foreground = Brush(fgHex),
                Background = Brush(bgHex),
                BorderBrush = Brush(BorderHex),
                BorderThickness = new Thickness(1),
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(padX, padY, padX, padY),
                Cursor = Cursors.Hand,
                Template = BuildButtonTemplate(9)
            };
            WireClick(btn, onClick);
            return btn;
        }

        static void WireClick(Button btn, Action onClick) {
            if (onClick == null) return;
            btn.Click += delegate {
                try { onClick(); }
                catch (Exception ex) { MessageBox.Show(ex.Message, "伴侣轻跑", MessageBoxButton.OK, MessageBoxImage.Warning); }
            };
        }

        /// <summary>
        /// Modern pill toggle switch replacing legacy Windows checkboxes.
        /// </summary>
        public static CheckBox Switch(string label, bool isChecked, Action<bool> onChanged = null) {
            var cb = new CheckBox {
                Content = label,
                IsChecked = isChecked,
                Foreground = Brush(Ink),
                FontSize = 14,
                Cursor = Cursors.Hand,
                VerticalContentAlignment = VerticalAlignment.Center,
                Template = BuildSwitchTemplate()
            };
            if (onChanged != null) {
                cb.Checked += delegate { onChanged(true); };
                cb.Unchecked += delegate { onChanged(false); };
            }
            return cb;
        }

        /// <summary>
        /// Clean divider-separated setting row (no box-in-box clutter, comfortable 2K font sizes).
        /// </summary>
        public static Border CleanSettingRow(string title, string subtitle, bool isChecked, Action<bool> onChanged, out CheckBox toggle, bool isLast = false) {
            var dock = new DockPanel();
            toggle = Switch("", isChecked, onChanged);
            toggle.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(toggle, Dock.Right);
            dock.Children.Add(toggle);

            var left = new StackPanel { Margin = new Thickness(0, 0, 20, 0), VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(Text(title, 15, Ink, true));
            if (!string.IsNullOrEmpty(subtitle)) {
                var sub = Text(subtitle, 13, Muted);
                sub.Margin = new Thickness(0, 4, 0, 0);
                left.Children.Add(sub);
            }
            dock.Children.Add(left);

            return new Border {
                Child = dock,
                Background = Brushes.Transparent,
                BorderBrush = Brush(BorderSoft),
                BorderThickness = new Thickness(0, 0, 0, isLast ? 0 : 1),
                Padding = new Thickness(2, 14, 2, 14)
            };
        }

        public static Border SettingRow(string title, string subtitle, string tagText, string tagBg, string tagFg, bool isChecked, Action<bool> onChanged, out CheckBox toggle) {
            return CleanSettingRow(title, subtitle, isChecked, onChanged, out toggle, false);
        }

        public static ScrollViewer DarkScroll(UIElement content) {
            var sv = new ScrollViewer {
                Content = content,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Background = Brush(Bg)
            };
            sv.Resources[typeof(ScrollBar)] = BuildSlimScrollBarStyle();
            return sv;
        }

        public static ComboBox DarkComboBox(double width) {
            var cb = new ComboBox {
                Width = width,
                FontSize = 14,
                Foreground = Brush(Ink),
                Background = Brush(CardBg),
                BorderBrush = Brush(BorderHex),
                BorderThickness = new Thickness(1),
                VerticalContentAlignment = VerticalAlignment.Center,
                Template = BuildComboTemplate()
            };
            var itemStyle = new Style(typeof(ComboBoxItem));
            itemStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brush(CardAltBg)));
            itemStyle.Setters.Add(new Setter(Control.ForegroundProperty, Brush(Ink)));
            itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 7, 10, 7)));
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Control.BackgroundProperty, Brush(CyanSoft)));
            hover.Setters.Add(new Setter(Control.ForegroundProperty, Brush(Cyan)));
            itemStyle.Triggers.Add(hover);
            cb.ItemContainerStyle = itemStyle;
            return cb;
        }

        static ControlTemplate BuildButtonTemplate(double radius) {
            var tpl = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.88));
            tpl.Triggers.Add(hover);
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.42));
            tpl.Triggers.Add(disabled);
            return tpl;
        }

        static ControlTemplate BuildSwitchTemplate() {
            var tpl = new ControlTemplate(typeof(CheckBox));
            var sp = new FrameworkElementFactory(typeof(StackPanel));
            sp.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            sp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

            var track = new FrameworkElementFactory(typeof(Border));
            track.Name = "Track";
            track.SetValue(FrameworkElement.WidthProperty, 42.0);
            track.SetValue(FrameworkElement.HeightProperty, 23.0);
            track.SetValue(Border.CornerRadiusProperty, new CornerRadius(11.5));
            track.SetValue(Border.BackgroundProperty, Brush("#283142"));
            track.SetValue(Border.BorderBrushProperty, Brush("#344056"));
            track.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            track.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

            var thumb = new FrameworkElementFactory(typeof(Ellipse));
            thumb.Name = "Thumb";
            thumb.SetValue(FrameworkElement.WidthProperty, 17.0);
            thumb.SetValue(FrameworkElement.HeightProperty, 17.0);
            thumb.SetValue(Shape.FillProperty, Brush("#CBD5E1"));
            thumb.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            thumb.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            thumb.SetValue(FrameworkElement.MarginProperty, new Thickness(2.5, 0, 2.5, 0));
            track.AppendChild(thumb);
            sp.AppendChild(track);

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 0, 0, 0));
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            sp.AppendChild(cp);

            tpl.VisualTree = sp;

            var checkedTrig = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
            checkedTrig.Setters.Add(new Setter(Border.BackgroundProperty, Brush(CyanDeep), "Track"));
            checkedTrig.Setters.Add(new Setter(Border.BorderBrushProperty, Brush(Cyan), "Track"));
            checkedTrig.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right, "Thumb"));
            checkedTrig.Setters.Add(new Setter(Shape.FillProperty, Brush("#FFFFFF"), "Thumb"));
            tpl.Triggers.Add(checkedTrig);
            return tpl;
        }

        static Style BuildSlimScrollBarStyle() {
            const string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>" +
                "<Setter Property='Width' Value='7'/>" +
                "<Setter Property='Background' Value='Transparent'/>" +
                "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>" +
                "<Grid Background='Transparent'><Track Name='PART_Track' IsDirectionReversed='True'>" +
                "<Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'>" +
                "<Border x:Name='b' Background='#2A354D' CornerRadius='3.5' Margin='1,2,1,2'/>" +
                "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#3D4F73'/></Trigger></ControlTemplate.Triggers>" +
                "</ControlTemplate></Thumb.Template></Thumb></Track.Thumb>" +
                "</Track></Grid></ControlTemplate></Setter.Value></Setter></Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        static ControlTemplate BuildComboTemplate() {
            var tpl = new ControlTemplate(typeof(ComboBox));
            var grid = new FrameworkElementFactory(typeof(Grid));

            var toggle = new FrameworkElementFactory(typeof(ToggleButton));
            toggle.SetValue(Control.FocusableProperty, false);
            toggle.SetValue(ToggleButton.IsCheckedProperty,
                new Binding("IsDropDownOpen") { RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent), Mode = BindingMode.TwoWay });
            toggle.SetValue(ButtonBase.ClickModeProperty, ClickMode.Press);
            var toggleTpl = new ControlTemplate(typeof(ToggleButton));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, Brush(WellBg));
            bd.SetValue(Border.BorderBrushProperty, Brush(BorderHex));
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            var arrow = new FrameworkElementFactory(typeof(TextBlock));
            arrow.SetValue(TextBlock.TextProperty, "▾");
            arrow.SetValue(TextBlock.ForegroundProperty, Brush(Muted));
            arrow.SetValue(TextBlock.FontSizeProperty, 12.0);
            arrow.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            arrow.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            arrow.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 10, 0));
            bd.AppendChild(arrow);
            toggleTpl.VisualTree = bd;
            toggle.SetValue(Control.TemplateProperty, toggleTpl);
            grid.AppendChild(toggle);

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(UIElement.IsHitTestVisibleProperty, false);
            cp.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ComboBox.SelectionBoxItemProperty));
            cp.SetValue(ContentPresenter.ContentTemplateProperty, new TemplateBindingExtension(ComboBox.SelectionBoxItemTemplateProperty));
            cp.SetValue(FrameworkElement.MarginProperty, new Thickness(11, 6, 26, 6));
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            grid.AppendChild(cp);

            var popup = new FrameworkElementFactory(typeof(Popup));
            popup.SetValue(Popup.PlacementProperty, PlacementMode.Bottom);
            popup.SetValue(Popup.IsOpenProperty, new TemplateBindingExtension(ComboBox.IsDropDownOpenProperty));
            popup.SetValue(Popup.AllowsTransparencyProperty, true);
            popup.SetValue(UIElement.FocusableProperty, false);
            var dropBorder = new FrameworkElementFactory(typeof(Border));
            dropBorder.SetValue(Border.BackgroundProperty, Brush(CardAltBg));
            dropBorder.SetValue(Border.BorderBrushProperty, Brush(BorderHex));
            dropBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            dropBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            dropBorder.SetValue(FrameworkElement.MinWidthProperty, new TemplateBindingExtension(FrameworkElement.ActualWidthProperty));
            dropBorder.SetValue(FrameworkElement.MaxHeightProperty, 240.0);
            var sc = new FrameworkElementFactory(typeof(ScrollViewer));
            var items = new FrameworkElementFactory(typeof(StackPanel));
            items.SetValue(Panel.IsItemsHostProperty, true);
            sc.AppendChild(items);
            dropBorder.AppendChild(sc);
            popup.AppendChild(dropBorder);
            grid.AppendChild(popup);

            tpl.VisualTree = grid;
            return tpl;
        }
    }
}
