using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;

namespace Shixi.Setup
{
    // Reads exactly one range of an installer. The caller owns the destination
    // and must discard the staged bytes on any error or failed digest check.
    internal static class RepairSource
    {
        private const int TotalMilliseconds = 15 * 60 * 1000;
        private const string Filename = @"\AShixiSetup-(?:0|[1-9][0-9]{0,4})(?:\.(?:0|[1-9][0-9]{0,4})){2}\.exe\z";

        // The response body is opened lazily. Even a well-formed 200 response
        // must be rejected at its headers, never treated as a complete download.
        internal delegate void Inspect(HttpStatusCode status, Uri address, long length,
            WebHeaderCollection headers, Func<Stream> open);
        internal delegate void Receive(HttpWebRequest request, CancellationToken lifetime, Inspect inspect);

        internal static void ConfigureTransport()
        {
            // Standalone setup has no sidecar .config. Set the Framework
            // compatibility switches before first touching ServicePointManager.
            AppContext.SetSwitch("Switch.System.Net.DontEnableSchUseStrongCrypto", false);
            AppContext.SetSwitch("Switch.System.Net.DontEnableSystemDefaultTlsVersions", false);
            ServicePointManager.SecurityProtocol = SecurityProtocolType.SystemDefault;
            if (ServicePointManager.ServerCertificateValidationCallback != null)
                throw new InvalidOperationException("无法使用系统证书验证。");
        }

        internal static void Fetch(Uri url, long packageSize, long offset, int count,
            Stream destination, Action<int> progress, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            ConfigureTransport();
            FetchFrom(url, packageSize, offset, count, destination, progress, token, Get, TotalMilliseconds);
        }

        private static void ValidateUrl(Uri url)
        {
            if (url == null || !url.IsAbsoluteUri || url.Scheme != Uri.UriSchemeHttps)
                throw new ArgumentException("需要 HTTPS 安装包地址。", "url");
            string raw = url.OriginalString;
            int slash = raw.LastIndexOf('/');
            if (slash < 0 || raw != raw.Trim() || !Regex.IsMatch(raw.Substring(slash + 1), Filename))
                throw new ArgumentException("安装包文件名或地址无效。", "url");
            // Validate the original text too: Uri normalization can hide dot segments.
            Uri origin = UpdateClient.ValidateBaseUrl(raw.Substring(0, slash + 1));
            if (new Uri(origin, raw.Substring(slash + 1)).AbsoluteUri != url.AbsoluteUri)
                throw new ArgumentException("安装包地址与更新目录不符。", "url");
        }

        private static void Get(HttpWebRequest request, CancellationToken lifetime, Inspect inspect)
        {
            using (lifetime.Register(request.Abort))
            using (var response = (HttpWebResponse)request.GetResponse())
            {
                try
                {
                    inspect(response.StatusCode, response.ResponseUri, response.ContentLength,
                        response.Headers, response.GetResponseStream);
                }
                catch
                {
                    // Do not let Close try to drain a full installer on rejection.
                    request.Abort();
                    throw;
                }
            }
        }

        private static void CheckResponse(HttpStatusCode status, Uri actual, long length,
            WebHeaderCollection headers, Uri expected, string contentRange, int count)
        {
            if (status != HttpStatusCode.PartialContent || actual == null || !actual.IsAbsoluteUri ||
                actual.AbsoluteUri != expected.AbsoluteUri)
                throw new InvalidDataException("更新服务器未直接返回请求的文件分段。");
            if (headers == null || headers[HttpResponseHeader.ContentRange] != contentRange ||
                length != count || headers[HttpResponseHeader.ContentLength] != count.ToString(CultureInfo.InvariantCulture))
                throw new InvalidDataException("安装包分段的位置或大小不符。");
            string encoding = headers[HttpResponseHeader.ContentEncoding];
            string type = headers[HttpResponseHeader.ContentType];
            if ((!String.IsNullOrEmpty(encoding) && !String.Equals(encoding, "identity", StringComparison.OrdinalIgnoreCase)) ||
                headers[HttpResponseHeader.TransferEncoding] != null ||
                (type != null && type.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("不支持压缩或多段传输的修复数据。");
        }

        // Offline tests supply a response through the same validation and copy path.
        internal static void FetchFrom(Uri url, long packageSize, long offset, int count, Stream destination,
            Action<int> progress, CancellationToken token, Receive receive, int timeoutMilliseconds)
        {
            token.ThrowIfCancellationRequested();
            ValidateUrl(url);
            if (packageSize <= 0) throw new ArgumentOutOfRangeException("packageSize");
            if (offset < 0 || offset >= packageSize) throw new ArgumentOutOfRangeException("offset");
            if (count <= 0 || count > packageSize - offset) throw new ArgumentOutOfRangeException("count");
            if (destination == null || !destination.CanWrite) throw new ArgumentException("需要可写入的目标流。", "destination");
            if (timeoutMilliseconds <= 0) throw new ArgumentOutOfRangeException("timeoutMilliseconds");

            long end = offset + count - 1;
            string contentRange = String.Format(CultureInfo.InvariantCulture, "bytes {0}-{1}/{2}", offset, end, packageSize);
            var request = UpdateClient.CreateRequest(url);
            request.AddRange(offset, end);
            request.Headers[HttpRequestHeader.AcceptEncoding] = "identity";
            request.Timeout = 20000;
            request.ReadWriteTimeout = 30000;

            using (var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                var clock = Stopwatch.StartNew();
                lifetime.CancelAfter(timeoutMilliseconds);
                Action check = delegate
                {
                    token.ThrowIfCancellationRequested();
                    if (lifetime.IsCancellationRequested || clock.ElapsedMilliseconds >= timeoutMilliseconds)
                        throw new TimeoutException("下载修复数据超时，请稍后重试。");
                };
                bool complete = false;
                try
                {
                    if (progress != null) progress(0);
                    check();
                    receive(request, lifetime.Token, delegate(HttpStatusCode status, Uri actual, long length,
                        WebHeaderCollection headers, Func<Stream> open)
                    {
                        check();
                        CheckResponse(status, actual, length, headers, url, contentRange, count);
                        using (Stream source = open())
                        {
                            byte[] buffer = new byte[Math.Min(count, 65536)];
                            int done = 0;
                            long last = -100;
                            while (done < count)
                            {
                                check();
                                int need = Math.Min(buffer.Length, count - done);
                                int n = source.Read(buffer, 0, need);
                                check();
                                if (n <= 0 || n > need) throw new InvalidDataException("安装包分段数据不完整。");
                                destination.Write(buffer, 0, n);
                                done += n;
                                check();
                                if (progress != null && done < count && clock.ElapsedMilliseconds - last >= 100)
                                {
                                    last = clock.ElapsedMilliseconds;
                                    progress(done);
                                }
                            }
                            // Do not announce completion until exact EOF has been confirmed.
                            if (source.Read(buffer, 0, 1) != 0) throw new InvalidDataException("安装包分段超出预期大小。");
                            complete = true;
                        }
                    });
                    check();
                    if (!complete) throw new InvalidDataException("未收到安装包分段。");
                    if (progress != null) progress(count);
                    check();
                }
                catch (WebException ex)
                {
                    if (ex.Response != null) ex.Response.Close();
                    check();
                    if (ex.Status == WebExceptionStatus.Timeout)
                        throw new TimeoutException("连接更新服务器超时。", ex);
                    throw new InvalidOperationException("无法下载修复数据，请检查网络连接和 HTTPS 地址。", ex);
                }
                catch
                {
                    // Abort may surface as IOException or ObjectDisposedException.
                    check();
                    throw;
                }
            }
        }
    }
}
