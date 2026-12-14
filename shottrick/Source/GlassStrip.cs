using System;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ShotTrick
{
    // The reader supplies cups in physical order. The strip never modifies that array.
    internal sealed class GlassStrip : Border
    {
        static readonly FontFamily Face = new FontFamily("Segoe UI, Microsoft JhengHei UI, Microsoft YaHei UI");
        static readonly Brush Gold = Paint("#FFD894"), Mint = Paint("#7BE3C2"), Rose = Paint("#FFA9B6");
        static readonly Brush White = Paint("#F5F3F0"), Light = Paint("#C6C7D6"), Muted = Paint("#ACAEBF");
        static readonly Brush Lilac = Paint("#D1BEFF");
        static readonly Brush Base = Paint("#1B1C26"), Edge = Paint("#373846"), Night = Paint("#272835");
        static readonly Brush Lit = Paint("#443425"), LitEdge = Paint("#F0BE72"), Ink = Paint("#302313");
        static readonly Geometry Glass = ShapeOf("M4,4 H22 L19,24 Q19,26 17,26 H9 Q7,26 7,24 Z M8,22 H18 M8,7 L9,13");
        static readonly Geometry Liquid = ShapeOf("M7.3,12 Q10,10.5 13,12 T18.8,12 L17.5,20 H8.6 Z");
        static readonly Geometry Spark = ShapeOf("M24,0 L25.5,4.5 30,6 25.5,7.5 24,12 22.5,7.5 18,6 22.5,4.5 Z");
        readonly bool compact;
        string signature;

        static Brush Paint(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        static Geometry ShapeOf(string path)
        {
            var shape = Geometry.Parse(path);
            shape.Freeze();
            return shape;
        }

        internal GlassStrip(bool compact)
        {
            this.compact = compact;
            Height = compact ? 88 : 156;
            HorizontalAlignment = HorizontalAlignment.Stretch;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            ClipToBounds = true;
            Background = Base;
            CornerRadius = new CornerRadius(compact ? 10 : 13);
            BorderThickness = new Thickness(1);
            BorderBrush = Edge;
            Padding = new Thickness(compact ? 2 : 5);
            Present(null, "等候桌上發杯", false);
        }

        static TextBlock Text(string value, double size, Brush tone, bool bold)
        {
            return new TextBlock {
                Text = value, FontFamily = Face, FontSize = size, Foreground = tone,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
        }

        static Viewbox Mark(Brush fill, bool active, double size)
        {
            var drawing = new Canvas { Width = 30, Height = 28, SnapsToDevicePixels = false };
            drawing.Children.Add(new Path {
                Data = Glass, Stroke = active ? Gold : Light, StrokeThickness = 1.9,
                StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            });
            drawing.Children.Add(new Path { Data = Liquid, Fill = fill });
            if (active) drawing.Children.Add(new Path { Data = Spark, Fill = Gold });
            return new Viewbox { Child = drawing, Width = size, Height = size };
        }

        static string Side(int index, int count)
        {
            if (count == 1) return "單杯";
            if (count > 3) return (index + 1).ToString(CultureInfo.InvariantCulture);
            if (index == 0) return "左";
            return index == count - 1 ? "右" : "中";
        }

        static Viewbox Fit(UIElement item)
        {
            return new Viewbox { Child = item, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }

        Border Tile(Cup cup, int index, int count)
        {
            bool dense = count > 4;
            string side = Side(index, count);
            bool focus = cup.Focused;
            Brush color = cup.Alcohol < 0 ? Mint : cup.Alcohol == 0 ? White : cup.Alcohol >= 5 ? Rose : Gold;
            var panel = new Grid();
            panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(compact ? 18 : 26) });
            panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(compact ? 18 : 23) });
            if (!compact) panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(21) });

            var top = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = Mark(color, focus, compact ? 16 : 22);
            icon.Margin = new Thickness(0, 0, compact ? 3 : 6, 0);
            top.Children.Add(icon);
            top.Children.Add(Text(side, compact ? 13 : 16, focus ? Gold : White, true));
            if (!compact && focus && !dense) {
                top.Children.Add(new Border {
                    Background = Gold, CornerRadius = new CornerRadius(4),
                    Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(5, 2, 5, 2),
                    VerticalAlignment = VerticalAlignment.Center, Child = Text("指向", 11, Ink, true)
                });
            }
            panel.Children.Add(Fit(top));
            var number = Text(cup.Alcohol.ToString("+0;−0;0", CultureInfo.InvariantCulture),
                              compact ? (dense ? 24 : 28) : (dense ? 36 : 42), color, true);
            number.FontWeight = FontWeights.Bold;
            var value = Fit(number);
            Grid.SetRow(value, 1);
            panel.Children.Add(value);
            int bonus = CardCatalog.Bonus(cup.DrinkId);
            string drink = CardCatalog.Drink(cup.DrinkId);
            string reward = bonus < 0 ? "卡牌未知" : bonus == 0 ? "基礎隨機" :
                (compact && dense ? "" : compact || dense ? "＋" : "專屬  ·  ") + CardCatalog.Name(bonus);
            var preview = Fit(Text(reward, compact ? 13 : 15, bonus > 0 ? (focus ? Gold : Lilac) : Light, bonus > 0));
            Grid.SetRow(preview, 2);
            panel.Children.Add(preview);
            if (!compact) {
                string note = drink + (cup.Opened ? "  ·  已查驗" : "");
                var bottom = Fit(Text(note, dense ? 12 : 13, cup.Opened ? Mint : focus ? Gold : Muted, false));
                Grid.SetRow(bottom, 3);
                panel.Children.Add(bottom);
            }
            var cell = new Border {
                Background = focus ? Lit : Night, BorderBrush = focus ? LitEdge : Edge,
                BorderThickness = new Thickness(focus ? 2 : 1), CornerRadius = new CornerRadius(compact ? 7 : 9),
                Margin = new Thickness(compact ? 2 : 4),
                Padding = new Thickness(compact ? 2 : 6, compact ? 2 : 5, compact ? 2 : 6, compact ? 2 : 5),
                Child = panel
            };
            if (!compact) {
                string first = drink + "    ·    酒款 #" + cup.DrinkId.ToString(CultureInfo.InvariantCulture);
                string details = bonus < 0 ? "尚無對應的卡牌資料" :
                    "基礎隨機    ·    查驗 70% ／ 雙杯雙飲 20% ／ 冷靜 10%" +
                    "\n繁中版    ·    檢查 ／ 雙手 ／ 醒酒" +
                    (bonus > 0 ? "\n專屬卡    ·    " + CardCatalog.Tooltip(bonus) : "");
                cell.ToolTip = first + "\n" + details;
            }
            System.Windows.Automation.AutomationProperties.SetName(cell, side + "  " + drink + "  " + number.Text + "  " + reward +
                (focus ? "  目前指向" : "") + (cup.Opened ? "  已查驗" : ""));
            return cell;
        }

        internal void Present(Cup[] cups, string idle, bool reversed)
        {
            int n = cups == null ? 0 : cups.Length;
            if (n < 1 || n > 6) {
                string message = n > 6 ? "正在確認酒杯位置" : String.IsNullOrWhiteSpace(idle) ? "等候桌上發杯" : idle;
                if (signature == "idle/" + message) return;
                var info = Text(message, compact ? 13 : 15, Light, true);
                info.TextWrapping = TextWrapping.Wrap;
                info.TextTrimming = TextTrimming.CharacterEllipsis;
                info.Margin = new Thickness(compact ? 10 : 22, 4, compact ? 10 : 22, 4);
                Child = info;
                signature = "idle/" + message;
                return;
            }
            // Do not repaint for small position changes unless they affect the displayed order.
            var key = new StringBuilder();
            for (int i = 0; i < n; ++i) {
                Cup c = cups[reversed ? n - 1 - i : i];
                key.Append(c.Alcohol).Append('/').Append(c.DrinkId).Append('/')
                   .Append(c.Focused ? '1' : '0').Append(c.Opened ? '1' : '0').Append('|');
            }
            string next = key.ToString();
            if (signature == next) return;
            var line = new UniformGrid { Rows = 1, Columns = n };
            for (int i = 0; i < n; ++i) line.Children.Add(Tile(cups[reversed ? n - 1 - i : i], i, n));
            Child = line;
            signature = next;
        }
    }
}
