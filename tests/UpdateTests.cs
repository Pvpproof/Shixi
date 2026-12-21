using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

[assembly: System.Reflection.AssemblyProduct("Shixi")]
[assembly: System.Reflection.AssemblyFileVersion("0.10.0.0")]

namespace Shixi
{
    // Uses an in-memory origin. No tests perform a network request or launch a program.
    internal static class UpdateTests
    {
        private const string Base = "https://updates.example.org:8443/windows/";
        private static readonly byte[] Fixture = File.ReadAllBytes(typeof(UpdateTests).Assembly.Location);
        private static int assertions;
        private static string folder;

        private sealed class Origin
        {
            internal byte[] Manifest;
            internal byte[] Package = Fixture;
            internal readonly List<string> Requests = new List<string>();

            internal void Get(Uri uri, int limit, Action<Stream> consume)
            {
                Requests.Add(uri.AbsoluteUri);
                byte[] content = uri.AbsoluteUri == Base + "latest.json" ? Manifest : Package;
                using (var bytes = new MemoryStream(content)) consume(bytes);
            }
        }

        private static void Assert(bool condition, string label)
        {
            if (!condition) throw new Exception("Failed: " + label);
            assertions++;
        }

        private static void Reject(Action run, string label)
        {
            try { run(); }
            catch (InvalidDataException) { assertions++; return; }
            catch (InvalidOperationException) { assertions++; return; }
            throw new Exception("Accepted: " + label);
        }

        private static byte[] Manifest(RSACryptoServiceProvider key, string version,
            int size = -1, string schema = "shixi.windows-x64.1", bool corrupt = false)
        {
            string hash;
            using (var sha = SHA256.Create())
                hash = BitConverter.ToString(sha.ComputeHash(Fixture)).Replace("-", "").ToLowerInvariant();
            var json = new JavaScriptSerializer();
            var data = new { schema = schema, version = version, size = size == -1 ? Fixture.Length : size,
                sha256 = hash, notes = "示例说明，保持离线。\n下行。" };
            byte[] payload = Encoding.UTF8.GetBytes(json.Serialize(data));
            byte[] sig = key.SignData(payload, "SHA256");
            if (corrupt) payload[0] ^= 1;
            return Encoding.UTF8.GetBytes(json.Serialize(new
                { payload = Convert.ToBase64String(payload), signature = Convert.ToBase64String(sig) }));
        }

        private static void CheckOrigin(Origin origin, string publicKey, string expectedVersion)
        {
            var client = new UpdateClient(Base.TrimEnd('/'), publicKey, "0.0.0", origin.Get);
            UpdateOffer offer = client.Check();
            Assert(offer != null && offer.Version == expectedVersion, "version");
            Assert(!String.IsNullOrWhiteSpace(offer.Notes), "notes");
            Assert(origin.Requests.Count == 1 && origin.Requests[0] == Base + "latest.json", "manifest only");
            string file = client.Download(offer, folder);
            string name = "ShixiSetup-" + expectedVersion + ".exe";
            Assert(origin.Requests.Count == 2 && origin.Requests[1] == Base + name, "same HTTPS host and directory");
            Assert(Path.IsPathRooted(file) && Path.GetFileName(file) == name, "download path");
            Assert(Convert.ToBase64String(File.ReadAllBytes(file)) == Convert.ToBase64String(origin.Package), "exact bytes");
            Reject(() => client.Download(offer, folder), "offer reuse");
            File.Delete(file);
            Directory.Delete(Path.GetDirectoryName(file), false);
        }

        private static void Run(RSACryptoServiceProvider key)
        {
            string publicKey = key.ToXmlString(false);
            var request = UpdateClient.CreateRequest(new Uri(Base + "latest.json"));
            Assert(!request.AllowAutoRedirect && request.Method == "GET" && request.Proxy == null, "GET only, direct, no redirect");
            Assert(!request.UseDefaultCredentials && request.Credentials == null && request.CookieContainer == null, "no credentials");
            var src = new Origin();
            foreach (string bad in new string[] {
                null, "", "http://updates.example.org/", "https://localhost:1200/", "https://127.0.0.1/",
                "https://updates.example.org/#section", Base + "?ref=x", "https://user@updates.example.org/",
                Base + "../", "https://test.lan/", "file:///C:/", Base + "%2f"
            })
                Reject(() => new UpdateClient(bad, publicKey, "0.1.0", src.Get).Check(), "invalid origin");
            Reject(() => new UpdateClient(Base, "", "0.1.0", src.Get).Check(), "absent key");
            Assert(src.Requests.Count == 0, "no network on invalid settings");

            src.Manifest = Manifest(key, "0.10.0");
            CheckOrigin(src, publicKey, "0.10.0");
            var client = new UpdateClient(Base, publicKey, "0.9.0", src.Get);
            var offer = client.Check();
            Assert(offer.Notes == "示例说明，保持离线。\n下行。", "UTF-8 notes");
            Reject(() => client.Download(null, folder), "no offer");
            Reject(() => client.Download(new UpdateOffer(offer.Version, offer.Notes, offer.Size, offer.Sha256), folder), "unverified offer");
            src.Package = new byte[Fixture.Length + 1];
            Reject(() => client.Download(offer, folder), "oversized stream");
            src.Package = new byte[Fixture.Length - 1];
            Reject(() => client.Download(offer, folder), "truncated stream");
            src.Package = new byte[Fixture.Length];
            Reject(() => client.Download(offer, folder), "modified installer");
            src.Package = Fixture;
            src.Manifest = Manifest(key, "0.11.0");
            Reject(() => client.Download(client.Check(), folder), "signed metadata and binary versions disagree");
            Assert(Directory.GetFileSystemEntries(folder).Length == 0, "incomplete files removed");
            src.Manifest = Manifest(key, "0.9.0");
            Assert(client.Check() == null, "same version");
            Reject(() => client.Download(offer, folder), "stale offer");
            foreach (byte[] manifest in new[] {
                Manifest(key, "0.8.0"), Manifest(key, "2.0.0-rc"), Manifest(key, "01.2.3"),
                Manifest(key, "1.0.0", 0), Manifest(key, "1.0.0", 268435457),
                Manifest(key, "1.0.0", schema:"other-app"), Manifest(key, "1.0.0", corrupt:true),
                Encoding.UTF8.GetBytes("{}"), new byte[32769]
            })
            {
                src.Manifest = manifest;
                Reject(() => client.Check(), "invalid, incompatible or old manifest");
            }
        }

        public static void Main(string[] args)
        {
            folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "updates-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var options = new CspParameters(24) { Flags = CspProviderFlags.CreateEphemeralKey | CspProviderFlags.NoPrompt };
            using (var key = new RSACryptoServiceProvider(3072, options))
            {
                key.PersistKeyInCsp = false;
                Run(key);
            }
            // Optional independent PowerShell interop fixture: public.xml and a publication for version 0.2.0.
            if (args.Length == 2 || args.Length == 3) {
                var release = args.Length == 3 ? args[2] : "0.2.0";
                CheckOrigin(new Origin {
                    Manifest = File.ReadAllBytes(Path.Combine(args[1], "latest.json")),
                    Package = File.ReadAllBytes(Path.Combine(args[1], "ShixiSetup-" + release + ".exe"))
                }, File.ReadAllText(args[0]), release);
            }
            Directory.Delete(folder, false);
            Console.WriteLine("PASS update protocol ({0} assertions)", assertions);
        }
    }
}
