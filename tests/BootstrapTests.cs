// Offline bootstrap security tests. Fixture .exe files contain inert text and are never run.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using StreamForge;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

internal static class BootstrapTests
{
    private static int assertions;
    private static string root;
    private static readonly Dictionary<string, byte[]> Payloads = new Dictionary<string, byte[]> {
        { "yt-dlp.exe", Encoding.UTF8.GetBytes("inert yt-dlp fixture") },
        { "ffmpeg.exe", Encoding.UTF8.GetBytes("inert FFmpeg fixture") },
        { "ffprobe.exe", Encoding.UTF8.GetBytes("inert FFprobe fixture") },
        { "deno.exe", Encoding.UTF8.GetBytes("inert Deno fixture") }
    };

    private static int Main(string[] args)
    {
        try
        {
            bool live = args.Length > 0 && args[0] == "--live";
            string[] paths = live ? args.Skip(1).ToArray() : args;
            string parent = paths.Length == 0 ? Path.Combine(Path.GetTempPath(), "StreamForge-BootstrapTests") : Path.GetFullPath(paths[0]);
            root = Path.Combine(parent, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            Environment.SetEnvironmentVariable("STREAMFORGE_DATA_DIR", Path.Combine(root, "profile"));
            if (live)
            {
                using (CancellationTokenSource cts = new CancellationTokenSource(TimeSpan.FromMinutes(8)))
                {
                    string tools = Bundle.EnsureToolsAsync(new InlineProgress(), cts.Token).GetAwaiter().GetResult();
                    Bundle.DependencyManifest manifest;
                    using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("StreamForge.dependencies.json"))
                    using (StreamReader reader = new StreamReader(stream))
                        manifest = new JavaScriptSerializer().Deserialize<Bundle.DependencyManifest>(reader.ReadToEnd());
                    Check(Bundle.VerifyFiles(tools, RuntimeFiles(manifest), cts.Token), "Live upstream download verifies all four pinned runtime hashes");
                    Check(File.Exists(Path.Combine(tools, "THIRD-PARTY-NOTICES.txt")), "Live setup preserves embedded third-party attribution");
                    Check(!Directory.GetDirectories(Path.GetDirectoryName(tools)).Any(path => path.Contains(".preparing-")), "Live setup leaves no incomplete staging directory");
                    Console.WriteLine("PASS: live first-run acquisition. Tools were downloaded and verified, never executed. Cache: " + tools);
                }
                return 0;
            }
            EmbeddedManifest();
            ManifestValidation();
            InstallAndVerify();
            RejectHashFailures();
            RejectMissingAndDuplicateEntries();
            NoOverwriteAndCancellation();
            AtomicCache();
            DownloadRetries();
            Console.WriteLine("PASS: " + assertions + " offline bootstrap assertions. Evidence: " + root);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine("FAIL: " + ex); return 1; }
    }

    private static void EmbeddedManifest()
    {
        using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("StreamForge.dependencies.json"))
        {
            Check(stream != null, "Public dependency manifest is embedded");
            Bundle.DependencyManifest manifest;
            using (StreamReader reader = new StreamReader(stream)) manifest = new JavaScriptSerializer().Deserialize<Bundle.DependencyManifest>(reader.ReadToEnd());
            Bundle.ValidateDependencyManifest(manifest);
            Check(manifest.assets.Count == 3 && manifest.assets.Sum(asset => asset.files.Count) == 4, "Published manifest pins three assets and four tool files");
        }
    }

    private static void ManifestValidation()
    {
        Bundle.ValidateDependencyManifest(FixtureManifest());
        Check(true, "Valid fixture manifest is accepted");
        Bundle.DependencyManifest bad = FixtureManifest(); bad.assets[0].url = "http://github.com/example/tool.exe";
        Reject(delegate { Bundle.ValidateDependencyManifest(bad); }, "Unencrypted asset URL rejected");
        bad = FixtureManifest(); bad.assets[0].url = "https://github.com.attacker.invalid/tool.exe";
        Reject(delegate { Bundle.ValidateDependencyManifest(bad); }, "Lookalike publisher hostname rejected");
        bad = FixtureManifest(); bad.assets[0].url = "https://user:password@github.com/tool.exe";
        Reject(delegate { Bundle.ValidateDependencyManifest(bad); }, "Download credentials rejected");
        bad = FixtureManifest(); bad.assets[0].sha256 = "missing hash";
        Reject(delegate { Bundle.ValidateDependencyManifest(bad); }, "Unpinned archive rejected");
        bad = FixtureManifest(); bad.assets[1].files[0].sha256 = "";
        Reject(delegate { Bundle.ValidateDependencyManifest(bad); }, "Unpinned runtime file rejected");
        bad = FixtureManifest(); bad.assets[2].files[0].path = "../deno.exe";
        Reject(delegate { Bundle.ValidateDependencyManifest(bad); }, "Runtime traversal path rejected");
        bad = FixtureManifest(); bad.assets[1].files[0].archivePath = "../ffmpeg.exe";
        Reject(delegate { Bundle.ValidateDependencyManifest(bad); }, "Archive traversal path rejected");
        bad = FixtureManifest(); bad.assets[1].files[1].path = "ffmpeg.exe";
        Reject(delegate { Bundle.ValidateDependencyManifest(bad); }, "Duplicate runtime destination rejected");
        bad = FixtureManifest(); bad.assets[2].files[0].path = "unexpected.exe";
        Reject(delegate { Bundle.ValidateDependencyManifest(bad); }, "Unexpected executable rejected");
        bad = FixtureManifest(); bad.bundleId = "../escape";
        Reject(delegate { Bundle.ValidateDependencyManifest(bad); }, "Cache identifier traversal rejected");
    }

    private static void InstallAndVerify()
    {
        string directory = MakeDirectory("install");
        Bundle.DependencyManifest manifest = FixtureManifest();
        foreach (Bundle.DependencyAsset asset in manifest.assets)
        {
            string file = WriteAsset(asset, "valid-" + asset.name, true, false, false);
            Bundle.InstallDownloadedAsset(file, asset, directory, CancellationToken.None);
        }
        Check(Bundle.VerifyFiles(directory, RuntimeFiles(manifest), CancellationToken.None), "All four installed tools pass their individual SHA256 checks");
        Check(Directory.GetFiles(directory).Length == 4, "Only the four named executable entries are extracted");
        Check(!File.Exists(Path.Combine(root, "escape.txt")) && !File.Exists(Path.Combine(directory, "ignored.exe")), "Unrequested and traversal ZIP entries are ignored");
        foreach (KeyValuePair<string, byte[]> payload in Payloads)
            Check(File.ReadAllBytes(Path.Combine(directory, payload.Key)).SequenceEqual(payload.Value), payload.Key + " bytes preserved exactly");
        File.AppendAllText(Path.Combine(directory, "ffmpeg.exe"), "tamper");
        Check(!Bundle.VerifyFiles(directory, RuntimeFiles(manifest), CancellationToken.None), "Tampered cache is rejected and can be repaired");
    }

    private static void RejectHashFailures()
    {
        Bundle.DependencyAsset asset = FixtureManifest().assets[1];
        string file = WriteAsset(asset, "bad-archive", false, false, false);
        asset.sha256 = new string('0', 64);
        string directory = MakeDirectory("bad-archive-stage");
        Reject(delegate { Bundle.InstallDownloadedAsset(file, asset, directory, CancellationToken.None); }, "Archive SHA mismatch rejected before extraction");
        Check(Directory.GetFiles(directory).Length == 0, "Unverified archive writes no runtime files");
        asset = FixtureManifest().assets[1];
        file = WriteAsset(asset, "bad-runtime", false, false, false);
        asset.files[0].sha256 = new string('0', 64);
        directory = MakeDirectory("bad-runtime-stage");
        Reject(delegate { Bundle.InstallDownloadedAsset(file, asset, directory, CancellationToken.None); }, "Extracted-file SHA mismatch rejected");
        Check(!Bundle.VerifyFiles(directory, RuntimeFiles(FixtureManifest()), CancellationToken.None), "Failed extracted file is never accepted as a completed engine");
    }

    private static void RejectMissingAndDuplicateEntries()
    {
        Bundle.DependencyAsset asset = FixtureManifest().assets[1];
        string file = WriteAsset(asset, "missing-entry", false, true, false);
        string directory = MakeDirectory("missing-entry-stage");
        Reject(delegate { Bundle.InstallDownloadedAsset(file, asset, directory, CancellationToken.None); }, "Missing required ZIP entry rejected");
        asset = FixtureManifest().assets[1];
        file = WriteAsset(asset, "duplicate-entry", false, false, true);
        directory = MakeDirectory("duplicate-entry-stage");
        Reject(delegate { Bundle.InstallDownloadedAsset(file, asset, directory, CancellationToken.None); }, "Duplicate required ZIP entry rejected");
    }

    private static void NoOverwriteAndCancellation()
    {
        Bundle.DependencyAsset asset = FixtureManifest().assets[0];
        string file = WriteAsset(asset, "no-overwrite", false, false, false);
        string directory = MakeDirectory("no-overwrite-stage");
        string existing = Path.Combine(directory, "yt-dlp.exe");
        byte[] original = Encoding.UTF8.GetBytes("existing file must remain");
        File.WriteAllBytes(existing, original);
        bool refused = false;
        try { Bundle.InstallDownloadedAsset(file, asset, directory, CancellationToken.None); } catch (IOException) { refused = true; }
        Check(refused && File.ReadAllBytes(existing).SequenceEqual(original), "Asset installation never overwrites an existing file");
        directory = MakeDirectory("cancelled-stage");
        using (CancellationTokenSource cts = new CancellationTokenSource())
        {
            cts.Cancel();
            bool cancelled = false;
            try { Bundle.InstallDownloadedAsset(file, asset, directory, cts.Token); } catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled && Directory.GetFiles(directory).Length == 0, "Cancellation prevents installation before any file is written");
        }
    }

    private static void AtomicCache()
    {
        Bundle.DependencyManifest manifest = FixtureManifest();
        List<Bundle.ManifestFile> files = RuntimeFiles(manifest);
        string destination = Path.Combine(Bundle.DataDirectory, "engines", manifest.bundleId);
        string cache = Bundle.EnsureCache(manifest.bundleId, files, delegate(string staging)
        {
            Check(!Directory.Exists(destination), "Unfinished staging directory is not published as usable cache");
            WriteRuntimeFiles(staging);
        }, null, CancellationToken.None);
        Check(cache == destination && Bundle.VerifyFiles(cache, files, CancellationToken.None), "Complete verified cache is published atomically");
        bool called = false;
        Bundle.EnsureCache(manifest.bundleId, files, delegate(string staging) { called = true; }, null, CancellationToken.None);
        Check(!called, "Verified existing cache requires no installation or network");
        File.AppendAllText(Path.Combine(cache, "deno.exe"), "tamper");
        bool failed = false;
        try
        {
            Bundle.EnsureCache(manifest.bundleId, files, delegate(string staging)
            {
                File.WriteAllText(Path.Combine(staging, "incomplete.tmp"), "unfinished");
                throw new InvalidDataException("Controlled installation failure");
            }, null, CancellationToken.None);
        }
        catch (InvalidDataException) { failed = true; }
        Check(failed && Directory.Exists(cache), "Failed repair leaves prior cache intact");
        Check(!Directory.GetDirectories(Path.GetDirectoryName(cache)).Any(path => path.Contains(".preparing-")), "Failed installation removes only its private staging directory");
        Bundle.EnsureCache(manifest.bundleId, files, WriteRuntimeFiles, null, CancellationToken.None);
        Check(Bundle.VerifyFiles(cache, files, CancellationToken.None), "A corrupted cache is replaced by a newly verified cache");
        Check(Directory.GetDirectories(Path.GetDirectoryName(cache)).Any(path => path.Contains(".old-")), "Prior cache files are preserved after replacement");
        using (CancellationTokenSource cts = new CancellationTokenSource())
        {
            bool cancelled = false;
            string id = manifest.bundleId + "-cancelled";
            try { Bundle.EnsureCache(id, files, delegate(string staging) { WriteRuntimeFiles(staging); cts.Cancel(); }, null, cts.Token); }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled && !Directory.Exists(Path.Combine(Path.GetDirectoryName(cache), id)), "Cancellation before commit never publishes staged tools");
        }
    }

    private static void DownloadRetries()
    {
        foreach (int status in new[] { 429, 500, 502, 503, 504 })
            Check(Bundle.IsTransientDownloadFailure(new Bundle.HttpDownloadException(status)), "HTTP " + status + " is transient");
        foreach (int status in new[] { 400, 401, 403, 404 })
            Check(!Bundle.IsTransientDownloadFailure(new Bundle.HttpDownloadException(status)), "HTTP " + status + " is not retried");
        Check(Bundle.IsTransientDownloadFailure(new WebException("fixture timeout", WebExceptionStatus.Timeout)), "Network timeout is transient");
        Check(Bundle.IsTransientDownloadFailure(new IOException("fixture reset", new SocketException((int)SocketError.ConnectionReset))), "Socket reset during streaming is transient");
        Check(!Bundle.IsTransientDownloadFailure(new WebException("fixture trust failure", WebExceptionStatus.TrustFailure)), "Certificate trust failure is not retried");
        Check(!Bundle.IsTransientDownloadFailure(new InvalidDataException("unsafe redirect", new WebException("fixture timeout", WebExceptionStatus.Timeout))), "Manifest or redirect safety failure never retries an inner network error");
        Check(!Bundle.IsTransientDownloadFailure(new IOException("outer wrapper", new InvalidDataException("pinned hash mismatch", new WebException("fixture timeout", WebExceptionStatus.Timeout)))), "Wrapped integrity failure is never retried");
        Check(!Bundle.IsTransientDownloadFailure(new IOException("fixture disk failure")), "Local disk failure is not retried");

        string destination = Path.Combine(root, "retry-download.tmp");
        int attempts = 0;
        bool clean = true;
        Bundle.RunDownloadWithRetry("fixture", destination, delegate
        {
            attempts++;
            clean &= !File.Exists(destination);
            File.WriteAllText(destination, attempts < 3 ? "partial" : "complete");
            if (attempts == 1) throw new Bundle.HttpDownloadException(503);
            if (attempts == 2) throw new IOException("reset", new SocketException((int)SocketError.ConnectionReset));
        }, null, CancellationToken.None);
        Check(attempts == 3 && clean && File.ReadAllText(destination) == "complete", "Transient retries remove only their own partial file and complete on third attempt");
        bool refusedExisting = false;
        try { Bundle.RunDownloadWithRetry("fixture", destination, delegate { throw new Exception("must not run"); }, null, CancellationToken.None); }
        catch (IOException) { refusedExisting = true; }
        Check(refusedExisting && File.ReadAllText(destination) == "complete", "Retry wrapper preserves a pre-existing file");

        destination = Path.Combine(root, "retry-exhausted.tmp");
        attempts = 0;
        bool exhausted = false;
        try { Bundle.RunDownloadWithRetry("fixture", destination, delegate { attempts++; throw new Bundle.HttpDownloadException(503); }, null, CancellationToken.None); }
        catch (Bundle.HttpDownloadException ex) { exhausted = ex.Message.Contains("HTTP 503") && ex.Message.Contains("Service Unavailable"); }
        Check(exhausted && attempts == 3, "Transient server failure is bounded to three attempts with useful HTTP status");

        destination = Path.Combine(root, "retry-integrity.tmp");
        attempts = 0;
        Bundle.DependencyAsset asset = FixtureManifest().assets[0];
        string staging = MakeDirectory("retry-integrity-stage");
        bool integrityFailed = false;
        try
        {
            Bundle.RunDownloadWithRetry("fixture", destination, delegate
            {
                attempts++;
                File.WriteAllText(destination, "wrong pinned bytes");
                Bundle.InstallDownloadedAsset(destination, asset, staging, CancellationToken.None);
            }, null, CancellationToken.None);
        }
        catch (InvalidDataException) { integrityFailed = true; }
        Check(integrityFailed && attempts == 1 && Directory.GetFiles(staging).Length == 0, "Pinned SHA failure is never retried or installed");

        destination = Path.Combine(root, "retry-cancel.tmp");
        attempts = 0;
        using (CancellationTokenSource cts = new CancellationTokenSource())
        {
            bool cancelled = false;
            try
            {
                Bundle.RunDownloadWithRetry("fixture", destination, delegate { attempts++; throw new Bundle.HttpDownloadException(503); },
                    new CancelProgress(cts), cts.Token);
            }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled && attempts == 1, "Retry backoff responds immediately to cancellation");
        }
    }

    private static Bundle.DependencyManifest FixtureManifest()
    {
        return new Bundle.DependencyManifest { bundleId = "bootstrap-test-1", assets = new List<Bundle.DependencyAsset> {
            new Bundle.DependencyAsset { name = "yt-dlp", kind = "exe", url = "https://github.com/yt-dlp/yt-dlp/releases/download/test/yt-dlp.exe", sha256 = Hash(Payloads["yt-dlp.exe"]), files = new List<Bundle.DependencyFile> { FileEntry("yt-dlp.exe", "") } },
            new Bundle.DependencyAsset { name = "FFmpeg", kind = "zip", url = "https://www.gyan.dev/ffmpeg/builds/packages/test.zip", sha256 = new string('1', 64), files = new List<Bundle.DependencyFile> { FileEntry("ffmpeg.exe", "ffmpeg/bin/ffmpeg.exe"), FileEntry("ffprobe.exe", "ffmpeg/bin/ffprobe.exe") } },
            new Bundle.DependencyAsset { name = "Deno", kind = "zip", url = "https://github.com/denoland/deno/releases/download/test/deno.zip", sha256 = new string('2', 64), files = new List<Bundle.DependencyFile> { FileEntry("deno.exe", "deno.exe") } }
        } };
    }
    private static Bundle.DependencyFile FileEntry(string name, string archive) { return new Bundle.DependencyFile { path = name, archivePath = archive, sha256 = Hash(Payloads[name]) }; }
    private static List<Bundle.ManifestFile> RuntimeFiles(Bundle.DependencyManifest manifest) { return manifest.assets.SelectMany(asset => asset.files).Select(file => new Bundle.ManifestFile { path = file.path, sha256 = file.sha256 }).ToList(); }
    private static string WriteAsset(Bundle.DependencyAsset asset, string name, bool extra, bool missing, bool duplicate)
    {
        string path = Path.Combine(root, name + (asset.kind == "zip" ? ".zip" : ".bin"));
        if (asset.kind == "exe") File.WriteAllBytes(path, Payloads[asset.files[0].path]);
        else using (FileStream output = new FileStream(path, FileMode.CreateNew))
        using (ZipArchive archive = new ZipArchive(output, ZipArchiveMode.Create))
        {
            for (int i = 0; i < asset.files.Count; i++)
            {
                if (missing && i == asset.files.Count - 1) continue;
                Bundle.DependencyFile file = asset.files[i];
                WriteEntry(archive, file.archivePath, Payloads[file.path]);
                if (duplicate && i == 0) WriteEntry(archive, file.archivePath, Payloads[file.path]);
            }
            if (extra) { WriteEntry(archive, "../escape.txt", new byte[] { 9 }); WriteEntry(archive, "ignored.exe", new byte[] { 8 }); }
        }
        asset.sha256 = Hash(File.ReadAllBytes(path));
        return path;
    }
    private static void WriteEntry(ZipArchive archive, string name, byte[] bytes) { using (Stream entry = archive.CreateEntry(name).Open()) entry.Write(bytes, 0, bytes.Length); }
    private static void WriteRuntimeFiles(string directory) { foreach (KeyValuePair<string, byte[]> item in Payloads) File.WriteAllBytes(Path.Combine(directory, item.Key), item.Value); }
    private static string MakeDirectory(string name) { string path = Path.Combine(root, name); Directory.CreateDirectory(path); return path; }
    private static string Hash(byte[] bytes) { using (SHA256 hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
    private static void Reject(Action action, string message) { bool rejected = false; try { action(); } catch (InvalidDataException) { rejected = true; } Check(rejected, message); }
    private static void Check(bool success, string message) { assertions++; if (!success) throw new InvalidOperationException(message); Console.WriteLine("PASS " + message); }
    private sealed class InlineProgress : IProgress<string> { public void Report(string message) { Console.WriteLine(message); } }
    private sealed class CancelProgress : IProgress<string>
    {
        private readonly CancellationTokenSource source;
        public CancelProgress(CancellationTokenSource source) { this.source = source; }
        public void Report(string message) { source.Cancel(); }
    }
}
