using System;
using System.Globalization;

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace LaoWu
{
    internal static class Dialogs
    {
        private static readonly Brush Paper = Paint(0xFFF9EE), Ink = Paint(0x25211E),
            Dim = Paint(0x72685D), Line = Paint(0xE4DBCD), Fire = Paint(0xC9411D),
            Peach = Paint(0xFFE5CD), Pale = Paint(0xF5ECDE), White = Brushes.White;

        private static Brush Paint(int rgb)
        {
            var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            brush.Freeze();
            return brush;
        }

        private static TextBlock Label(string text, double size, Brush brush, bool bold = false)
        {
            return new TextBlock {
                Text = text, Foreground = brush, FontSize = size,
                FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            };
        }

        private static void Add(DockPanel row, UIElement child, Dock side)
        {
            DockPanel.SetDock(child, side);
            row.Children.Add(child);
        }

        private static Image Portrait(ImageSource picture, double width, double height)
        {
            var image = new Image { Source = picture, Width = width, Height = height, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            return image;
        }

        // Keep real WPF buttons for focus, keyboard activation and accessibility.
        private static Button ActionButton(string text, bool primary, double height = 40)
        {
            var fill = primary ? Fire : Pale;
            var b = new Button {
                Content = text, Height = height, FontSize = 14, FontWeight = FontWeights.Bold,
                Background = fill, Foreground = primary ? White : Ink, Cursor = Cursors.Hand,
                Padding = new Thickness(18, 0, 18, 0)
            };
            var shape = new FrameworkElementFactory(typeof(Border));
            shape.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
            shape.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            shape.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            shape.AppendChild(presenter);
            b.Template = new ControlTemplate(typeof(Button)) { VisualTree = shape };
            b.MouseEnter += delegate { b.Background = primary ? Ink : Line; };
            b.MouseLeave += delegate { b.Background = fill; };
            b.IsEnabledChanged += delegate { b.Opacity = b.IsEnabled ? 1 : 0.5; };
            return b;
        }

        private static Window Shell(string title, StackPanel panel, double width, bool compact)
        {
            Rect area = SystemParameters.WorkArea;
            var window = new Window {
                Title = "老吴 · " + title, WindowStyle = WindowStyle.None, AllowsTransparency = true,
                Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize, Topmost = true,
                WindowStartupLocation = compact ? WindowStartupLocation.Manual : WindowStartupLocation.CenterScreen,
                SizeToContent = SizeToContent.Height, Width = Math.Min(width + 28, area.Width),
                MaxHeight = Math.Max(180, area.Height - 8), UseLayoutRounding = true,
                FontFamily = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI"),
                FontSize = 14, Foreground = Ink
            };
            TextOptions.SetTextFormattingMode(window, TextFormattingMode.Display);
            var frame = new Border {
                Margin = new Thickness(14, 12, 14, 16), Padding = compact ? new Thickness(16, 10, 16, 16) : new Thickness(24, 20, 24, 24),
                Background = Paper, CornerRadius = new CornerRadius(20),
                BorderThickness = new Thickness(1), BorderBrush = Line,
                Effect = new DropShadowEffect { ShadowDepth = 3, Direction = 270, BlurRadius = 14, Opacity = 0.25 },
                Child = new ScrollViewer {
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = panel
                }
            };
            window.Content = frame;
            if (compact)
            {
                window.Left = area.Left + (area.Width - window.Width) / 2;
                window.SizeChanged += delegate {
                    window.Top = Math.Max(area.Top, area.Bottom - window.ActualHeight - 76);
                };
            }
            window.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Escape) { e.Handled = true; window.DialogResult = false; }
            };
            return window;
        }

        private static DockPanel Heading(Window window, string title, ImageSource picture = null)
        {
            var row = new DockPanel { Background = Brushes.Transparent };
            var dismiss = ActionButton("×", false, 29);
            dismiss.Width = 29;
            dismiss.FontFamily = new FontFamily("Segoe UI");
            dismiss.FontSize = 19;
            dismiss.FontWeight = FontWeights.Normal;
            dismiss.Padding = new Thickness(0);
            dismiss.ToolTip = "关闭 (Esc)";
            AutomationProperties.SetName(dismiss, "关闭");
            dismiss.Click += delegate { window.DialogResult = false; };
            Add(row, dismiss, Dock.Right);
            if (picture == null)
            {
                Add(row, new Border {
                    Background = Peach, CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(9, 4, 9, 4), VerticalAlignment = VerticalAlignment.Center,
                    Child = Label("老吴", 14, Fire, true)
                }, Dock.Left);
            }
            else Add(row, Portrait(picture, 36, 34), Dock.Left);
            var heading = Label(title, picture == null ? 22 : 15, Ink, true);
            heading.Margin = new Thickness(10, 0, 10, 0);
            Add(row, heading, Dock.Left);
            row.MouseLeftButtonDown += delegate { window.DragMove(); };
            return row;
        }

        private static TextBox Input(Panel parent, string hint, string initial, int limit)
        {
            var field = new TextBox {
                Text = initial ?? "", BorderThickness = new Thickness(0), Padding = new Thickness(0),
                Background = Brushes.Transparent, VerticalContentAlignment = VerticalAlignment.Center,
                FontSize = 15, Foreground = Ink, CaretBrush = Fire, SelectionBrush = Fire,
                AcceptsReturn = false, MaxLength = limit > 0 ? limit * 2 : 512
            };
            InputMethod.SetIsInputMethodEnabled(field, true);
            AutomationProperties.SetName(field, hint);
            var inner = new DockPanel();
            var box = new Border {
                Background = White, BorderBrush = Line, BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(11), Height = 44, Padding = new Thickness(11, 0, 11, 0),
                Child = inner
            };
            var count = Label("", 12, Dim);
            if (limit > 0)
            {
                count.Margin = new Thickness(7, 0, 0, 0);
                Add(inner, count, Dock.Right);
            }
            var placeholder = Label(hint, 14, Dim);
            placeholder.IsHitTestVisible = false;
            placeholder.Margin = new Thickness(2, 0, 0, 0);
            var layers = new Grid();
            layers.Children.Add(placeholder);
            layers.Children.Add(field);
            inner.Children.Add(layers);
            Action refresh = delegate {
                placeholder.Visibility = field.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                int n = Count(field.Text);
                count.Text = n + " / " + limit;
                count.Foreground = n > limit ? Fire : Dim;
            };
            field.TextChanged += delegate { refresh(); };
            field.GotKeyboardFocus += delegate { box.BorderBrush = Fire; };
            field.LostKeyboardFocus += delegate { box.BorderBrush = Line; };
            box.MouseLeftButtonDown += delegate { field.Focus(); };
            refresh();
            parent.Children.Add(box);
            return field;
        }

        private static void Bind(Window window, TextBox input, Button accept, Action submit)
        {
            window.Loaded += delegate {
                window.Activate();
                Keyboard.Focus(input);
                input.SelectAll();
            };
            // WPF reports candidate confirmation as ImeProcessed. Only a plain Enter submits.
            input.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Return && !e.IsRepeat) {
                    e.Handled = true;
                    if (accept.IsEnabled) submit();
                }
            };
            accept.Click += delegate { submit(); };
        }

        // Match the lobby's Unicode code point limits, including supplementary emoji.
        private static int Count(string s)
        {
            int n = 0;
            for (int i = 0; i < s.Length; i++, n++)
                if (char.IsSurrogatePair(s, i)) i++;
            return n;
        }

        private static string Clean(string text, int limit)
        {
            string s = text.Trim();
            if (Count(s) > limit) return "";
            bool visible = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsControl(c) || (c >= 0x2028 && c <= 0x202e) ||
                    (c >= 0x2066 && c <= 0x2069) || (char.IsSurrogate(c) && !char.IsSurrogatePair(s, i))) return "";
                if (!char.IsWhiteSpace(c) && CharUnicodeInfo.GetUnicodeCategory(s, i) != UnicodeCategory.Format)
                    visible = true;
                if (char.IsHighSurrogate(c)) i++;
            }
            return visible ? s.Normalize() : "";
        }

        public static bool Pick(ref string name, ref int skin, ImageSource[] pictures, string[] titles, bool first)
        {
            int count = Math.Min(pictures.Length, titles.Length);
            int choice = skin >= 0 && skin < count ? skin : 2;
            var panel = new StackPanel();
            var window = Shell(first ? "选择角色" : "修改角色", panel, 554, false);
            panel.Children.Add(Heading(window, first ? "挑一只猫" : "换只猫，改个名"));
            var sub = Label("上线后，所有人都能看到你的猫和昵称。", 13, Dim);
            sub.Margin = new Thickness(0, 9, 0, 15);
            panel.Children.Add(sub);

            var gallery = new Grid { Margin = new Thickness(-4, 0, -4, 0) };
            var names = new[] { "手绘梗图", "真猫", "真猫脸小身体" };
            var extras = new System.Windows.Controls.Primitives.UniformGrid {
                Columns = 3, Margin = new Thickness(-4, 0, -4, 0)
            };
            var tiles = new Border[count];
            var marks = new Border[count];
            var choices = new Button[count];
            Action<int> pick = delegate(int selected) {
                choice = selected;
                for (int i = 0; i < count; i++)
                {
                    bool on = i == selected;
                    tiles[i].Background = on ? Peach : White;
                    tiles[i].BorderBrush = on ? Fire : Line;
                    marks[i].Visibility = on ? Visibility.Visible : Visibility.Hidden;
                    AutomationProperties.SetItemStatus(choices[i], on ? "已选择" : "");
                }
            };
            var columns = new StackPanel[3];
            for (int col = 0; col < 3; col++)
            {
                gallery.ColumnDefinitions.Add(new ColumnDefinition());
                var group = new StackPanel();
                Grid.SetColumn(group, col);
                gallery.Children.Add(group);
                var tag = Label(names[col], 13, Dim, true);
                tag.HorizontalAlignment = HorizontalAlignment.Center;
                tag.Margin = new Thickness(0, 0, 0, 3);
                group.Children.Add(tag);
                columns[col] = group;
            }
            for (int index = 0; index < count; index++)
            {
                int id = index;
                var content = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                content.Children.Add(Portrait(pictures[id], 100, 67));
                var caption = Label(titles[id], 13, Ink, true);
                caption.HorizontalAlignment = HorizontalAlignment.Center;
                caption.Margin = new Thickness(4, 5, 4, 0);
                content.Children.Add(caption);
                var mark = new Border {
                    Background = Fire, CornerRadius = new CornerRadius(10), Width = 20, Height = 20,
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(5), Child = new TextBlock {
                        FontFamily = new FontFamily("Segoe UI Symbol"), Text = "✓", Foreground = White,
                        FontSize = 13, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                    }
                };
                var image = new Grid();
                image.Children.Add(content);
                image.Children.Add(mark);
                var tile = new Border {
                    CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(2), Child = image
                };
                var button = new Button {
                    Height = 113, Margin = new Thickness(4), Cursor = Cursors.Hand,
                    Template = new ControlTemplate(typeof(Button)) {
                        VisualTree = new FrameworkElementFactory(typeof(ContentPresenter))
                    }, Content = tile, ToolTip = titles[id]
                };
                AutomationProperties.SetName(button, (id < 6 ? names[id / 2] : "新伙伴") + "，" + titles[id]);
                button.Click += delegate { pick(id); };
                button.MouseEnter += delegate { if (choice != id) tile.BorderBrush = Fire; };
                button.MouseLeave += delegate { if (choice != id) tile.BorderBrush = Line; };
                tiles[id] = tile;
                marks[id] = mark;
                choices[id] = button;
                if (id < 6) columns[id / 2].Children.Add(button);
                else extras.Children.Add(button);
            }
            pick(choice);
            if (count > 6)
            {
                var newCats = Label("新伙伴   ·   " + (count-6) + " 只", 13, Fire, true);
                newCats.Margin = new Thickness(0, 0, 0, 3);
                newCats.HorizontalAlignment = HorizontalAlignment.Center;
                panel.Children.Add(newCats);
                panel.Children.Add(extras);
                gallery.Margin = new Thickness(-4, 13, -4, 0);
            }
            panel.Children.Add(gallery);
            var line = new DockPanel { Margin = new Thickness(0, 14, 0, 7) };
            var other = ActionButton("换个名字", false, 28);
            other.Padding = new Thickness(10, 0, 10, 0);
            other.FontSize = 12;
            Add(line, other, Dock.Right);
            line.Children.Add(Label("你的昵称", 14, Ink, true));
            panel.Children.Add(line);
            var nicknames = new[] { "下班大王", "咪总", "小鱼干", "煤球", "饭团", "脆皮年糕", "胖橘", "阿花", "皮蛋", "哈气队长" };
            int current = new Random().Next(nicknames.Length);
            var field = Input(panel, "给自己起个名字", string.IsNullOrWhiteSpace(name) ? nicknames[current] : name, 12);
            other.Click += delegate {
                do { current = (current + 1) % nicknames.Length; } while (nicknames[current] == field.Text);
                field.Text = nicknames[current];
                field.Focus();
                field.SelectAll();
            };
            var footer = new DockPanel { Margin = new Thickness(0, 18, 0, 0) };
            var accept = ActionButton(first ? "就选这只" : "保存修改", true);
            Add(footer, accept, Dock.Right);
            var status = Label("", 13, Dim);
            footer.Children.Add(status);
            panel.Children.Add(footer);
            Action refresh = delegate {
                accept.IsEnabled = Clean(field.Text, 12).Length > 0;
                status.Foreground = accept.IsEnabled ? Dim : Fire;
                status.Text = accept.IsEnabled ? "双击聊天，右键互动。" : "昵称请用 1 到 12 个可见字符。";
            };
            field.TextChanged += delegate { refresh(); };
            refresh();
            Bind(window, field, accept, delegate { window.DialogResult = true; });
            if (window.ShowDialog() != true) return false;
            name = Clean(field.Text, 12);
            skin = choice;
            return true;
        }

        public static string Chat(string name, ImageSource picture, bool local=false)
        {
            var panel = new StackPanel();
            var window = Shell("发消息", panel, 530, true);
            panel.Children.Add(Heading(window, name + (local ? "   ·   仅自己可见" : "   ·   发给所有在线的人"), picture));
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var send = ActionButton("发送", true, 44);
            send.Margin = new Thickness(10, 0, 0, 0);
            Add(row, send, Dock.Right);
            var message = Input(row, "说点什么，按 Enter 发送", "", 80);
            panel.Children.Add(row);
            send.IsEnabled = false;
            message.TextChanged += delegate { send.IsEnabled = Clean(message.Text, 80).Length > 0; };
            Bind(window, message, send, delegate { window.DialogResult = true; });
            return window.ShowDialog() == true ? Clean(message.Text, 80) : null;
        }

        public static bool ConfirmUpdate(ReleaseData data, ImageSource cat)
        {
            var panel=new StackPanel();
            var window=Shell("程序更新",panel,452,false);
            panel.Children.Add(Heading(window,"新版已就绪",cat));
            var ver=Label("v"+Installed.VersionText+"   →   v"+data.version+"     ·     已校验",14,Fire,true);
            ver.Margin=new Thickness(0,15,0,10);panel.Children.Add(ver);
            var changes=Label(String.IsNullOrWhiteSpace(data.notes)?"有新的程序版本可用。":data.notes,14,Ink);
            changes.TextWrapping=TextWrapping.Wrap;changes.LineHeight=23;
            var card=new Border{Background=White,Padding=new Thickness(14,11,14,11),
                BorderThickness=new Thickness(1),BorderBrush=Line,CornerRadius=new CornerRadius(12),Child=changes};
            panel.Children.Add(card);
            var detail=Label("重启老吴会短暂离开大厅。昵称和猫咪会保留，重启后自动重连。也可以稍后从右键菜单更新。",13,Dim);
            detail.Margin=new Thickness(0,14,0,19);detail.TextWrapping=TextWrapping.Wrap;detail.LineHeight=21;panel.Children.Add(detail);
            var row=new DockPanel{LastChildFill=false};
            var later=ActionButton("稍后再说",false);var yes=ActionButton("现在重启老吴",true);
            Add(row,later,Dock.Left);Add(row,yes,Dock.Right);panel.Children.Add(row);
            later.Click+=delegate{window.DialogResult=false;};yes.Click+=delegate{window.DialogResult=true;};
            window.Loaded+=delegate{Keyboard.Focus(later);};
            return window.ShowDialog()==true;
        }

        public static string Server(string current)
        {
            var panel = new StackPanel();
            var window = Shell("大厅设置", panel, 514, false);
            panel.Children.Add(Heading(window, "大厅设置"));
            var note = Label("朋友们填同一个地址，保存后立即连接。", 14, Dim);
            note.TextWrapping = TextWrapping.Wrap;
            note.Margin = new Thickness(0, 10, 0, 22);
            panel.Children.Add(note);
            var heading = Label("大厅地址", 14, Ink, true);
            heading.Margin = new Thickness(0, 0, 0, 7);
            panel.Children.Add(heading);
            var field = Input(panel, "https://你的域名 或 wss://你的域名/ws", current, 0);
            var hint = Label("", 13, Dim);
            hint.Margin = new Thickness(0, 8, 0, 18);
            hint.TextWrapping = TextWrapping.Wrap;
            panel.Children.Add(hint);
            var row = new DockPanel { LastChildFill = false };
            var clear = ActionButton("清空地址", false);
            Add(row, clear, Dock.Left);
            var save = ActionButton("保存并连接", true);
            Add(row, save, Dock.Right);
            panel.Children.Add(row);
            clear.Click += delegate { field.Clear(); field.Focus(); };
            Action refresh = delegate {
                string endpoint = Endpoints.Address(field.Text);
                clear.IsEnabled = field.Text.Length > 0;
                save.Content = endpoint == "" ? "离线试玩" : "保存并连接";
                save.IsEnabled = endpoint != null;
                hint.Foreground = endpoint == null ? Fire : Dim;
                hint.Text = endpoint == null ? "请用 https:// 或 wss:// 开头，ws:// 仅限本机。" :
                    endpoint == "" ? "留空可离线试玩，只有你能看到自己的猫。" : "地址会自动补全 /ws，清空后可离线试玩。";
            };
            field.TextChanged += delegate { refresh(); };
            refresh();
            Bind(window, field, save, delegate { window.DialogResult = true; });
            return window.ShowDialog() == true ? Endpoints.Address(field.Text) : null;
        }
    }
}
