using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MateLite.UI {
    public static class Theme {
        public const string Bg = "#141219";
        public const string SidebarBg = "#191620";
        public const string CardBg = "#1F1B28";
        public const string CardAltBg = "#272232";
        public const string BorderHex = "#342E42";
        public const string Ink = "#F4EFF8";
        public const string Muted = "#9F96AD";
        public const string Accent = "#E884A7";
        public const string AccentDark = "#331622";
        public const string AccentSoft = "#322230";
        public const string Green = "#63D297";
        public const string GreenSoft = "#1B332A";
        public const string Amber = "#F2B866";
        public const string AmberSoft = "#362A1B";
        public const string Red = "#F27474";
        public const string Blue = "#88B4F2";

        public static SolidColorBrush Brush(string hex) {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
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

        public static Border Card(UIElement child, double padX = 20, double padY = 16, string bg = CardBg) {
            return new Border {
                Child = child,
                Background = Brush(bg),
                BorderBrush = Brush(BorderHex),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(padX, padY, padX, padY),
                Margin = new Thickness(0, 0, 0, 14)
            };
        }

        public static Border Badge(string text, string bgHex, string fgHex) {
            return new Border {
                Background = Brush(bgHex),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(9, 3, 9, 3),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock {
                    Text = text,
                    FontSize = 12,
                    Foreground = Brush(fgHex),
                    FontWeight = FontWeights.SemiBold
                }
            };
        }

        public static Button ActionButton(string label, string bgHex, string fgHex, Action onClick, double padX = 16, double padY = 8) {
            var btn = new Button {
                Content = label,
                Foreground = Brush(fgHex),
                Background = Brush(bgHex),
                BorderBrush = Brush(BorderHex),
                BorderThickness = new Thickness(bgHex == Accent ? 0 : 1),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(padX, padY, padX, padY),
                Cursor = Cursors.Hand
            };
            btn.Template = BuildButtonTemplate();
            if (onClick != null) {
                btn.Click += delegate {
                    try { onClick(); }
                    catch (Exception ex) { MessageBox.Show(ex.Message, "伴侣轻跑", MessageBoxButton.OK, MessageBoxImage.Warning); }
                };
            }
            return btn;
        }

        public static CheckBox Toggle(string text, bool isChecked, Action<bool> onChanged = null) {
            var cb = new CheckBox {
                Content = text,
                IsChecked = isChecked,
                Foreground = Brush(Ink),
                FontSize = 13,
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 6, 18, 4),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            if (onChanged != null) {
                cb.Checked += delegate { onChanged(true); };
                cb.Unchecked += delegate { onChanged(false); };
            }
            return cb;
        }

        public static ComboBox DarkComboBox(double width, bool editable = false) {
            var cb = new ComboBox {
                Width = width,
                IsEditable = editable,
                FontSize = 13,
                Foreground = Brush(Ink),
                Background = Brush(CardAltBg),
                BorderBrush = Brush(BorderHex),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 5, 10, 5),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            cb.Resources[SystemColors.WindowBrushKey] = Brush(CardAltBg);
            cb.Resources[SystemColors.WindowTextBrushKey] = Brush(Ink);
            cb.Resources[SystemColors.HighlightBrushKey] = Brush(AccentSoft);
            cb.Resources[SystemColors.HighlightTextBrushKey] = Brush(Accent);
            cb.Resources[SystemColors.ControlBrushKey] = Brush(CardAltBg);
            var itemStyle = new Style(typeof(ComboBoxItem));
            itemStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brush(CardAltBg)));
            itemStyle.Setters.Add(new Setter(Control.ForegroundProperty, Brush(Ink)));
            itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 6, 10, 6)));
            cb.ItemContainerStyle = itemStyle;
            if (!editable) cb.Template = BuildComboTemplate();
            return cb;
        }

        static ControlTemplate BuildComboTemplate() {
            var tpl = new ControlTemplate(typeof(ComboBox));
            var grid = new FrameworkElementFactory(typeof(Grid));

            var toggle = new FrameworkElementFactory(typeof(System.Windows.Controls.Primitives.ToggleButton));
            toggle.Name = "ToggleButton";
            toggle.SetValue(Control.FocusableProperty, false);
            toggle.SetValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,
                new System.Windows.Data.Binding("IsDropDownOpen") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent), Mode = System.Windows.Data.BindingMode.TwoWay });
            toggle.SetValue(System.Windows.Controls.Primitives.ButtonBase.ClickModeProperty, ClickMode.Press);
            var toggleTpl = new ControlTemplate(typeof(System.Windows.Controls.Primitives.ToggleButton));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, Brush(CardAltBg));
            bd.SetValue(Border.BorderBrushProperty, Brush(BorderHex));
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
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
            cp.SetValue(FrameworkElement.MarginProperty, new Thickness(10, 5, 26, 5));
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            grid.AppendChild(cp);

            var popup = new FrameworkElementFactory(typeof(System.Windows.Controls.Primitives.Popup));
            popup.Name = "Popup";
            popup.SetValue(System.Windows.Controls.Primitives.Popup.PlacementProperty, System.Windows.Controls.Primitives.PlacementMode.Bottom);
            popup.SetValue(System.Windows.Controls.Primitives.Popup.IsOpenProperty, new TemplateBindingExtension(ComboBox.IsDropDownOpenProperty));
            popup.SetValue(System.Windows.Controls.Primitives.Popup.AllowsTransparencyProperty, true);
            popup.SetValue(UIElement.FocusableProperty, false);
            var dropBorder = new FrameworkElementFactory(typeof(Border));
            dropBorder.SetValue(Border.BackgroundProperty, Brush(CardAltBg));
            dropBorder.SetValue(Border.BorderBrushProperty, Brush(BorderHex));
            dropBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            dropBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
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

        static ControlTemplate BuildButtonTemplate() {
            var tpl = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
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
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
            tpl.Triggers.Add(disabled);

            return tpl;
        }
    }
}
