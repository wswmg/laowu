using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace LaoWu
{
    internal static class Connectivity
    {
        private static readonly string[] Labels = { "域名解析 · DNS", "大厅服务 · HTTPS", "实时连接 · WebSocket" };
        private const string Pass = "通过", Timeout = "超时", Tls = "安全连接失败",
            DnsError = "解析失败", ProxyError = "网络认证失败", Wrong = "服务不匹配",
            Full = "大厅已满", Unavailable = "服务暂不可用", NoPong = "握手成功，心跳失败";

        // Only locally authored strings reach the dialog or the clipboard.
        internal sealed class Report
        {
            internal readonly string[] Rows = { "未检测", "未检测", "未检测" };
            internal string Advice;
            internal string CopyText()
            {
                var text = new StringBuilder("老吴 · 大厅连接检测");
                for (int i = 0; i < Rows.Length; ++i)
                    text.AppendLine().Append(Labels[i]).Append("　").Append(Rows[i]);
                return text.AppendLine().Append(Advice).ToString();
            }
        }

        private static string Suggest(string[] rows)
        {
            if (rows[2] == Pass)
            {
                if (rows[1] != Pass) return "实时连接正常，但服务标识未确认。请和朋友核对大厅地址。";
                if (rows[0] != Pass) return "本机解析未通过，但当前网络能连上大厅。可以先返回大厅重连。";
                return "大厅服务和实时连接正常。若仍未上线，请点“立即重连”，再确认和朋友使用同一大厅。";
            }
            if (rows[2] == Full) return "大厅当前没有空位。请等其他玩家离开后再连接。";
            if (rows[2] == Tls || rows[1] == Tls)
                return "请先检查 Windows 日期、时间和时区，完成系统更新后重试。不要关闭证书验证。";
            if (rows[2] == ProxyError || rows[1] == ProxyError)
                return "当前网络需要认证。请先在浏览器完成联网登录，或联系网络管理员。";
            if (rows[1] == Wrong) return "服务没有返回老吴大厅标识。请在大厅设置里核对地址。";
            if (rows[0] != Pass && rows[1] != Pass)
                return "请核对大厅地址，确认电脑能正常上网。可换手机热点重试，判断是否与当前网络有关。";
            if (rows[2] == Unavailable || rows[1] == Unavailable)
                return "大厅服务暂时不可用。请稍后重试，或请朋友检测同一个大厅。";
            if (rows[1] == Pass)
                return "网页服务正常，实时连接未通过。可换手机热点测试，或请管理员确认允许老吴发起加密 WebSocket 出站连接。";
            return "请核对大厅地址，检查防火墙是否允许老吴出站。也可换手机热点测试。";
        }

        private static string Reason(Exception e)
        {
            for (; e != null; e = e.InnerException)
            {
                if (e is AuthenticationException) return Tls;
                var web = e as WebException;
                if (web != null)
                {
                    if (web.Status == WebExceptionStatus.TrustFailure ||
                        web.Status == WebExceptionStatus.SecureChannelFailure) return Tls;
                    if (web.Status == WebExceptionStatus.Timeout) return Timeout;
                    if (web.Status == WebExceptionStatus.NameResolutionFailure ||
                        web.Status == WebExceptionStatus.ProxyNameResolutionFailure) return DnsError;
                    using (var reply = web.Response as HttpWebResponse)
                    {
                        if (reply == null) continue;
                        int code = (int)reply.StatusCode;
                        if (code == 407 || code == 511) return ProxyError;
                        if (code == 404) return Wrong;
                        if (code >= 500 || code == 429) return Unavailable;
                        return "请求未获准";
                    }
                }
                var socket = e as SocketException;
                if (socket != null)
                {
                    if (socket.SocketErrorCode == SocketError.HostNotFound ||
                        socket.SocketErrorCode == SocketError.NoData) return DnsError;
                    if (socket.SocketErrorCode == SocketError.TimedOut) return Timeout;
                }
            }
            return "无法连接";
        }

        private static bool Valid(string current, out Uri uri)
        {
            uri = null;
            if (String.IsNullOrWhiteSpace(current)) return false;
            string s = current.Trim();
            return s.IndexOfAny(new[] { '@', '?', '#', '\\', '%' }) < 0 &&
                Uri.TryCreate(s, UriKind.Absolute, out uri) && uri.IsWellFormedOriginalString() &&
                uri.Scheme == "wss" && uri.Port > 0 && uri.AbsolutePath == "/ws" &&
                s.IndexOf('/', 6) == s.Length - 3 &&
                (uri.HostNameType == UriHostNameType.Dns || uri.HostNameType == UriHostNameType.IPv4 ||
                    uri.HostNameType == UriHostNameType.IPv6);
        }

        private static async Task<string> Resolve(Uri uri, CancellationToken token)
        {
            // Framework DNS has no cancellation token. Stop awaiting it on timeout or close.
            var lookup = Dns.GetHostAddressesAsync(uri.DnsSafeHost).ContinueWith(t =>
                t.Exception == null && !t.IsCanceled && t.Result.Length != 0 ? Pass : DnsError,
                TaskScheduler.Default);
            if (await Task.WhenAny(lookup, Task.Delay(4500, token)).ConfigureAwait(false) != lookup)
                return Timeout;
            return await lookup.ConfigureAwait(false);
        }

        private static string Field(byte[] bytes, int count, string name)
        {
            try
            {
                var parser = new JavaScriptSerializer { MaxJsonLength = 4096, RecursionLimit = 6 };
                var obj = parser.DeserializeObject(new UTF8Encoding(false, true).GetString(bytes, 0, count))
                    as IDictionary<string, object>;
                object field;
                if (obj != null && obj.TryGetValue(name, out field)) return field as string;
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return null;
        }

        private static async Task<string> Health(Uri uri, CancellationToken token)
        {
            var request = WebRequest.CreateHttp(new Uri("https://" + uri.Authority + "/health"));
            request.Proxy = WebRequest.DefaultWebProxy;
            request.AllowAutoRedirect = false;
            request.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            request.KeepAlive = false;
            request.Timeout = request.ReadWriteTimeout = 8500;
            using (token.Register(request.Abort))
            using (var reply = (HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false))
            {
                if (reply.StatusCode != HttpStatusCode.OK || reply.ContentLength > 4096) return Wrong;
                using (var stream = reply.GetResponseStream())
                {
                    byte[] bytes = new byte[4097];
                    int used = 0;
                    while (used < bytes.Length)
                    {
                        int n = await stream.ReadAsync(bytes, used, bytes.Length - used, token).ConfigureAwait(false);
                        if (n == 0) break;
                        used += n;
                    }
                    return used <= 4096 && Field(bytes, used, "service") == "laowu" ? Pass : Wrong;
                }
            }
        }

        private static async Task<string> Heartbeat(Uri uri, CancellationToken token, Action connected)
        {
            using (var ws = new ClientWebSocket())
            using (token.Register(ws.Abort))
            {
                await ws.ConnectAsync(uri, token).ConfigureAwait(false);
                connected();
                // The worker answers this exact ping without joining or broadcasting a roster.
                byte[] ping = Encoding.UTF8.GetBytes("{\"type\":\"ping\"}");
                await ws.SendAsync(new ArraySegment<byte>(ping), WebSocketMessageType.Text,
                    true, token).ConfigureAwait(false);
                byte[] bytes = new byte[1024];
                int used = 0;
                while (used < bytes.Length)
                {
                    var r = await ws.ReceiveAsync(new ArraySegment<byte>(bytes, used, bytes.Length - used),
                        token).ConfigureAwait(false);
                    if (r.MessageType == WebSocketMessageType.Close)
                        return (int?)r.CloseStatus == 4003 ? Full : NoPong;
                    if (r.MessageType != WebSocketMessageType.Text) return NoPong;
                    used += r.Count;
                    if (!r.EndOfMessage) continue;
                    string kind = Field(bytes, used, "type");
                    if (kind == "error" && Field(bytes, used, "message") == "大厅已满，请稍后再试") return Full;
                    if (kind != "pong") return NoPong;
                    await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", token).ConfigureAwait(false);
                    return Pass;
                }
                return NoPong;
            }
        }

        internal static async Task<Report> Probe(string current, Action<int, string> update, CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            var report = new Report();
            Uri uri;
            if (!Valid(current, out uri))
            {
                report.Advice = String.IsNullOrWhiteSpace(current)
                    ? "当前是离线试玩。请在大厅设置中选择在线大厅后再检测。"
                    : "当前地址不适用于加密连接检测。请在大厅设置中核对地址或返回默认大厅。";
                return report;
            }
            if ((int)ServicePointManager.SecurityProtocol != 0)
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            // A proxy can resolve the host even if local DNS fails. Test each layer separately.
            for (int i = 0; i < 3; ++i)
            {
                stop.ThrowIfCancellationRequested();
                update(i, "检测中…");
                bool connected = false;
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    deadline.CancelAfter(i == 0 ? 5000 : i == 1 ? 8500 : 12000);
                    try
                    {
                        if (i == 0) report.Rows[i] = await Resolve(uri, deadline.Token).ConfigureAwait(false);
                        if (i == 1) report.Rows[i] = await Health(uri, deadline.Token).ConfigureAwait(false);
                        if (i == 2) report.Rows[i] = await Heartbeat(uri, deadline.Token,
                            delegate { connected = true; update(2, "已握手，等待心跳…"); }).ConfigureAwait(false);
                    }
                    catch (Exception e)
                    {
                        stop.ThrowIfCancellationRequested();
                        report.Rows[i] = connected ? NoPong : deadline.IsCancellationRequested ? Timeout : Reason(e);
                    }
                }
                stop.ThrowIfCancellationRequested();
                update(i, report.Rows[i]);
            }
            report.Advice = Suggest(report.Rows);
            return report;
        }

        private static SolidColorBrush Paint(int c)
        {
            var b = new SolidColorBrush(Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c));
            b.Freeze();
            return b;
        }

        private static TextBlock Label(string text, double size, int color, bool bold)
        {
            return new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size,
                Foreground = Paint(color), VerticalAlignment = VerticalAlignment.Center,
                FontWeight = bold ? FontWeights.Bold : FontWeights.Normal };
        }

        private static Button ButtonFor(string text, bool primary)
        {
            var fill = Paint(primary ? 0xC9411D : 0xF5ECDE);
            var b = new Button { Content = text, FontWeight = FontWeights.Bold, Height = 38,
                Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand,
                Foreground = primary ? Brushes.White : Paint(0x25211E), Background = fill };
            var shape = new FrameworkElementFactory(typeof(Border));
            shape.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            shape.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
            shape.SetValue(Border.PaddingProperty, new Thickness(16, 0, 16, 0));
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            shape.AppendChild(content);
            b.Template = new ControlTemplate(typeof(Button)) { VisualTree = shape };
            b.MouseEnter += delegate { b.Background = Paint(primary ? 0x25211E : 0xE4DBCD); };
            b.MouseLeave += delegate { b.Background = fill; };
            b.IsEnabledChanged += delegate { b.Opacity = b.IsEnabled ? 1 : 0.5; };
            return b;
        }

        public static void Show(string current)
        {
            Rect area = SystemParameters.WorkArea;
            var window = new Window {
                Title = "老吴 · 大厅连接检测", WindowStyle = WindowStyle.None, AllowsTransparency = true,
                Background = Brushes.Transparent, Topmost = true, UseLayoutRounding = true,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.NoResize,
                Width = Math.Min(516, area.Width), MaxHeight = Math.Max(180, area.Height - 8),
                FontFamily = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI"),
                FontSize = 14, SizeToContent = SizeToContent.Height
            };
            var panel = new StackPanel();
            window.Content = new Border {
                Background = Paint(0xFFF9EE), BorderBrush = Paint(0xE4DBCD), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(20), Padding = new Thickness(24, 20, 24, 24),
                Margin = new Thickness(14, 12, 14, 16),
                Effect = new DropShadowEffect { ShadowDepth = 3, Direction = 270, BlurRadius = 14, Opacity = .25 },
                Child = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = panel }
            };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent };
            head.Children.Add(new Border { CornerRadius = new CornerRadius(8), Background = Paint(0xFFE5CD),
                Padding = new Thickness(9, 4, 9, 4), Margin = new Thickness(0, 0, 10, 0), Child = Label("老吴",14,0xC9411D,true) });
            head.Children.Add(Label("大厅连接检测", 21, 0x25211E, true));
            head.MouseLeftButtonDown += delegate { window.DragMove(); };
            panel.Children.Add(head);
            var hint = Label("只检测当前大厅，不加入房间，也不发送聊天消息。", 13, 0x72685D, false);
            hint.Margin = new Thickness(0, 10, 0, 16);
            panel.Children.Add(hint);
            var list = new StackPanel();
            panel.Children.Add(new Border { Background = Brushes.White, BorderBrush = Paint(0xE4DBCD),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 6, 14, 6), Child = list });
            var result = new TextBlock[3];
            for (int i = 0; i < 3; ++i)
            {
                var row = new DockPanel { MinHeight = 37 };
                row.Children.Add(Label(Labels[i], 14, 0x25211E, true));
                result[i] = Label("等待", 13, 0x72685D, false);
                result[i].TextAlignment = TextAlignment.Right;
                row.Children.Add(result[i]);
                list.Children.Add(row);
                if (i < 2) list.Children.Add(new Border { Height = 1, Background = Paint(0xF5ECDE) });
            }
            var advice = Label("", 14, 0x403831, false);
            advice.Margin = new Thickness(0, 12, 0, 14);
            advice.MinHeight = 66;
            advice.LineHeight = 22;
            panel.Children.Add(advice);
            var controls = new WrapPanel();
            var copy = ButtonFor("复制脱敏结果", true);
            var again = ButtonFor("重新检测", false);
            var close = ButtonFor("关闭", false);
            controls.Children.Add(copy); controls.Children.Add(again); controls.Children.Add(close);
            panel.Children.Add(controls);
            close.IsCancel = true;
            close.Click += delegate { window.Close(); };

            var stop = new CancellationTokenSource();
            Report final = null;
            bool closed = false;
            Action<int, string> display = (i, s) => {
                result[i].Text = s;
                result[i].Foreground = Paint(s == Pass ? 0x28744C :
                    (s == "等待" || s == "未检测" || s.EndsWith("…")) ? 0x72685D : 0xC9411D);
            };
            Action run = async delegate {
                copy.IsEnabled = again.IsEnabled = false;
                copy.Content = "复制脱敏结果";
                for (int i = 0; i < 3; ++i) display(i, "等待");
                advice.Text = "正在检查连接，通常只需几秒。关闭窗口可取消检测。";
                try
                {
                    final = await Task.Run(() => Probe(current, (i, s) =>
                        window.Dispatcher.BeginInvoke(new Action(delegate { if (!closed) display(i, s); })),
                        stop.Token));
                    if (closed) return;
                    for (int i = 0; i < 3; ++i) display(i, final.Rows[i]);
                    advice.Text = final.Advice;
                    copy.IsEnabled = true;
                }
                catch (OperationCanceledException) { }
                catch (Exception)
                {
                    if (!closed) advice.Text = "检测未完成。请稍后重试，或检查 Windows 系统更新。";
                }
                finally { if (!closed) again.IsEnabled = true; }
            };
            copy.Click += delegate {
                try { Clipboard.SetText(final.CopyText()); copy.Content = "已复制"; }
                catch (Exception) { copy.Content = "复制失败，请重试"; }
            };
            again.Click += delegate { run(); };
            window.ContentRendered += delegate { run(); };
            window.Closed += delegate {
                closed = true;
                // Abort potentially blocking Framework socket operations off the dispatcher.
                Task.Run(() => stop.Cancel());
            };
            window.ShowDialog();
        }
    }
}
