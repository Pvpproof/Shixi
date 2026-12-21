using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Cache;
using System.Threading;

namespace Shixi.Setup
{
    // No sockets, certificates, files or live servers. Every response and every
    // body below is injected into the same path used by the installer.
    internal static class RepairSourceTests
    {
        private const string Prefix = "https://updates.example.invalid:8443/shixi/";
        private const string Name = "ShixiSetup-0.2.3.exe";
        private static readonly Uri Address = new Uri(Prefix + Name);
        private static int assertions;

        private static void Assert(bool test, string label)
        {
            if (!test) throw new Exception("Failed: " + label);
            assertions++;
        }

        private static T Reject<T>(Action run, string label) where T : Exception
        {
            try { run(); }
            catch (T e) { assertions++; return e; }
            throw new Exception("Accepted: " + label);
        }

        private sealed class Body : MemoryStream
        {
            internal int Block = 4096, Reads;
            internal Action OnRead;
            internal Body(byte[] bytes) : base(bytes, false) { }
            public override int Read(byte[] buffer, int offset, int count)
            {
                Reads++;
                if (OnRead != null) OnRead();
                return base.Read(buffer, offset, Math.Min(count, Block));
            }
        }

        private sealed class Origin
        {
            internal long Size, Start, Length;
            internal int Count, Opens;
            internal Uri Url = Address, ResponseUrl = Address;
            internal HttpStatusCode Code = HttpStatusCode.PartialContent;
            internal WebHeaderCollection Headers = new WebHeaderCollection();
            internal HttpWebRequest Request;
            internal CancellationToken Lifetime;
            internal Body Source;
            internal Stream Destination = new MemoryStream();
            internal readonly List<int> Reports = new List<int>();
            internal Action BeforeHeaders;
            internal Action<int> OnProgress;
            internal bool OmitResponse;
            internal int Timeout = 10000;

            internal Origin(long size = 1000, long offset = 96, int count = 37)
            {
                Size = size; Start = offset; Count = count; Length = count;
                Headers["Content-Range"] = String.Format(CultureInfo.InvariantCulture,
                    "bytes {0}-{1}/{2}", offset, offset + count - 1, size);
                Headers["Content-Length"] = count.ToString(CultureInfo.InvariantCulture);
                var data = new byte[count];
                new Random(17).NextBytes(data);
                Source = new Body(data);
            }

            private void Receive(HttpWebRequest request, CancellationToken lifetime, RepairSource.Inspect inspect)
            {
                Assert(Request == null, "no second request");
                Request = request;
                Lifetime = lifetime;
                if (BeforeHeaders != null) BeforeHeaders();
                if (!OmitResponse)
                    inspect(Code, ResponseUrl, Length, Headers, delegate { Opens++; return Source; });
            }

            internal void Run(CancellationToken token)
            {
                RepairSource.FetchFrom(Url, Size, Start, Count, Destination, delegate(int n)
                {
                    Reports.Add(n);
                    if (OnProgress != null) OnProgress(n);
                }, token, Receive, Timeout);
            }
            internal void Run() { Run(CancellationToken.None); }
        }

        private static void CheckSuccess()
        {
            var o = new Origin(206L * 1024 * 1024, 99001, 320123);
            var output = (MemoryStream)o.Destination;
            output.WriteByte(42);
            o.Headers["Content-Encoding"] = "identity";
            o.Run();
            var req = o.Request;
            Assert(req.Method == "GET" && req.RequestUri.AbsoluteUri == Address.AbsoluteUri, "exact GET");
            Assert(req.Headers["Range"] == "bytes=99001-419123", "inclusive range");
            Assert(!req.AllowAutoRedirect && req.Proxy == null && req.CookieContainer == null &&
                !req.UseDefaultCredentials && req.Credentials == null, "no redirect, proxy, cookies or credentials");
            Assert(req.AutomaticDecompression == DecompressionMethods.None && req.Headers["Accept-Encoding"] == "identity",
                "identity only");
            Assert(req.CachePolicy.Level == RequestCacheLevel.NoCacheNoStore &&
                req.Timeout > 0 && req.Timeout <= 60000 && req.ReadWriteTimeout > 0 && req.ReadWriteTimeout <= 60000,
                "bounded uncached request");
            Assert(ServicePointManager.ServerCertificateValidationCallback == null, "platform certificates");
            Assert(output.CanWrite && output.Length == o.Count + 1 && output.ToArray()[0] == 42 &&
                output.ToArray().Skip(1).SequenceEqual(o.Source.ToArray()), "exact bytes at current destination position");
            Assert(o.Opens == 1 && !o.Source.CanRead, "body closed");
            Assert(o.Reports.Count >= 3 && o.Reports.Count < o.Source.Reads &&
                o.Reports.First() == 0 && o.Reports.Last() == o.Count, "throttled progress and terminal count");
            for (int i = 1; i < o.Reports.Count; i++)
                Assert(o.Reports[i] > o.Reports[i - 1], "strictly cumulative progress");

            foreach (long start in new long[] { 0, 999, Int64.MaxValue - 1 })
            {
                var tiny = new Origin(start + 1, start, 1);
                tiny.Run();
                string n = start.ToString(CultureInfo.InvariantCulture);
                Assert(tiny.Request.Headers["Range"] == "bytes=" + n + "-" + n, "one byte, including 64-bit offsets");
                Assert(tiny.Reports.SequenceEqual(new int[] { 0, 1 }), "single byte progress");
            }
        }

        private static void CheckInputs()
        {
            foreach (string raw in new string[] { null, Name, "http://example.org/" + Name, "file:///C:/" + Name,
                "https://localhost/" + Name, "https://127.0.0.1/" + Name, "https://u:p@updates.example.invalid/" + Name,
                Prefix + "../" + Name, Prefix + "%2E%2E/" + Name, Prefix + Name + "?id=1", Prefix + Name + "#here",
                Prefix + "ShixiSetup-00.2.3.exe", Prefix + "ShixiSetup-0.2.3.4.exe",
                Prefix + "ShixiSetup-1.2.3.exe.zip", Prefix + "other.exe" })
            {
                var o = new Origin();
                o.Url = raw == null ? null : new Uri(raw, UriKind.RelativeOrAbsolute);
                try { o.Run(); throw new Exception("Accepted URL: " + raw); }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
                Assert(o.Request == null && o.Reports.Count == 0, "bad URL rejected before request");
            }
            foreach (Action<Origin> mutate in new Action<Origin>[] {
                o => o.Size = 0, o => o.Size = -1, o => o.Start = -1, o => o.Start = o.Size,
                o => o.Count = 0, o => o.Count = -1, o => o.Count = 905,
                o => { o.Size = Int64.MaxValue; o.Start = Int64.MaxValue - 1; o.Count = Int32.MaxValue; },
                o => o.Destination = null, o => o.Destination = new MemoryStream(new byte[1], false) })
            {
                var bad = new Origin();
                mutate(bad);
                Reject<ArgumentException>(bad.Run, "invalid boundaries or destination");
                Assert(bad.Request == null && bad.Reports.Count == 0, "input rejected locally");
            }
        }

        private static void CheckResponses()
        {
            foreach (Action<Origin> mutate in new Action<Origin>[] {
                o => o.Code = HttpStatusCode.OK, o => o.Code = HttpStatusCode.Found,
                o => o.Code = HttpStatusCode.RequestedRangeNotSatisfiable,
                o => o.ResponseUrl = null, o => o.ResponseUrl = new Uri(Prefix + "ShixiSetup-0.2.4.exe"),
                o => o.ResponseUrl = new Uri("https://other.example.invalid/" + Name),
                o => o.Headers.Remove("Content-Range"), o => o.Headers.Remove("Content-Length"),
                o => o.Headers["Content-Range"] = "bytes 95-132/1000",
                o => o.Headers["Content-Range"] = "bytes 96-133/1000",
                o => o.Headers["Content-Range"] = "bytes 96-132/999",
                o => o.Headers["Content-Range"] = "bytes 96-132/*",
                o => o.Headers["Content-Range"] = "bytes 96-132/1000, bytes 96-132/1000",
                o => o.Headers["Content-Length"] = "38",
                o => o.Length = -1, o => o.Length = 36, o => o.Length = 38,
                o => o.Headers["Content-Encoding"] = "gzip",
                o => o.Headers["Content-Encoding"] = "identity, br",
                o => o.Headers["Transfer-Encoding"] = "chunked",
                o => o.Headers["Content-Type"] = "multipart/byteranges; boundary=parts",
                o => o.OmitResponse = true })
            {
                var bad = new Origin();
                mutate(bad);
                Reject<InvalidDataException>(bad.Run, "invalid status, URL or headers");
                Assert(bad.Opens == 0 && bad.Source.Reads == 0 && bad.Destination.Length == 0,
                    "rejected before opening body");
            }
            foreach (int length in new int[] { 0, 36, 38, 1000 })
            {
                var bad = new Origin();
                bad.Source = new Body(new byte[length]) { Block = 3 };
                Reject<InvalidDataException>(bad.Run, "short or oversize body");
                Assert(!bad.Source.CanRead && !bad.Reports.Contains(bad.Count), "no premature completion");
                Assert(bad.Destination.CanWrite && bad.Destination.Length <= bad.Count, "bounded writes");
            }
        }

        private static void CheckCancellation()
        {
            foreach (int at in new int[] { -1, 0, 1, 37 })
            using (var stop = new CancellationTokenSource())
            {
                var o = new Origin();
                o.Source.Block = 1;
                if (at < 0) stop.Cancel();
                o.OnProgress = n => { if (n >= at) stop.Cancel(); };
                var error = Reject<OperationCanceledException>(() => o.Run(stop.Token), "caller canceled");
                Assert(error.CancellationToken == stop.Token, "caller token preserved");
                Assert(at > 0 ? o.Opens == 1 && o.Destination.Length == at : o.Request == null,
                    "no reads after cancellation");
            }
            foreach (bool before in new bool[] { true, false })
            using (var stop = new CancellationTokenSource())
            {
                var o = new Origin();
                Action cancel = delegate
                {
                    stop.Cancel();
                    Assert(o.Lifetime.IsCancellationRequested, "abort signal delivered");
                    if (before) throw new WebException("canceled", WebExceptionStatus.RequestCanceled);
                    throw new IOException("aborted read");
                };
                if (before) o.BeforeHeaders = cancel;
                else o.Source.OnRead = cancel;
                var error = Reject<OperationCanceledException>(() => o.Run(stop.Token), "blocked operation canceled");
                Assert(error.CancellationToken == stop.Token && o.Destination.Length == 0, "canceled operation writes nothing");
            }

            foreach (bool before in new bool[] { true, false })
            {
                var o = new Origin { Timeout = 50 };
                Action wait = delegate
                {
                    Assert(o.Lifetime.WaitHandle.WaitOne(3000), "deadline signals blocked transport");
                    throw new WebException("deadline abort", WebExceptionStatus.RequestCanceled);
                };
                if (before) o.BeforeHeaders = wait;
                else o.Source.OnRead = wait;
                Reject<TimeoutException>(o.Run, "overall deadline");
                Assert(o.Destination.Length == 0 && !o.Reports.Contains(o.Count), "timeout never completes");
            }
            var timeout = new Origin();
            timeout.BeforeHeaders = () => { throw new WebException("headers", WebExceptionStatus.Timeout); };
            Reject<TimeoutException>(timeout.Run, "per-request timeout");
            var failed = new Origin();
            failed.Source.OnRead = () => { throw new IOException("read error"); };
            Reject<IOException>(failed.Run, "non-cancellation error preserved");
        }

        private static int Main()
        {
            try
            {
                RepairSource.ConfigureTransport();
                bool disabled;
                Assert(AppContext.TryGetSwitch("Switch.System.Net.DontEnableSystemDefaultTlsVersions",out disabled)&&!disabled,"standalone TLS defaults");
                Assert(AppContext.TryGetSwitch("Switch.System.Net.DontEnableSchUseStrongCrypto",out disabled)&&!disabled,"strong protocol selection");
                Assert(ServicePointManager.ServerCertificateValidationCallback==null,"standard certificate verification");
                Assert(ServicePointManager.SecurityProtocol==SecurityProtocolType.SystemDefault,"system default TLS");
                CheckSuccess();
                CheckInputs();
                CheckResponses();
                CheckCancellation();
                Console.WriteLine("PASS RepairSource: {0} offline checks", assertions);
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                return 1;
            }
        }
    }
}
