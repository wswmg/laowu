using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Reflection;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace LaoWu
{
    internal sealed class ReleaseData
    {
        public int schema { get; set; }
        public string version { get; set; }
        public string notes { get; set; }
        public Artifact code { get; set; }
        public int contentVersion { get; set; }
        public Artifact pack { get; set; }
    }

    internal sealed class Artifact
    {
        public string file { get; set; }
        public int bytes { get; set; }
        public string sha256 { get; set; }
    }

    internal static class Feed
    {
        internal static readonly bool Enabled = Endpoints.Origin != "" &&
            Assembly.GetExecutingAssembly().GetManifestResourceInfo("releasePublicKey") != null;
        private const int MaxEnvelope = 128 * 1024;
        private const int MaxFile = 24 * 1024 * 1024;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly Lazy<HttpClient> Client = new Lazy<HttpClient>(CreateClient);

        private static InvalidDataException Invalid()
        {
            return new InvalidDataException("更新清单格式或文件信息有误。");
        }

        // Read JSON scalar types without coercing quoted numbers, booleans or fractions.
        private static IDictionary<string, object> Parse(byte[] data, int count)
        {
            if (data == null || data.Length == 0 || data.Length > MaxEnvelope) throw Invalid();
            int start = data.Length >= 3 && data[0] == 0xef && data[1] == 0xbb && data[2] == 0xbf ? 3 : 0;
            var json = new JavaScriptSerializer { MaxJsonLength = MaxEnvelope, RecursionLimit = 8 };
            var result = json.DeserializeObject(Utf8.GetString(data, start, data.Length - start))
                as IDictionary<string, object>;
            if (result == null || result.Count != count) throw Invalid();
            return result;
        }

        private static T Get<T>(IDictionary<string, object> obj, string key)
        {
            object v;
            if (!obj.TryGetValue(key, out v) || !(v is T)) throw Invalid();
            return (T)v;
        }

        private static byte[] Decode(string text)
        {
            byte[] bytes = Convert.FromBase64String(text);
            if (bytes.Length == 0 || Convert.ToBase64String(bytes) != text) throw Invalid();
            return bytes;
        }

        internal static ReleaseData Verify(byte[] envelope)
        {
            var outer = Parse(envelope, 2);
            byte[] payload = Decode(Get<string>(outer, "payload"));
            byte[] signature = Decode(Get<string>(outer, "signature"));
            if (signature.Length != 384) throw Invalid();

            // The only trust anchor is the public key compiled into this executable.
            // Authenticate the original bytes, including whitespace, before parsing them.
            var options = new CspParameters(24) {
                Flags = CspProviderFlags.CreateEphemeralKey | CspProviderFlags.NoPrompt
            };
            using (var key = new RSACryptoServiceProvider(options))
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("releasePublicKey"))
            {
                if (stream == null) throw new InvalidDataException("缺少内置更新公钥。");
                using (var reader = new StreamReader(stream, Utf8))
                    key.FromXmlString(reader.ReadToEnd());
                if (!key.PublicOnly || key.KeySize != 3072 ||
                    !key.VerifyData(payload, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                    throw new InvalidDataException("更新清单签名验证失败。");
            }

            var p = Parse(payload, 6);
            var release = new ReleaseData {
                schema = Get<int>(p, "schema"),
                version = Get<string>(p, "version"),
                notes = Get<string>(p, "notes"),
                code = ReadArtifact(p, "code", true),
                contentVersion = Get<int>(p, "contentVersion"),
                pack = ReadArtifact(p, "pack", false)
            };
            Version version;
            if (release.schema != 1 || release.contentVersion < 1 ||
                !Version.TryParse(release.version, out version) || version.Build < 0 ||
                version.Revision >= 0 || version.ToString(3) != release.version) throw Invalid();
            return release;
        }

        private static Artifact ReadArtifact(IDictionary<string, object> parent, string field, bool app)
        {
            var obj = Get<IDictionary<string, object>>(parent, field);
            if (obj.Count != 3) throw Invalid();
            var item = new Artifact {
                file = Get<string>(obj, "file"), bytes = Get<int>(obj, "bytes"),
                sha256 = Get<string>(obj, "sha256")
            };
            if (Validate(item) != app) throw Invalid();
            return item;
        }

        // Derive the complete basename from the digest. Never resolve a manifest URL.
        private static bool Validate(Artifact item)
        {
            if (item == null || item.bytes < 1 || item.bytes > MaxFile ||
                item.sha256 == null || item.sha256.Length != 64) throw Invalid();
            foreach (char c in item.sha256)
                if (!(c >= '0' && c <= '9') && !(c >= 'a' && c <= 'f')) throw Invalid();
            if (item.file == "app-" + item.sha256 + ".bin") return true;
            if (item.file == "pack-" + item.sha256 + ".zip") return false;
            throw Invalid();
        }

        internal static void Check(byte[] bytes, Artifact item)
        {
            Validate(item);
            if (bytes == null || bytes.Length != item.bytes)
                throw new InvalidDataException("更新文件大小不符。");
            using (var sha = SHA256.Create())
            {
                string hash = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
                if (hash != item.sha256) throw new InvalidDataException("更新文件校验失败。");
            }
        }

        private static HttpClient CreateClient()
        {
            var handler = new HttpClientHandler {
                AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.None,
                UseCookies = false, UseDefaultCredentials = false, Credentials = null,
                DefaultProxyCredentials = null, PreAuthenticate = false,
                SslProtocols = SslProtocols.Tls12, MaxResponseHeadersLength = 32
            };
            handler.ServerCertificateCustomValidationCallback =
                (request, certificate, chain, errors) => certificate != null && errors == SslPolicyErrors.None;
            return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        }

        internal static Task<byte[]> Manifest(CancellationToken token)
        {
            return Fetch(null, token);
        }

        internal static async Task<byte[]> Download(Artifact item, CancellationToken token)
        {
            if (item == null) throw Invalid();
            // Snapshot mutable caller data once. The URL, length and digest stay paired.
            var copy = new Artifact { file = item.file, bytes = item.bytes, sha256 = item.sha256 };
            Validate(copy);
            byte[] bytes = await Fetch(copy, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            Check(bytes, copy);
            token.ThrowIfCancellationRequested();
            return bytes;
        }

        private static async Task<byte[]> Fetch(Artifact item, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return await Request(Client.Value, item, token).ConfigureAwait(false);
        }

        private static async Task<byte[]> Request(HttpClient client, Artifact item, CancellationToken token)
        {
            if (item != null) Validate(item);
            if (!Enabled) throw new InvalidOperationException("尚未配置签名更新。");
            string path = item == null ? "release.json" : item.file;
            for (int attempt = 0; ; attempt++)
            {
                token.ThrowIfCancellationRequested();
                // Change only the fixed origin on transport failures. Neither
                // redirects nor signed metadata can nominate another host.
                var uri = new Uri((attempt % 2 == 0 || Endpoints.Mirror == "" ? Endpoints.Origin : Endpoints.Mirror) + path);
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
                using (var request = new HttpRequestMessage(HttpMethod.Get, uri))
                {
                    deadline.CancelAfter(8000);
                    request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("identity"));
                    if (item == null)
                    {
                        request.Headers.CacheControl = new CacheControlHeaderValue {
                            NoCache = true, NoStore = true, MaxAge = TimeSpan.Zero
                        };
                        request.Headers.Pragma.Add(new NameValueHeaderValue("no-cache"));
                    }
                    try
                    {
                        using (var response = await client.SendAsync(request,
                            HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false))
                        {
                            deadline.CancelAfter(item == null ? 12000 : 90000);
                            int status = (int)response.StatusCode;
                            if (status == 403 || status == 404 || status == 408 || status == 429 ||
                                status == 451 || (status >= 500 && status < 600))
                                throw new HttpRequestException("更新服务暂时不可用，HTTP " + status);
                            if (status != 200 || response.Content == null)
                                throw new InvalidDataException("更新请求失败，HTTP " + status);
                            // Framework can leave a body read pending after the HTTP headers arrive.
                            using (deadline.Token.Register(response.Dispose))
                            {
                                byte[] bytes = await Read(response.Content, item, deadline.Token).ConfigureAwait(false);
                                deadline.Token.ThrowIfCancellationRequested();
                                return bytes;
                            }
                        }
                    }
                    catch (Exception e)
                    {
                        token.ThrowIfCancellationRequested();
                        if (e is InvalidDataException) throw;
                        if (!deadline.IsCancellationRequested &&
                            !(e is HttpRequestException || e is IOException || e is WebException ||
                              e is OperationCanceledException)) throw;
                        if (attempt >= 2)
                        {
                            if (deadline.IsCancellationRequested)
                                throw new TimeoutException("更新下载超时。", e);
                            throw;
                        }
                    }
                }
                await Task.Delay(500 << attempt, token).ConfigureAwait(false);
            }
        }

        private static async Task<byte[]> Read(HttpContent content, Artifact item, CancellationToken token)
        {
            int limit = item == null ? MaxEnvelope : item.bytes;
            long? advertised = content.Headers.ContentLength;
            if (content.Headers.ContentEncoding.Count != 0 || advertised > limit ||
                (advertised.HasValue && item != null && advertised.Value != limit)) throw Invalid();
            byte[] bytes = new byte[limit];
            int used = 0;
            using (Stream stream = await content.ReadAsStreamAsync().ConfigureAwait(false))
            {
                while (used < limit)
                {
                    token.ThrowIfCancellationRequested();
                    int n = await stream.ReadAsync(bytes, used, Math.Min(65536, limit - used), token)
                        .ConfigureAwait(false);
                    if (n == 0) break;
                    used += n;
                }
                // Unknown-length responses must end exactly at or before the hard limit.
                if (used == limit &&
                    await stream.ReadAsync(new byte[1], 0, 1, token).ConfigureAwait(false) != 0) throw Invalid();
            }
            if (used == 0 || (item != null && used != limit) ||
                (advertised.HasValue && used != advertised.Value)) throw Invalid();
            if (used != limit) Array.Resize(ref bytes, used);
            return bytes;
        }
    }
}
