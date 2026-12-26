using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Fields = System.Collections.Generic.IDictionary<string, object>;

namespace LaoWu
{
    // Data only. Nothing in a pack is executed, extracted to disk or resolved as a URI.
    internal sealed class LiveContent
    {
        const int MaxArchive = 24 * 1024 * 1024, MaxUnpacked = 32 * 1024 * 1024;
        const int MaxConfig = 16 * 1024, MaxPng = 1280 * 1024, MaxPixels = 16000000;
        static readonly Regex PathRule = new Regex(@"\Aframes/([0-9]|1[01])-([0-9]|10)\.png\z");
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        readonly Art.Bundle pack;

        LiveContent(Art.Bundle complete) { pack = complete; }
        internal void Apply() { Art.Current = pack; }

        static void Check(bool ok, string context)
        {
            if (!ok) throw new InvalidDataException("猫咪资源包无效：" + context);
        }

        internal static LiveContent Parse(byte[] zip)
        {
            Check(Art.Embedded != null, "内置角色未就绪");
            Check(zip != null && zip.Length >= 22 && zip.Length <= MaxArchive, "文件大小");
            var checksums = DirectoryChecks(zip);
            using (var input = new MemoryStream(zip, false))
            using (var archive = new ZipArchive(input, ZipArchiveMode.Read, false, Utf8))
            {
                Check(archive.Entries.Count == checksums.Count, "文件数量");
                var config = archive.GetEntry("config.json");
                Check(config != null, "缺少 config.json");
                var candidate = Settings(Read(config, checksums));
                Array.Copy(Art.Embedded.Frames, candidate.Frames, Art.Embedded.Frames.Length);
                int pixels = 0;
                foreach (var entry in archive.Entries)
                {
                    if (entry == config) continue;
                    Match match = PathRule.Match(entry.FullName);
                    Check(match.Success, "帧文件名");
                    int skin = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                    int pose = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
                    Check(skin < candidate.Titles.Length, "图片对应的猫咪未定义");
                    candidate.Frames[skin, pose] = Picture(Read(entry, checksums), ref pixels);
                }
                for (int i = 0; i < candidate.Titles.Length; ++i)
                {
                    for (int p = 0; p < 11; ++p)
                        Check(candidate.Frames[i, p] != null, "缺少 frames/" + i + "-" + p + ".png");
                    candidate.Icons[i] = candidate.Frames[i, 0];
                }
                return new LiveContent(candidate);
            }
        }

        // Limit metadata before ZipArchive builds its entry list. Only ordinary single-disk
        // ZIP32 packs are produced by the release tool. Local and central names must match.
        static Dictionary<string, uint> DirectoryChecks(byte[] zip)
        {
            int end = zip.Length - 22;
            int count = BitConverter.ToUInt16(zip, end + 10);
            int pos = BitConverter.ToInt32(zip, end + 16);
            Check(BitConverter.ToUInt32(zip, end) == 0x06054b50 &&
                BitConverter.ToUInt32(zip, end + 4) == 0 && BitConverter.ToUInt16(zip, end + 8) == count &&
                BitConverter.ToUInt16(zip, end + 20) == 0 && count >= 1 && count <= 133 &&
                pos >= 0 && pos < end && BitConverter.ToUInt32(zip, end + 12) == end - pos, "ZIP 目录");
            var result = new Dictionary<string, uint>(StringComparer.Ordinal);
            long total = 0;
            for (int i = 0; i < count; ++i)
            {
                Check(pos <= end - 46 && BitConverter.ToUInt32(zip, pos) == 0x02014b50, "ZIP 条目");
                int len = BitConverter.ToUInt16(zip, pos + 28);
                int start = BitConverter.ToInt32(zip, pos + 42);
                int flags = BitConverter.ToUInt16(zip, pos + 8);
                int method = BitConverter.ToUInt16(zip, pos + 10);
                Check(len > 0 && len <= 16 && pos + 46 + len <= end &&
                    start >= 0 && start + (long)len + 30 <= pos && BitConverter.ToUInt32(zip, start) == 0x04034b50 &&
                    (flags & ~0x080e) == 0 && (method == 8 || method == 0) &&
                    BitConverter.ToUInt16(zip, start + 6) == flags && BitConverter.ToUInt16(zip, start + 8) == method &&
                    BitConverter.ToUInt16(zip, start + 26) == len, "ZIP 文件头");
                string path = Encoding.ASCII.GetString(zip, pos + 46, len);
                Check((path == "config.json" || PathRule.IsMatch(path)) &&
                    path == Encoding.ASCII.GetString(zip, start + 30, len) && !result.ContainsKey(path), "文件名或重复文件");
                uint size = BitConverter.ToUInt32(zip, pos + 24);
                total += size;
                Check(size > 0 && size <= (path == "config.json" ? MaxConfig : MaxPng) &&
                    total <= MaxUnpacked, "解压大小");
                result.Add(path, BitConverter.ToUInt32(zip, pos + 16));
                pos += 46 + len + BitConverter.ToUInt16(zip, pos + 30) + BitConverter.ToUInt16(zip, pos + 32);
            }
            Check(pos == end, "ZIP 目录长度");
            return result;
        }

        static byte[] Read(ZipArchiveEntry entry, Dictionary<string, uint> checksums)
        {
            byte[] bytes = new byte[(int)entry.Length];
            using (Stream stream = entry.Open())
            {
                int offset = 0;
                while (offset < bytes.Length)
                {
                    int n = stream.Read(bytes, offset, bytes.Length - offset);
                    Check(n > 0, "文件截断");
                    offset += n;
                }
                Check(stream.ReadByte() == -1, "文件长度不符");
            }
            Check(Crc(bytes, 0, bytes.Length) == checksums[entry.FullName], "文件损坏");
            return bytes;
        }

        static readonly uint[] Table = CrcTable();
        static uint[] CrcTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < table.Length; ++i)
            {
                uint r = i;
                for (int b = 0; b < 8; ++b) r = (r >> 1) ^ ((r & 1) != 0 ? 0xedb88320u : 0);
                table[i] = r;
            }
            return table;
        }

        static uint Crc(byte[] data, int offset, int size)
        {
            uint crc = uint.MaxValue;
            for (int i = offset; i < offset + size; ++i)
                crc = Table[(crc ^ data[i]) & 255] ^ (crc >> 8);
            return ~crc;
        }

        static uint BigEndian(byte[] data, int p)
        {
            return (uint)(data[p] << 24 | data[p + 1] << 16 | data[p + 2] << 8 | data[p + 3]);
        }

        static BitmapSource Picture(byte[] data, ref int pixels)
        {
            Check(data.Length >= 57 && BigEndian(data, 0) == 0x89504e47 && BigEndian(data, 4) == 0x0d0a1a0a &&
                BigEndian(data, 8) == 13 && BigEndian(data, 12) == 0x49484452, "PNG 文件头");
            int w = (int)BigEndian(data, 16), h = (int)BigEndian(data, 20);
            Check(w >= 16 && w <= 512 && h >= 16 && h <= 512 &&
                data[24] == 8 && data[25] == 6 && data[26] == 0 && data[27] == 0 && data[28] == 0,
                "需使用宽高 16～512 的 8 位 RGBA 非交错 PNG");
            pixels += w * h;
            Check(pixels <= MaxPixels, "图片总像素");
            // Reject animation, embedded text, profiles and arbitrary payloads before WIC.
            bool hasData = false, done = false;
            int chunks = 0;
            for (int p = 8; p < data.Length; )
            {
                Check(p <= data.Length - 12 && ++chunks <= 512, "PNG 数据块");
                int n = (int)BigEndian(data, p);
                Check(n >= 0 && n <= data.Length - p - 12 &&
                    Crc(data, p + 4, n + 4) == BigEndian(data, p + 8 + n), "PNG 校验");
                string kind = Encoding.ASCII.GetString(data, p + 4, 4);
                if (kind == "IDAT") hasData = true;
                else if (kind == "IEND") {
                    Check(n == 0 && p + 12 == data.Length && hasData, "PNG 结束标记");
                    done = true;
                }
                else Check(!hasData && ((kind == "IHDR" && p == 8) || (kind == "sRGB" && n == 1) ||
                    (kind == "gAMA" && n == 4) || (kind == "pHYs" && n == 9) || (kind == "cHRM" && n == 32) ||
                    (kind == "bKGD" && n == 6) || (kind == "sBIT" && n == 4)), "不支持的 PNG 元数据");
                p += n + 12;
            }
            Check(done, "PNG 数据不完整");
            var raster = new byte[w * h * 4];
            using (var stream = new MemoryStream(data, false))
            {
                var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                Check(decoder.Frames.Count == 1 && decoder.Frames[0].PixelWidth == w &&
                    decoder.Frames[0].PixelHeight == h, "PNG 解码尺寸");
                var image = new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Pbgra32, null, 0);
                image.CopyPixels(raster, w * 4, 0);
            }
            int visible = 0;
            for (int a = 3; a < raster.Length; a += 4) if (raster[a] >= 80) ++visible;
            Check(visible >= 8, "猫咪图片为空");
            // Detach pixels from the decoder, its stream and the worker's dispatcher.
            var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, raster, w * 4);
            bitmap.Freeze();
            return bitmap;
        }

        static Fields Object(object value, params string[] names)
        {
            var dict = value as Fields;
            Check(dict != null && dict.Count == names.Length, "配置字段数量");
            foreach (var key in names) Check(dict.ContainsKey(key), "缺少 " + key);
            return dict;
        }

        static object[] List(object value, int min, int max)
        {
            var items = value as object[];
            Check(items != null && items.Length >= min && items.Length <= max, "列表长度");
            return items;
        }

        static string Label(object value, int max)
        {
            string s = value as string;
            Check(!String.IsNullOrWhiteSpace(s) && s.Length <= max && s == s.Trim() &&
                !Regex.IsMatch(s, @"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}<>/\\:]"), "昵称、动作名或台词");
            Utf8.GetByteCount(s);
            return s;
        }

        static double Number(object value, double min, double max)
        {
            Check(value is int || value is decimal || value is double, "数字类型");
            double n = Convert.ToDouble(value, CultureInfo.InvariantCulture);
            Check(n >= min && n <= max, "时间范围");
            return n;
        }

        static Art.Bundle Settings(byte[] data)
        {
            string json = Utf8.GetString(data).TrimStart('\ufeff');
            var reader = new JavaScriptSerializer { MaxJsonLength = MaxConfig, RecursionLimit = 7 };
            var fields = Object(reader.DeserializeObject(json), "titles", "moves", "chat", "wander");
            object[] titles = List(fields["titles"], 6, 12), moves = List(fields["moves"], 6, 12);
            // Older signed packs name only the six original cats.
            var names=(string[])Art.Embedded.Titles.Clone();
            if(names.Length<titles.Length)Array.Resize(ref names,titles.Length);
            var settings = new Art.Bundle(names, new string[moves.Length], new string[moves.Length]);
            for (int i = 0; i < titles.Length; ++i) settings.Titles[i] = Label(titles[i], 10);
            for (int i = 0; i < moves.Length; ++i)
            {
                var move = i < 6 ? Object(moves[i], "title", "caption")
                    : Object(moves[i], "title", "caption", "poses", "duration");
                settings.Moves[i] = Label(move["title"], 12);
                settings.Captions[i] = Label(move["caption"], 16);
                if (i < 6) continue;
                var poses = List(move["poses"], 1, 24);
                settings.Durations[i] = Number(move["duration"], Math.Max(.5, poses.Length * .06), 5);
                settings.Sequences[i] = new int[poses.Length];
                for (int p = 0; p < poses.Length; ++p)
                {
                    Check(poses[p] is int && (int)poses[p] >= 0 && (int)poses[p] <= 10, "动作帧编号");
                    settings.Sequences[i][p] = (int)poses[p];
                }
            }
            var chat = Object(fields["chat"], "base", "perChar", "min", "max");
            settings.ChatMin = Number(chat["min"], 2, 20);
            settings.ChatMax = Number(chat["max"], settings.ChatMin, 30);
            settings.ChatBase = Number(chat["base"], 0, settings.ChatMax);
            settings.ChatPerChar = Number(chat["perChar"], 0, .5);
            var wander = Object(fields["wander"], "min", "max");
            settings.WanderMin = Number(wander["min"], 2, 60);
            settings.WanderMax = Number(wander["max"], settings.WanderMin, 120);
            // The schema disallows colons in all scalar strings. An extra separator
            // would indicate a duplicate property silently overwritten by the serializer.
            int separators = 0;
            foreach (char c in json) if (c == ':') ++separators;
            Check(separators == 4 + 4 + 2 + 12 + (moves.Length - 6) * 4, "重复配置项");
            return settings;
        }
    }
}
