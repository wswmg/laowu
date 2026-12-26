using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// The caller authenticates the client binary. Invoke its in-process decoder only;
// never call the game's entry point, read a player profile, or contact the lobby.
internal sealed class Preview
{
    const BindingFlags Static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
    const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    const int Margin = 48, Gutter = 204, Cell = 126, Row = 108, Top = 185;
    const int Width = 2 * Margin + Gutter + 11 * Cell;
    static readonly string[] Poses = {
        "待机", "迈步", "对峙", "喊叫", "拍爪", "炸毛", "鼓腮", "落掌", "换步", "舔爪", "睡觉"
    };
    static readonly Brush Paper = ColorOf(0xFAF6EC), Ink = ColorOf(0x2B2723), Dim = ColorOf(0x6B625A),
        Orange = ColorOf(0xC83D19), Peach = ColorOf(0xFFE3CE), Gold = ColorOf(0xFFD768),
        Mint = ColorOf(0x75DAB5), White = ColorOf(0xFFFFFF), Inside = ColorOf(0xFFFBF6),
        Rule = ColorOf(0xE7DED0), Soft = ColorOf(0xDAD1BE);
    static readonly CultureInfo Zh = CultureInfo.GetCultureInfo("zh-CN");
    static readonly FontFamily Font = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI");
    readonly string[] names, moves, captions;
    readonly double[] durations;
    readonly int[] movePoses;
    readonly BitmapSource[,] frames, original;
    readonly string timing, version;
    readonly int changed;

    static Brush ColorOf(int rgb)
    {
        var b = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        b.Freeze();
        return b;
    }

    static T Field<T>(object source, string name)
    {
        var f = source.GetType().GetField(name, Instance);
        if (f == null) throw new MissingFieldException(source.GetType().FullName, name);
        return (T)f.GetValue(source);
    }

    static string Seconds(double n) { return n.ToString("0.###", CultureInfo.InvariantCulture); }

    static string Range(object bundle, string prefix)
    {
        double min = Field<double>(bundle, prefix + "Min"), max = Field<double>(bundle, prefix + "Max");
        return Seconds(min) + (min == max ? "" : "–" + Seconds(max)) + " 秒";
    }

    bool Replaced(int cat, int pose)
    {
        return cat >= original.GetLength(0) || !Object.ReferenceEquals(original[cat, pose], frames[cat, pose]);
    }

    Preview(string clientPath, string zipPath)
    {
        long bytes = new FileInfo(zipPath).Length;
        if (bytes < 22 || bytes > 24 * 1024 * 1024) throw new InvalidDataException("ZIP 大小超出限制。");
        var client = Assembly.LoadFrom(clientPath);
        version = client.GetName().Version.ToString(3);
        var art = client.GetType("LaoWu.Art", true);
        var live = client.GetType("LaoWu.LiveContent", true);
        art.GetMethod("Load", Static).Invoke(null, null);
        var sheet = art.GetProperty("Frames", Static);
        original = (BitmapSource[,])sheet.GetValue(null, null);
        var update = live.GetMethod("Parse", Static).Invoke(null, new object[] { File.ReadAllBytes(zipPath) });
        live.GetMethod("Apply", Instance).Invoke(update, null);
        frames = (BitmapSource[,])sheet.GetValue(null, null);
        object pack = art.GetField("Current", Static).GetValue(null);
        names = Field<string[]>(pack, "Titles");
        moves = Field<string[]>(pack, "Moves");
        captions = Field<string[]>(pack, "Captions");
        durations = Field<double[]>(pack, "Durations");
        timing = "气泡停留 " + Range(pack, "Chat") + "      闲逛间隔 " + Range(pack, "Wander");
        var poseOf = art.GetMethod("MovePose", Static);
        movePoses = new int[moves.Length];
        for (int i = 0; i < moves.Length; i++)
            movePoses[i] = (int)poseOf.Invoke(null, new object[] { i });
        for (int s = 0; s < names.Length; s++)
            for (int p = 0; p < Poses.Length; p++)
                if (Replaced(s, p)) changed++;
    }

    // Fit text within its own cell without clipping edited names and captions.
    static void Text(DrawingContext dc, string value, double left, double midY, double width,
                     double size, Brush brush, bool bold = false, TextAlignment align = TextAlignment.Left)
    {
        var face = new Typeface(Font, FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal,
                                FontStretches.Normal);
        var label = new FormattedText(value, Zh, FlowDirection.LeftToRight, face, size, brush, 1);
        if (label.Width > width) label.SetFontSize(size * width / label.Width);
        double x = left;
        if (align == TextAlignment.Center) x += (width - label.Width) / 2;
        if (align == TextAlignment.Right) x += width - label.Width;
        dc.DrawText(label, new Point(Math.Round(x), Math.Round(midY - label.Height / 2)));
    }

    static void Image(DrawingContext dc, BitmapSource src, double x, double bottom, int maxW, int maxH)
    {
        double scale = Math.Min((double)maxW / src.PixelWidth, (double)maxH / src.PixelHeight);
        double w = Math.Max(1, Math.Round(src.PixelWidth * scale));
        double h = Math.Max(1, Math.Round(src.PixelHeight * scale));
        dc.DrawImage(src, new Rect(Math.Round(x - w / 2), bottom - h, w, h));
    }

    void Header(DrawingContext dc)
    {
        dc.DrawRectangle(Ink, null, new Rect(0, 0, Width, 120));
        dc.DrawRoundedRectangle(Gold, null, new Rect(Margin, 29, 108, 62), 15, 15);
        Text(dc, "老吴", Margin, 58, 108, 35, Ink, true, TextAlignment.Center);
        Text(dc, "桌宠资源预览", Margin + 130, 58, 310, 38, White, true);
        Text(dc, "客户端 " + version, Margin + 386, 64, 220, 21, Soft);
        string count = names.Length + " 只猫    /    " + frames.Length + " 张图    /    " + moves.Length + " 个动作";
        Text(dc, count, Width - Margin - 650, 42, 650, 23, White, true, TextAlignment.Right);
        Text(dc, timing, Width - Margin - 650, 79, 650, 20, Soft, false, TextAlignment.Right);
        Text(dc, "角色  /  帧编号", Margin + 17, 153, Gutter - 25, 19, Dim, true);
        for (int p = 0; p < Poses.Length; p++)
            Text(dc, p + "  " + Poses[p], Margin + Gutter + p * Cell, 153, Cell, 19, Dim,
                 true, TextAlignment.Center);
    }

    void Sheet(DrawingContext dc)
    {
        var replacement = new Pen(Orange, 2);
        for (int s = 0; s < names.Length; s++)
        {
            int y = Top + s * Row;
            dc.DrawRoundedRectangle(s % 2 == 0 ? White : Inside, null,
                new Rect(Margin, y, Width - 2 * Margin, Row - 5), 15, 15);
            Text(dc, "角色 " + s, Margin + 18, y + 31, Gutter - 28, 17, Orange, true);
            Text(dc, names[s], Margin + 18, y + 67, Gutter - 28, 24, Ink, true);
            dc.DrawRectangle(Rule, null, new Rect(Margin + Gutter, y + 17, 1, Row - 39));
            for (int p = 0; p < Poses.Length; p++)
            {
                int x = Margin + Gutter + Cell * p;
                if (Replaced(s, p))
                    dc.DrawRoundedRectangle(Peach, replacement, new Rect(x + 3, y + 3, Cell - 6, Row - 11), 12, 12);
                Image(dc, frames[s, p], x + Cell / 2, y + 93, Cell - 18, 84);
            }
        }
    }

    void Actions(DrawingContext dc, int top)
    {
        Text(dc, "动作和台词", Margin, top + 38, 330, 28, Ink, true);
        string legend = changed == 0 ? "图片全部来自客户端" : "橙框标出资源包中的 " + changed + " 张图片";
        Text(dc, legend, Width - Margin - 600, top + 39, 600, 19, changed == 0 ? Dim : Orange,
             false, TextAlignment.Right);
        const int block = (Width - 2 * Margin + 18) / 3;
        for (int i = 0; i < moves.Length; i++)
        {
            int x = Margin + i % 3 * block, y = top + 76 + i / 3 * 134;
            int width = block - 18;
            dc.DrawRoundedRectangle(White, null, new Rect(x, y, width, 118), 18, 18);
            Image(dc, frames[i % names.Length, movePoses[i]], x + 64, y + 100, 102, 82);
            Text(dc, i + "  " + moves[i], x + 131, y + 35, width - 245, 22, Ink, true);
            Text(dc, Seconds(durations[i]) + " 秒", x + width - 107, y + 36, 87, 18, Dim,
                 false, TextAlignment.Right);
            double bubble = Math.Min(width - 151, Math.Max(70, 29 + captions[i].Length * 21));
            dc.DrawRoundedRectangle(i == 4 ? Mint : Gold, null, new Rect(x + 131, y + 58, bubble, 42), 14, 14);
            Text(dc, captions[i], x + 142, y + 78, bubble - 22, 20, Ink, true, TextAlignment.Center);
        }
    }

    void Save(string path)
    {
        int top = Top + Row * names.Length;
        int h = top + 76 + 134 * ((moves.Length + 2) / 3) + 24;
        var scene = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(scene, BitmapScalingMode.HighQuality);
        using (var dc = scene.RenderOpen())
        {
            dc.DrawRectangle(Paper, null, new Rect(0, 0, Width, h));
            Header(dc);
            Sheet(dc);
            Actions(dc, top);
        }
        var bitmap = new RenderTargetBitmap(Width, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(scene);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        string dir = Path.GetDirectoryName(path);
        Directory.CreateDirectory(dir);
        string tmp = Path.Combine(dir, ".preview-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) png.Save(f);
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
        Console.WriteLine("预览已生成  {0}  ·  {1} 只猫  ·  {2} 个动作  ·  资源包提供 {3} 张图片", path,
                          names.Length, moves.Length, changed);
    }

    [STAThread]
    public static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args.Length != 3)
        {
            Console.Error.WriteLine("用法  Preview.exe <已核验的客户端 .bin 或 .exe> <资源包 ZIP> <输出 PNG>");
            return 2;
        }
        try
        {
            string client = Path.GetFullPath(args[0]), zip = Path.GetFullPath(args[1]), output = Path.GetFullPath(args[2]);
            if (new Uri(client).IsUnc || new Uri(zip).IsUnc || new Uri(output).IsUnc ||
                !String.Equals(Path.GetExtension(output), ".png", StringComparison.OrdinalIgnoreCase) ||
                output.Equals(zip, StringComparison.OrdinalIgnoreCase) || output.Equals(client, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("请使用本地文件，并指定独立的 .png 输出路径。");
            RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
            new Preview(client, zip).Save(output);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("资源预览失败  " + ex.GetBaseException().Message);
            return 1;
        }
    }
}
