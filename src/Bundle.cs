using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace StreamForge
{
    public static class Bundle
    {
        private static readonly string[] RuntimeNames = { "yt-dlp.exe", "ffmpeg.exe", "ffprobe.exe", "deno.exe" };
        private const long MaximumAssetBytes = 512L * 1024 * 1024;
        private const long MaximumToolBytes = 256L * 1024 * 1024;
        private static string dataDirectory;

        public static string DataDirectory
        {
            get
            {
                if (dataDirectory == null)
                {
                    string configured = Environment.GetEnvironmentVariable("STREAMFORGE_DATA_DIR");
                    dataDirectory = Path.GetFullPath(String.IsNullOrWhiteSpace(configured)
                        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StreamForge") : configured);
                    Directory.CreateDirectory(dataDirectory);
                }
                return dataDirectory;
            }
        }

        public static Task<string> EnsureToolsAsync(IProgress<string> progress, CancellationToken token)
        {
            return Task.Run(delegate
            {
                Assembly assembly = Assembly.GetExecutingAssembly();
                // Private/offline builds can retain their previously supported embedded archive.
                using (Stream offline = assembly.GetManifestResourceStream("StreamForge.engine.zip"))
                {
                    if (offline != null)
                    {
                        Manifest manifest = ReadResource<Manifest>("StreamForge.engine-manifest.json");
                        ValidateOfflineManifest(manifest);
                        return EnsureCache(manifest.bundleId, manifest.files, delegate(string staging)
                        {
                            Report(progress, "Preparing bundled tools...");
                            using (ZipArchive archive = new ZipArchive(offline, ZipArchiveMode.Read, true))
                                foreach (ManifestFile file in manifest.files)
                                    ExtractExpectedFile(archive, file.path.Replace('\\', '/'), file.path, file.sha256, staging, token);
                        }, progress, token);
                    }
                }
                DependencyManifest dependencies = ReadResource<DependencyManifest>("StreamForge.dependencies.json");
                ValidateDependencyManifest(dependencies);
                List<ManifestFile> runtimeFiles = dependencies.assets.SelectMany(asset => asset.files)
                    .Select(file => new ManifestFile { path = file.path, sha256 = file.sha256 }).ToList();
                return EnsureCache(dependencies.bundleId, runtimeFiles, delegate(string staging)
                {
                    if (TryReuseCache(staging, runtimeFiles, progress, token)) return;
                    Report(progress, "First use: downloading verified tools from their publishers...");
                    for (int i = 0; i < dependencies.assets.Count; i++)
                    {
                        DependencyAsset asset = dependencies.assets[i];
                        string download = Path.Combine(staging, ".download-" + i.ToString(CultureInfo.InvariantCulture) + ".tmp");
                        DownloadAsset(asset, download, progress, token);
                        InstallDownloadedAsset(download, asset, staging, token);
                        File.Delete(download);
                    }
                }, progress, token);
            }, token);
        }

        private static T ReadResource<T>(string name)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (stream == null) throw new InvalidDataException("The app's dependency manifest is missing. Download the complete release again.");
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8, true))
                    return new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 }.Deserialize<T>(reader.ReadToEnd());
            }
        }

        internal static string EnsureCache(string bundleId, List<ManifestFile> files, Action<string> install, IProgress<string> progress, CancellationToken token)
        {
            string parent = Path.Combine(DataDirectory, "engines");
            Directory.CreateDirectory(parent);
            string destination = SafePath(parent, bundleId);
            using (Mutex mutex = new Mutex(false, "Local\\StreamForge.Engine." + bundleId))
            {
                bool locked = false;
                try
                {
                    Report(progress, "Checking download tools...");
                    try { while (!(locked = mutex.WaitOne(200))) token.ThrowIfCancellationRequested(); }
                    catch (AbandonedMutexException) { locked = true; }
                    token.ThrowIfCancellationRequested();
                    if (VerifyFiles(destination, files, token)) { WriteNotices(destination); return destination; }
                    string staging = SafePath(parent, bundleId + ".preparing-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(staging);
                    try
                    {
                        install(staging);
                        token.ThrowIfCancellationRequested();
                        if (!VerifyFiles(staging, files, token)) throw new InvalidDataException("The downloaded tools failed their final integrity check.");
                        WriteNotices(staging);
                        string previous = null;
                        if (Directory.Exists(destination))
                        {
                            previous = SafePath(parent, bundleId + ".old-" + Guid.NewGuid().ToString("N"));
                            Directory.Move(destination, previous);
                        }
                        try { Directory.Move(staging, destination); }
                        catch
                        {
                            if (previous != null && !Directory.Exists(destination)) Directory.Move(previous, destination);
                            throw;
                        }
                        Report(progress, "Download tools are ready.");
                        return destination;
                    }
                    finally
                    {
                        // Only the checked, newly generated staging directory is removed.
                        string checkedPath = SafePath(parent, Path.GetFileName(staging));
                        if (Directory.Exists(checkedPath)) try { Directory.Delete(checkedPath, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    }
                }
                finally { if (locked) mutex.ReleaseMutex(); }
            }
        }

        private static bool TryReuseCache(string staging, List<ManifestFile> files, IProgress<string> progress, CancellationToken token)
        {
            string parent = Path.GetDirectoryName(staging);
            foreach (string candidate in Directory.EnumerateDirectories(parent))
            {
                token.ThrowIfCancellationRequested();
                if (candidate == staging || candidate.IndexOf(".preparing-", StringComparison.Ordinal) >= 0
                    || candidate.IndexOf(".old-", StringComparison.Ordinal) >= 0
                    || (File.GetAttributes(candidate) & FileAttributes.ReparsePoint) != 0) continue;
                if (!VerifyFiles(candidate, files, token)) continue;
                Report(progress, "Reusing existing tools after integrity verification...");
                foreach (ManifestFile file in files)
                {
                    using (Stream input = File.OpenRead(SafePath(candidate, file.path)))
                        CopyVerified(input, SafePath(staging, file.path), file.sha256, MaximumToolBytes, token);
                }
                return true;
            }
            return false;
        }

        private static void DownloadAsset(DependencyAsset asset, string destination, IProgress<string> progress, CancellationToken token)
        {
            Stopwatch timer = Stopwatch.StartNew();
            using (CancellationTokenSource deadline = new CancellationTokenSource(TimeSpan.FromMinutes(15)))
            using (CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(token, deadline.Token))
            {
                try
                {
                    RunDownloadWithRetry(asset.name, destination, delegate
                    {
                        DownloadAssetAttempt(asset, destination, progress, linked.Token, timer);
                    }, progress, linked.Token);
                }
                catch (OperationCanceledException ex)
                {
                    token.ThrowIfCancellationRequested();
                    throw new IOException("The " + asset.name + " setup download exceeded its 15-minute time limit. Check your connection and try again later.", ex);
                }
                catch (HttpDownloadException ex)
                {
                    throw new IOException("Could not download " + asset.name + " from its publisher: " + AppLanguage.ErrorMessage(ex) + " Try again later.", ex);
                }
                catch (WebException ex)
                {
                    token.ThrowIfCancellationRequested();
                    throw new IOException("Could not download " + asset.name + " from its publisher (" + ex.Status.ToString() + "). Check your internet connection or try again later.", ex);
                }
            }
        }

        internal static void RunDownloadWithRetry(string name, string destination, Action attempt, IProgress<string> progress, CancellationToken token)
        {
            // Staging files are private to this operation. Never remove a pre-existing file.
            if (File.Exists(destination)) throw new IOException("A setup download staging file already exists.");
            for (int number = 1; number <= 3; number++)
            {
                token.ThrowIfCancellationRequested();
                try { attempt(); return; }
                catch (Exception ex)
                {
                    token.ThrowIfCancellationRequested();
                    if (number == 3 || !IsTransientDownloadFailure(ex)) throw;
                    if (File.Exists(destination)) File.Delete(destination);
                    HttpDownloadException http = ex as HttpDownloadException;
                    string reason = http == null ? "temporary connection failure" : http.Message;
                    Report(progress, name + ": " + reason + " Retrying (" + (number + 1).ToString(CultureInfo.InvariantCulture) + "/3)...");
                    if (token.WaitHandle.WaitOne(number == 1 ? 1000 : 3000)) token.ThrowIfCancellationRequested();
                }
            }
        }

        internal static bool IsTransientDownloadFailure(Exception error)
        {
            // Integrity and policy failures must never be treated as transport failures,
            // even if an exception happens to retain a network failure as its inner cause.
            for (Exception current = error; current != null; current = current.InnerException)
                if (current is InvalidDataException || current is OperationCanceledException) return false;
            for (Exception current = error; current != null; current = current.InnerException)
            {
                HttpDownloadException http = current as HttpDownloadException;
                if (http != null) return http.StatusCode == 429 || http.StatusCode == 500 || http.StatusCode == 502 || http.StatusCode == 503 || http.StatusCode == 504;
                WebException web = current as WebException;
                if (web != null)
                    return web.Status == WebExceptionStatus.Timeout || web.Status == WebExceptionStatus.ConnectFailure
                        || web.Status == WebExceptionStatus.ConnectionClosed || web.Status == WebExceptionStatus.KeepAliveFailure
                        || web.Status == WebExceptionStatus.ReceiveFailure || web.Status == WebExceptionStatus.SendFailure
                        || web.Status == WebExceptionStatus.NameResolutionFailure || web.Status == WebExceptionStatus.ProxyNameResolutionFailure;
                SocketException socket = current as SocketException;
                if (socket != null)
                    return socket.SocketErrorCode == SocketError.ConnectionReset || socket.SocketErrorCode == SocketError.ConnectionAborted
                        || socket.SocketErrorCode == SocketError.TimedOut || socket.SocketErrorCode == SocketError.NetworkReset
                        || socket.SocketErrorCode == SocketError.NetworkDown || socket.SocketErrorCode == SocketError.NetworkUnreachable
                        || socket.SocketErrorCode == SocketError.HostDown || socket.SocketErrorCode == SocketError.HostUnreachable
                        || socket.SocketErrorCode == SocketError.ConnectionRefused;
            }
            return false;
        }

        internal sealed class HttpDownloadException : IOException
        {
            public int StatusCode { get; private set; }
            public HttpDownloadException(int statusCode)
                : base("HTTP " + statusCode.ToString(CultureInfo.InvariantCulture) + " (" + DescribeHttpStatus(statusCode) + ").") { StatusCode = statusCode; }
        }

        private static string DescribeHttpStatus(int status)
        {
            switch (status)
            {
                case 429: return "Too Many Requests";
                case 500: return "Internal Server Error";
                case 502: return "Bad Gateway";
                case 503: return "Service Unavailable";
                case 504: return "Gateway Timeout";
                case 403: return "Forbidden";
                case 404: return "Not Found";
                default: return ((HttpStatusCode)status).ToString();
            }
        }

        private static void DownloadAssetAttempt(DependencyAsset asset, string destination, IProgress<string> progress, CancellationToken token, Stopwatch timer)
        {
            Uri current = ValidateDownloadUri(asset.url, true);
            for (int redirects = 0; redirects <= 5; redirects++)
            {
                token.ThrowIfCancellationRequested();
                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(current);
                request.AllowAutoRedirect = false;
                request.Timeout = 30000;
                request.ReadWriteTimeout = 30000;
                request.UserAgent = "StreamForge/1.1.0-beta.2";
                // TLS and certificate validation use the Windows defaults. No cookies,
                // credentials, custom certificate callback or global installation is used.
                using (token.Register(delegate { request.Abort(); }))
                {
                    try
                    {
                        using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                        {
                            int status = (int)response.StatusCode;
                            if (status == 301 || status == 302 || status == 303 || status == 307 || status == 308)
                            {
                                string location = response.Headers[HttpResponseHeader.Location];
                                Uri redirected;
                                if (String.IsNullOrEmpty(location) || !Uri.TryCreate(current, location, out redirected))
                                    throw new InvalidDataException("The publisher returned an invalid download redirect for " + asset.name + ".");
                                current = ValidateDownloadUri(redirected.AbsoluteUri, false);
                                continue;
                            }
                            if (status != 200) throw new HttpDownloadException(status);
                            if (response.ContentLength > MaximumAssetBytes) throw new InvalidDataException("The tool download exceeds its expected safety bounds.");
                            using (Stream input = response.GetResponseStream())
                            using (FileStream output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                            {
                                byte[] buffer = new byte[65536];
                                long received = 0, lastReported = -1;
                                int read;
                                while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
                                {
                                    token.ThrowIfCancellationRequested();
                                    if (timer.Elapsed > TimeSpan.FromMinutes(15)) throw new IOException("The " + asset.name + " download timed out. Check your connection and restart the app.");
                                    received += read;
                                    if (received > MaximumAssetBytes) throw new InvalidDataException("The tool download exceeds its expected safety bounds.");
                                    output.Write(buffer, 0, read);
                                    long mib = received / (1024 * 1024);
                                    if (mib != lastReported)
                                    {
                                        lastReported = mib;
                                        string total = response.ContentLength > 0 ? " / " + (response.ContentLength / (1024 * 1024)).ToString(CultureInfo.InvariantCulture) : "";
                                        Report(progress, "Downloading " + asset.name + ": " + mib.ToString(CultureInfo.InvariantCulture) + total + " MiB");
                                    }
                                }
                            }
                            token.ThrowIfCancellationRequested();
                            Report(progress, "Verifying " + asset.name + "...");
                            VerifyHash(destination, asset.sha256, token);
                            return;
                        }
                    }
                    catch (WebException ex)
                    {
                        using (WebResponse failed = ex.Response)
                        {
                            token.ThrowIfCancellationRequested();
                            HttpWebResponse response = failed as HttpWebResponse;
                            if (response != null) throw new HttpDownloadException((int)response.StatusCode);
                        }
                        throw;
                    }
                    catch (IOException) { token.ThrowIfCancellationRequested(); throw; }
                }
            }
            throw new InvalidDataException("Too many download redirects for " + asset.name + ".");
        }

        internal static void InstallDownloadedAsset(string downloadedFile, DependencyAsset asset, string staging, CancellationToken token)
        {
            ValidateAsset(asset);
            token.ThrowIfCancellationRequested();
            // Verify the publisher-pinned archive BEFORE reading or extracting its entries.
            VerifyHash(downloadedFile, asset.sha256, token);
            if (asset.kind == "exe")
            {
                DependencyFile file = asset.files[0];
                using (Stream input = File.OpenRead(downloadedFile))
                    CopyVerified(input, SafePath(staging, file.path), file.sha256, MaximumToolBytes, token);
                return;
            }
            using (FileStream input = File.OpenRead(downloadedFile))
            using (ZipArchive archive = new ZipArchive(input, ZipArchiveMode.Read))
                foreach (DependencyFile file in asset.files)
                    ExtractExpectedFile(archive, file.archivePath, file.path, file.sha256, staging, token);
        }

        private static void ExtractExpectedFile(ZipArchive archive, string archivePath, string destinationPath, string hash, string staging, CancellationToken token)
        {
            if (!IsSafeRelativePath(archivePath) || !IsSafeRelativePath(destinationPath)) throw new InvalidDataException("Unsafe tool archive path.");
            ZipArchiveEntry[] entries = archive.Entries.Where(entry => entry.FullName == archivePath).ToArray();
            if (entries.Length != 1 || String.IsNullOrEmpty(entries[0].Name)) throw new InvalidDataException("A required file is missing or duplicated in the tool archive: " + destinationPath);
            if (entries[0].Length > MaximumToolBytes) throw new InvalidDataException("A tool archive entry exceeds its safety bounds.");
            string destination = SafePath(staging, destinationPath);
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            using (Stream input = entries[0].Open()) CopyVerified(input, destination, hash, MaximumToolBytes, token);
        }

        private static void CopyVerified(Stream input, string destination, string expectedHash, long maxBytes, CancellationToken token)
        {
            using (FileStream output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                byte[] buffer = new byte[65536];
                long total = 0;
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
                {
                    token.ThrowIfCancellationRequested();
                    total += read;
                    if (total > maxBytes) throw new InvalidDataException("A tool file exceeds its safety bounds.");
                    output.Write(buffer, 0, read);
                }
            }
            VerifyHash(destination, expectedHash, token);
        }

        internal static bool VerifyFiles(string directory, List<ManifestFile> files, CancellationToken token)
        {
            if (!Directory.Exists(directory)) return false;
            try
            {
                foreach (ManifestFile file in files)
                {
                    token.ThrowIfCancellationRequested();
                    string path = SafePath(directory, file.path);
                    if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return false;
                    VerifyHash(path, file.sha256, token);
                }
                return true;
            }
            catch (InvalidDataException) { return false; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        private static void VerifyHash(string path, string expected, CancellationToken token)
        {
            using (SHA256 hash = SHA256.Create())
            using (FileStream input = File.OpenRead(path))
            {
                byte[] buffer = new byte[65536];
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
                {
                    token.ThrowIfCancellationRequested();
                    hash.TransformBlock(buffer, 0, read, buffer, 0);
                }
                hash.TransformFinalBlock(new byte[0], 0, 0);
                if (!String.Equals(BitConverter.ToString(hash.Hash).Replace("-", ""), expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Integrity verification failed for " + Path.GetFileName(path) + ". The file will not be used. Restart the app to retry.");
            }
        }

        internal static void ValidateDependencyManifest(DependencyManifest manifest)
        {
            if (manifest == null || !ValidBundleId(manifest.bundleId) || manifest.assets == null || manifest.assets.Count != 3)
                throw new InvalidDataException("Invalid dependency manifest.");
            HashSet<string> files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (DependencyAsset asset in manifest.assets)
            {
                ValidateAsset(asset);
                foreach (DependencyFile file in asset.files) if (!files.Add(file.path)) throw new InvalidDataException("Duplicate runtime file in dependency manifest.");
            }
            if (files.Count != RuntimeNames.Length || RuntimeNames.Any(name => !files.Contains(name)))
                throw new InvalidDataException("The dependency manifest does not describe the four required tools.");
        }

        private static void ValidateAsset(DependencyAsset asset)
        {
            if (asset == null || String.IsNullOrWhiteSpace(asset.name) || asset.name.Any(Char.IsControl)
                || !ValidHash(asset.sha256) || (asset.kind != "exe" && asset.kind != "zip")
                || asset.files == null || asset.files.Count == 0 || asset.files.Count > 2 || (asset.kind == "exe" && asset.files.Count != 1))
                throw new InvalidDataException("Invalid dependency asset.");
            ValidateDownloadUri(asset.url, true);
            HashSet<string> paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (DependencyFile file in asset.files)
            {
                if (file == null || !RuntimeNames.Contains(file.path) || !ValidHash(file.sha256) || !paths.Add(file.path))
                    throw new InvalidDataException("Invalid dependency runtime file.");
                if (asset.kind == "zip" && (!IsSafeRelativePath(file.archivePath) || file.archivePath.IndexOf('\\') >= 0
                    || !String.Equals(Path.GetFileName(file.archivePath), file.path, StringComparison.Ordinal)))
                    throw new InvalidDataException("Unsafe or unexpected dependency archive path.");
            }
        }

        private static void ValidateOfflineManifest(Manifest manifest)
        {
            if (manifest == null || !ValidBundleId(manifest.bundleId) || manifest.files == null || manifest.files.Count < 4)
                throw new InvalidDataException("Invalid bundled engine manifest.");
            HashSet<string> paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ManifestFile file in manifest.files)
                if (file == null || !IsSafeRelativePath(file.path) || !ValidHash(file.sha256) || !paths.Add(file.path))
                    throw new InvalidDataException("Invalid bundled runtime file.");
            if (RuntimeNames.Any(name => !paths.Contains(name))) throw new InvalidDataException("The bundled engine is incomplete.");
        }

        private static Uri ValidateDownloadUri(string url, bool initial)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || uri.Scheme != Uri.UriSchemeHttps || uri.Port != 443
                || !String.IsNullOrEmpty(uri.UserInfo) || !String.IsNullOrEmpty(uri.Fragment))
                throw new InvalidDataException("Tool downloads must use the publisher's secure HTTPS endpoint.");
            bool allowed = uri.Host == "github.com" || uri.Host == "www.gyan.dev" || uri.Host == "gyan.dev";
            if (!initial) allowed = allowed || uri.Host == "release-assets.githubusercontent.com" || uri.Host == "objects.githubusercontent.com";
            if (!allowed) throw new InvalidDataException("The tool download or redirect points outside the approved publishers.");
            return uri;
        }

        private static bool ValidBundleId(string value) { return Regex.IsMatch(value ?? "", "^[A-Za-z0-9][A-Za-z0-9._-]{0,119}$") && value != "." && value != ".."; }
        private static bool ValidHash(string value) { return Regex.IsMatch(value ?? "", "^[A-Fa-f0-9]{64}$"); }
        private static bool IsSafeRelativePath(string path)
        {
            return !String.IsNullOrEmpty(path) && !Path.IsPathRooted(path) && path.IndexOf(':') < 0 && !path.Any(Char.IsControl)
                && path.Replace('\\', '/').Split('/').All(part => part.Length > 0 && part != "." && part != "..");
        }
        private static string SafePath(string root, string relative)
        {
            if (!IsSafeRelativePath(relative)) throw new InvalidDataException("Unsafe tool cache path.");
            string prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string path = Path.GetFullPath(Path.Combine(root, relative));
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Tool cache path escapes its directory.");
            return path;
        }
        private static void WriteNotices(string directory)
        {
            string path = Path.Combine(directory, "THIRD-PARTY-NOTICES.txt");
            if (File.Exists(path)) return;
            using (Stream notices = Assembly.GetExecutingAssembly().GetManifestResourceStream("StreamForge.notices.txt"))
            {
                if (notices == null) return;
                using (FileStream output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) notices.CopyTo(output);
            }
        }
        private static void Report(IProgress<string> progress, string message) { if (progress != null) progress.Report(message); }

        public sealed class Manifest { public string bundleId { get; set; } public List<ManifestFile> files { get; set; } }
        public sealed class ManifestFile { public string path { get; set; } public string sha256 { get; set; } }
        internal sealed class DependencyManifest { public string bundleId { get; set; } public List<DependencyAsset> assets { get; set; } }
        internal sealed class DependencyAsset { public string name { get; set; } public string kind { get; set; } public string url { get; set; } public string sha256 { get; set; } public List<DependencyFile> files { get; set; } }
        internal sealed class DependencyFile { public string archivePath { get; set; } public string path { get; set; } public string sha256 { get; set; } }
    }
}
