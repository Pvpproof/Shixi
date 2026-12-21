using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Threading;
using System.Net.Cache;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Shixi
{
    internal sealed class UpdateOffer
    {
        public readonly string Version;
        public readonly string Notes;
        internal readonly int Size;
        internal readonly string Sha256;
        internal string Filename { get { return "ShixiSetup-" + Version + ".exe"; } }

        internal UpdateOffer(string version, string notes, int size, string sha256)
        {
            Version = version;
            Notes = notes;
            Size = size;
            Sha256 = sha256;
        }
    }

    // The transport only receives fixed file names under an explicit HTTPS directory.
    // No task, database, device identifier, current version or account enters a request.
    internal sealed class UpdateClient
    {
        private const int ManifestLimit = 32 * 1024;
        private const int PackageLimit = 256 * 1024 * 1024;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly string baseUrl;
        private readonly string publicKeyXml;
        private readonly string currentVersion;
        private readonly Action<Uri, int, Action<Stream>> receive;
        private UpdateOffer latest;

        internal UpdateClient(string baseUrl, string publicKeyXml, string currentVersion)
            : this(baseUrl, publicKeyXml, currentVersion, null) { }

        // Test seam for exercising the signed protocol without a live network.
        internal UpdateClient(string baseUrl, string publicKeyXml, string currentVersion,
            Action<Uri, int, Action<Stream>> receive)
        {
            this.baseUrl = baseUrl;
            this.publicKeyXml = publicKeyXml;
            this.currentVersion = currentVersion;
            this.receive = receive;
        }

        internal static Uri ValidateBaseUrl(string value)
        {
            string s = (value ?? "").Trim();
            if (s.Length == 0) throw new InvalidOperationException("请先填写更新服务器的 HTTPS 目录地址。");
            Uri uri;
            if (s.Length > 512 ||
                !Regex.IsMatch(s, @"\Ahttps://[A-Za-z0-9.-]+(?::[0-9]{1,5})?(?:/[A-Za-z0-9._~/-]*)?\z",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
                Regex.IsMatch(s, @"/\.{1,2}(?:/|\z)") ||
                !Uri.TryCreate(s.EndsWith("/") ? s : s + "/", UriKind.Absolute, out uri) ||
                uri.HostNameType != UriHostNameType.Dns || uri.IsLoopback || uri.Port <= 0 ||
                uri.Host.IndexOf('.') <= 0 || uri.Host.EndsWith(".") ||
                Regex.IsMatch(uri.Host, @"\.(?:local|localhost|internal|lan|home)\z", RegexOptions.IgnoreCase))
                throw new InvalidOperationException("请填写公开的 HTTPS 域名和目录，不能包含账号、参数或片段。");
            return uri;
        }

        private static Version ParseVersion(string v)
        {
            if (v == null || !Regex.IsMatch(v, @"\A(?:0|[1-9][0-9]{0,4})(?:\.(?:0|[1-9][0-9]{0,4})){2}\z"))
                throw new InvalidDataException("版本号应由三组数字组成。");
            return new Version(v);
        }

        internal static HttpWebRequest CreateRequest(Uri address)
        {
            HttpWebRequest request = WebRequest.CreateHttp(address);
            request.Method = "GET";
            request.AllowAutoRedirect = false;
            request.AutomaticDecompression = DecompressionMethods.None;
            request.UseDefaultCredentials = false;
            request.Credentials = null;
            request.CookieContainer = null;
            request.Proxy = null;
            request.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
            request.Timeout = 15000;
            request.ReadWriteTimeout = 20000;
            return request;
        }

        private static void Get(Uri address, int limit, Action<Stream> consume, CancellationToken token)
        {
            try
            {
                var request = CreateRequest(address);
                // Abort pending headers as well as blocked response reads.
                using (token.Register(request.Abort))
                using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                {
                    if (response.StatusCode != HttpStatusCode.OK || response.ResponseUri != address)
                        throw new InvalidDataException("更新服务器未直接返回文件，已拒绝重定向或异常响应。");
                    if (response.ContentLength > limit || response.ContentLength == 0)
                        throw new InvalidDataException("更新文件大小异常，已取消下载。");
                    using (Stream source = response.GetResponseStream()) consume(source);
                }
            }
            catch (WebException e)
            {
                if (e.Response != null) e.Response.Close();
                token.ThrowIfCancellationRequested();
                throw new InvalidOperationException("更新服务器连接失败，请检查 HTTPS 地址、证书和网络。", e);
            }
        }

        // Bound the actual byte stream even when the server omits Content-Length.
        private void Fetch(string name, int limit, Stream output, CancellationToken token, Action<int> progress)
        {
            token.ThrowIfCancellationRequested();
            Uri address = new Uri(ValidateBaseUrl(baseUrl), name);
            Stopwatch clock = Stopwatch.StartNew();
            Action<Stream> consume = delegate(Stream source)
            {
                byte[] buffer = new byte[65536];
                int size = 0;
                long last = -100;
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    if (clock.Elapsed.TotalSeconds > (name == "latest.json" ? 30 : 600))
                        throw new InvalidOperationException("下载超时，请稍后重试。");
                    int n = source.Read(buffer, 0, Math.Min(buffer.Length, limit - size + 1));
                    token.ThrowIfCancellationRequested();
                    if (n == 0) return;
                    size += n;
                    if (size > limit) throw new InvalidDataException("返回内容超过预期大小，已取消下载。");
                    output.Write(buffer, 0, n);
                    if (progress != null && (size == limit || clock.ElapsedMilliseconds - last >= 100))
                    {
                        last = clock.ElapsedMilliseconds;
                        progress(size);
                    }
                }
            };
            if (receive == null) Get(address, limit, consume, token);
            else receive(address, limit, consume);
        }

        private RSACryptoServiceProvider TrustedKey()
        {
            if (String.IsNullOrWhiteSpace(publicKeyXml))
                throw new InvalidOperationException("当前安装包没有内置更新公钥，请联系维护者。");
            CspParameters options = new CspParameters(24);
            options.Flags = CspProviderFlags.CreateEphemeralKey | CspProviderFlags.NoPrompt;
            RSACryptoServiceProvider rsa = new RSACryptoServiceProvider(options);
            try
            {
                rsa.PersistKeyInCsp = false;
                rsa.FromXmlString(publicKeyXml);
                if (!rsa.PublicOnly || rsa.KeySize != 3072) throw new CryptographicException();
                return rsa;
            }
            catch (Exception e)
            {
                rsa.Dispose();
                throw new InvalidOperationException("内置更新公钥无效，请联系维护者。", e);
            }
        }

        private static UpdateOffer Verify(byte[] manifest, RSACryptoServiceProvider rsa)
        {
            // Restrict the unsigned envelope to the two Base64 strings emitted by PublishUpdate.
            // Parse release metadata only after authenticating its exact UTF-8 bytes.
            Match fields = Regex.Match(Utf8.GetString(manifest),
                @"\A\s*\{\s*""payload""\s*:\s*""([A-Za-z0-9+/]+={0,2})""\s*,\s*""signature""\s*:\s*""([A-Za-z0-9+/]+={0,2})""\s*\}\s*\z");
            if (!fields.Success) throw new InvalidDataException("服务器返回的更新清单格式无效。");
            byte[] payload = Convert.FromBase64String(fields.Groups[1].Value);
            byte[] signature = Convert.FromBase64String(fields.Groups[2].Value);
            if (signature.Length != 384 || !rsa.VerifyData(payload, "SHA256", signature))
                throw new InvalidDataException("更新清单的数字签名未通过验证。");

            JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = ManifestLimit, RecursionLimit = 4 };
            var data = json.DeserializeObject(Utf8.GetString(payload)) as Dictionary<string, object>;
            if (data == null || data.Count != 5 || data["schema"] as string != "shixi.windows-x64.1" || !(data["size"] is int))
                throw new InvalidDataException("更新清单与该应用不兼容。");
            string hash = data["sha256"] as string;
            string notes = data["notes"] as string;
            int size = (int)data["size"];
            if (size < 2 || size > PackageLimit || hash == null || !Regex.IsMatch(hash, @"\A[0-9a-f]{64}\z") ||
                notes == null || notes.Length > 2000 || Regex.IsMatch(notes, @"[\x00-\x08\x0B\x0C\x0E-\x1F]"))
                throw new InvalidDataException("更新清单中的大小、摘要或说明无效。");
            return new UpdateOffer(data["version"] as string, notes, size, hash);
        }

        internal UpdateOffer Check()
        {
            latest = null;
            Version installed = ParseVersion(currentVersion);
            ValidateBaseUrl(baseUrl);
            try
            {
                using (var rsa = TrustedKey())
                using (var input = new MemoryStream())
                {
                    Fetch("latest.json", ManifestLimit, input, CancellationToken.None, null);
                    UpdateOffer offer = Verify(input.ToArray(), rsa);
                    Version version = ParseVersion(offer.Version);
                    if (version < installed) throw new InvalidDataException("服务器上的版本低于当前版本，已拒绝降级。");
                    if (version > installed) latest = offer;
                    return latest;
                }
            }
            catch (InvalidDataException) { throw; }
            catch (InvalidOperationException) { throw; }
            catch (Exception e) { throw new InvalidOperationException("无法读取或验证更新清单。", e); }
        }

        // Call only after the user has accepted the offer from Check on this instance.
        internal string Download(UpdateOffer offer, string targetDir)
        {
            return Download(offer, targetDir, CancellationToken.None, null);
        }

        internal string Download(UpdateOffer offer, string targetDir, CancellationToken token, Action<int> progress)
        {
            if (offer == null || !Object.ReferenceEquals(offer, latest))
                throw new InvalidOperationException("更新信息已失效，请先重新检查。");
            token.ThrowIfCancellationRequested();
            string folder = null;
            string part = null;
            bool complete = false;
            try
            {
                // A private per-download directory avoids reusing an existing exe or sidecar file.
                folder = Path.Combine(Path.GetFullPath(targetDir), Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                string file = Path.Combine(folder, offer.Filename);
                part = file + ".part";
                using (var to = new FileStream(part, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    if (progress != null) progress(0);
                    Fetch(offer.Filename, offer.Size, to, token, progress);
                    token.ThrowIfCancellationRequested();
                    if (to.Length != offer.Size) throw new InvalidDataException("安装包未下载完整，请重试。");
                    to.Flush(true);
                    to.Position = 0;
                    using (SHA256 sha = SHA256.Create())
                    {
                        string actual = BitConverter.ToString(sha.ComputeHash(to)).Replace("-", "").ToLowerInvariant();
                        token.ThrowIfCancellationRequested();
                        if (actual != offer.Sha256) throw new InvalidDataException("安装包校验失败，已拒绝安装。");
                    }
                    to.Position = 0;
                    if (to.ReadByte() != 77 || to.ReadByte() != 90) throw new InvalidDataException("安装包格式无效。");
                }
                var info = FileVersionInfo.GetVersionInfo(part);
                if (info.ProductName != "Shixi" || info.FileVersion != offer.Version + ".0")
                    throw new InvalidDataException("安装包的产品或版本与清单不符。");
                token.ThrowIfCancellationRequested();
                File.Move(part, file);
                complete = true;
                latest = null;
                return file;
            }
            catch (InvalidDataException) { throw; }
            catch (OperationCanceledException) { throw; }
            catch (Exception e)
            {
                token.ThrowIfCancellationRequested();
                if (e is InvalidOperationException) throw;
                throw new InvalidOperationException("下载失败，请检查网络和磁盘空间。", e);
            }
            finally
            {
                if (!complete)
                {
                    try { if (part != null) File.Delete(part); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    try { if (folder != null) Directory.Delete(folder, false); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }
        }
    }
}
