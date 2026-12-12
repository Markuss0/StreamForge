using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace StreamForge
{
    public sealed class FormatOption
    {
        public string Id, Label, Selector, AudioFormat, Container;
        public override string ToString() { return Label; }
    }

    public sealed class MediaInfo
    {
        public string Title, Uploader, DurationText;
        public List<FormatOption> Formats;
    }

    public sealed class EngineProgress
    {
        public double Percent;
        public string Message, FilePath, DiagnosticsPath;
    }

    public sealed class DownloadResult
    {
        public string FilePath, Title, DiagnosticsPath;
    }

    public sealed class Downloader
    {
        private readonly string toolsDir;
        private readonly string diagnosticsDirectory;
        private const string ProgressPrefix = "__SFPROGRESS__";
        private const string FilePrefix = "__SFFILE__";
        private const string StagePrefix = "__SFSTAGE__";

        public Downloader(string toolsDir, string diagnosticsDirectory = null)
        {
            this.toolsDir = Path.GetFullPath(toolsDir);
            this.diagnosticsDirectory = String.IsNullOrWhiteSpace(diagnosticsDirectory) ? null : Path.GetFullPath(diagnosticsDirectory);
        }

        public static string ValidateUrl(string url)
        {
            url = url ?? "";
            const string invalidLink = "Paste a video link such as https://www.youtube.com/watch?v=... or youtube.com/watch?v=....";
            if (url.Any(Char.IsControl)) throw new ArgumentException(invalidLink);
            url = url.Trim();
            if (url.Length == 0 || url.Length > 8192 || url.Any(Char.IsWhiteSpace) || url.IndexOf('\\') >= 0)
                throw new ArgumentException(invalidLink);
            bool missingScheme = !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            if (missingScheme)
            {
                if (url.IndexOf("://", StringComparison.Ordinal) >= 0) throw new ArgumentException(invalidLink);
                url = url.StartsWith("//", StringComparison.Ordinal) ? "https:" + url : "https://" + url;
            }
            int authorityStart = url.IndexOf("://", StringComparison.Ordinal) + 3;
            int authorityEnd = url.IndexOfAny(new[] { '/', '?', '#' }, authorityStart);
            if (authorityEnd < 0) authorityEnd = url.Length;
            string authority = url.Substring(authorityStart, authorityEnd - authorityStart);
            Uri uri;
            if (authority.Length == 0 || authority.IndexOf('@') >= 0 || authority.EndsWith(":", StringComparison.Ordinal)
                || !Uri.TryCreate(url, UriKind.Absolute, out uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                || String.IsNullOrEmpty(uri.Host) || !String.IsNullOrEmpty(uri.UserInfo))
                throw new ArgumentException(invalidLink);
            if (missingScheme)
            {
                string host = uri.DnsSafeHost.TrimEnd('.');
                string[] labels = host.Split('.');
                bool reasonableHost = uri.HostNameType == UriHostNameType.IPv4 || uri.HostNameType == UriHostNameType.IPv6
                    || String.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
                    || (labels.Length >= 2 && uri.HostNameType == UriHostNameType.Dns
                        && labels.All(label => label.Length > 0 && label.Length <= 63
                            && label[0] != '-' && label[label.Length - 1] != '-'
                            && label.All(c => Char.IsLetterOrDigit(c) || c == '-')));
                if (!reasonableHost) throw new ArgumentException(invalidLink);
                // This known bare domain commonly appears without www. Other hosts,
                // short links and subdomains must retain their exact hostnames.
                if (String.Equals(uri.Host, "youtube.com", StringComparison.OrdinalIgnoreCase))
                    url = url.Insert(authorityStart, "www.");
            }
            if (url.Length > 8192) throw new ArgumentException(invalidLink);
            return url;
        }

        public async Task<MediaInfo> InspectAsync(string url, IProgress<string> progress, CancellationToken token)
        {
            url = ValidateUrl(url);
            if (progress != null) progress.Report("Reading video information...");
            List<string> args = BaseArguments();
            args.AddRange(new[] { "--dump-single-json", "--skip-download", "--no-warnings", "--", url });
            RunResult result = await RunAsync("yt-dlp.exe", args, null, token, null, 0).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            EnsureSuccess(result);
            Dictionary<string, object> data;
            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                serializer.MaxJsonLength = 64 * 1024 * 1024;
                serializer.RecursionLimit = 1024;
                data = serializer.Deserialize<Dictionary<string, object>>(result.Output.Trim());
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("The download engine returned unreadable video information.", ex);
            }
            if (data == null) throw new InvalidOperationException("No video information was returned.");
            if (Text(data, "_type") == "playlist" || Text(data, "_type") == "multi_video")
                throw new InvalidOperationException("Paste a link to one video. Playlist downloads are not supported.");
            HashSet<int> heights = new HashSet<int>();
            object formatsValue;
            if (data.TryGetValue("formats", out formatsValue) && formatsValue is IEnumerable)
            {
                foreach (object value in (IEnumerable)formatsValue)
                {
                    Dictionary<string, object> f = value as Dictionary<string, object>;
                    if (f == null || Text(f, "vcodec") == "none" || Text(f, "has_drm") == "True") continue;
                    int height = (int)Number(f, "height");
                    if (height > 0) heights.Add(height);
                }
            }
            List<FormatOption> choices = new List<FormatOption>();
            choices.Add(VideoOption(0, "MP4 video - Best available"));
            foreach (int height in heights.OrderByDescending(x => x))
            {
                if (height > 0)
                    choices.Add(VideoOption(height, "MP4 video - Up to " + height.ToString(CultureInfo.InvariantCulture) + "p"));
            }
            choices.Add(new FormatOption { Id = "mp3", Label = "MP3 audio - High quality (VBR)", Selector = "bestaudio/best", AudioFormat = "mp3", Container = "mp3" });
            choices.Add(new FormatOption { Id = "audio", Label = "Audio only - Original quality", Selector = "bestaudio/best", AudioFormat = "best", Container = "" });
            double duration = Number(data, "duration");
            string durationText = "Duration unavailable";
            if (duration > 0 && duration < TimeSpan.MaxValue.TotalSeconds)
            {
                TimeSpan span = TimeSpan.FromSeconds(duration);
                durationText = span.TotalHours >= 1 ? ((int)span.TotalHours).ToString(CultureInfo.InvariantCulture) + ":" + span.Minutes.ToString("00", CultureInfo.InvariantCulture) + ":" + span.Seconds.ToString("00", CultureInfo.InvariantCulture) : ((int)span.TotalMinutes).ToString(CultureInfo.InvariantCulture) + ":" + span.Seconds.ToString("00", CultureInfo.InvariantCulture);
            }
            if (Text(data, "is_live") == "True") durationText = "Live stream";
            string title = Text(data, "title");
            if (String.IsNullOrWhiteSpace(title)) title = "Untitled video";
            string uploader = Text(data, "uploader");
            if (String.IsNullOrWhiteSpace(uploader)) uploader = Text(data, "extractor_key");
            return new MediaInfo { Title = title, Uploader = uploader, DurationText = durationText, Formats = choices };
        }

        private static FormatOption VideoOption(int height, string label)
        {
            string cap = height > 0 ? "[height<=" + height.ToString(CultureInfo.InvariantCulture) + "]" : "";
            // A combined video is preferred before falling back to arbitrary codecs.
            // Remuxing after download makes the selected container explicit.
            string selector = "bv*" + cap + "[ext=mp4]+ba[ext=m4a]/b" + cap + "[ext=mp4]/bv*" + cap + "+ba/b" + cap;
            return new FormatOption { Id = "mp4-" + height.ToString(CultureInfo.InvariantCulture), Label = label, Selector = selector, AudioFormat = "", Container = "mp4" };
        }

        public async Task<DownloadResult> DownloadAsync(string url, FormatOption format, string directory, IProgress<EngineProgress> progress, CancellationToken token)
        {
            url = ValidateUrl(url);
            if (format == null || String.IsNullOrWhiteSpace(format.Selector)) throw new ArgumentException("Choose a download format first.");
            if (String.IsNullOrWhiteSpace(directory)) throw new ArgumentException("Choose a download folder first.");
            directory = Path.GetFullPath(directory);
            Directory.CreateDirectory(directory);
            using (DownloadLog log = new DownloadLog(diagnosticsDirectory))
            {
                try
                {
                    token.ThrowIfCancellationRequested();
                    Report(progress, log, -1, "Checking audio/video processing tools...", null);
                    // Current UI choices all request remuxing or extraction. Check both tools
                    // conservatively, even for an already-muxed MP4 that might not need them.
                    if (!String.IsNullOrEmpty(format.AudioFormat) || !String.IsNullOrEmpty(format.Container) || format.Selector.Contains("+"))
                        await VerifyProcessingToolsAsync(log, token).ConfigureAwait(false);
                    string finalPath = null;
                    List<string> args = BaseArguments();
                    args.AddRange(new[] {
                        "--no-simulate", "--newline", "--progress", "--progress-delta", "0.25",
                        "--progress-template", "download:" + ProgressPrefix + "%(progress.downloaded_bytes)s|%(progress.total_bytes)s|%(progress.total_bytes_estimate)s|%(progress.speed)s|%(progress.eta)s",
                        "--progress-template", "postprocess:" + StagePrefix + "%(progress.status)s",
                        "--print", "after_move:" + FilePrefix + "%(filepath)s",
                        "--windows-filenames", "--trim-filenames", "180", "--no-overwrites", "--continue",
                        "--paths", directory, "--output", "%(title).120B [%(id)s].%(ext)s", "--format", format.Selector
                    });
                    if (!String.IsNullOrEmpty(format.AudioFormat))
                        args.AddRange(new[] { "--extract-audio", "--audio-format", format.AudioFormat, "--audio-quality", "0" });
                    else if (!String.IsNullOrEmpty(format.Container))
                        args.AddRange(new[] { "--merge-output-format", format.Container, "--remux-video", format.Container });
                    args.Add("--");
                    args.Add(url);
                    Report(progress, log, -1, "Preparing download...", null);
                    RunResult result = await RunAsync("yt-dlp.exe", args, delegate(string line)
                    {
                        if (line.StartsWith(FilePrefix, StringComparison.Ordinal))
                        {
                            finalPath = line.Substring(FilePrefix.Length).Trim();
                            return;
                        }
                        if (line.StartsWith(ProgressPrefix, StringComparison.Ordinal))
                        {
                            string[] values = line.Substring(ProgressPrefix.Length).Split('|');
                            if (values.Length < 5) return;
                            double downloaded = ParseNumber(values[0]), total = ParseNumber(values[1]);
                            bool estimate = total <= 0;
                            if (estimate) total = ParseNumber(values[2]);
                            // Download progress describes an individual stream, not the finished file.
                            double percent = total > 0 ? Math.Min(99, downloaded * 100 / total) : -1;
                            double speed = ParseNumber(values[3]), eta = ParseNumber(values[4]);
                            string message = "Downloading " + HumanBytes(downloaded);
                            if (total > 0) message += " / " + (estimate ? "~" : "") + HumanBytes(total);
                            if (speed > 0) message += "  |  " + HumanBytes(speed) + "/s";
                            if (eta > 0 && eta < Int32.MaxValue) message += "  |  " + HumanTime(eta) + " left";
                            if (total > 0 && downloaded >= total) message += "  |  Finalizing audio/video...";
                            Report(progress, log, percent, message, null);
                        }
                        else if (line.StartsWith(StagePrefix, StringComparison.Ordinal))
                            Report(progress, log, -1, "Finishing audio/video processing...", null);
                    }, token, log, 0).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    EnsureSuccess(result);
                    if (String.IsNullOrWhiteSpace(finalPath) || !File.Exists(finalPath) || new FileInfo(finalPath).Length == 0)
                    {
                        string detail = UsefulError(result);
                        throw new InvalidOperationException("The final audio/video file was not created. Combining or converting the downloaded streams may have failed. Any separate audio/video or partial files remain in the download folder; they were not deleted."
                            + (String.IsNullOrEmpty(detail) ? "" : Environment.NewLine + detail));
                    }
                    finalPath = Path.GetFullPath(finalPath);
                    log.Write("Verified final file: " + finalPath + " (" + new FileInfo(finalPath).Length.ToString(CultureInfo.InvariantCulture) + " bytes)");
                    Report(progress, log, 100, "Download complete", finalPath);
                    return new DownloadResult { FilePath = finalPath, Title = Path.GetFileNameWithoutExtension(finalPath), DiagnosticsPath = log.Path };
                }
                catch (OperationCanceledException ex)
                {
                    log.Write("Cancelled. Existing and partial files were kept.");
                    if (log.Path != null) ex.Data["DiagnosticsPath"] = log.Path;
                    throw;
                }
                catch (Exception ex)
                {
                    log.Write("Failed: " + AppLanguage.ErrorMessage(ex));
                    if (log.Path == null) throw;
                    InvalidOperationException error = new InvalidOperationException(AppLanguage.ErrorMessage(ex) + Environment.NewLine + "Diagnostic log: " + log.Path, ex);
                    error.Data["DiagnosticsPath"] = log.Path;
                    throw error;
                }
            }
        }

        private static void Report(IProgress<EngineProgress> progress, DownloadLog log, double percent, string message, string filePath)
        {
            if (progress != null) progress.Report(new EngineProgress { Percent = percent, Message = message, FilePath = filePath, DiagnosticsPath = log.Path });
        }

        private async Task VerifyProcessingToolsAsync(DownloadLog log, CancellationToken token)
        {
            foreach (string tool in new[] { "ffmpeg", "ffprobe" })
            {
                string path = Path.Combine(toolsDir, tool + ".exe");
                if (!File.Exists(path))
                    throw new InvalidOperationException(tool + ".exe is missing from the bundled tools. Restore the complete app package, including its DLL files. No media download was started; existing files were kept.");
                RunResult result;
                try
                {
                    // yt-dlp discovers FFmpeg with -bsfs, so use the same check here.
                    result = await RunAsync(tool + ".exe", new List<string> { tool == "ffmpeg" ? "-bsfs" : "-version" }, null, token, log, 10000).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    throw new InvalidOperationException(AppLanguage.ErrorMessage(ex) + " No media download was started; existing files were kept.", ex);
                }
                if (result.TimedOut)
                    throw new InvalidOperationException(tool + " did not respond within 10 seconds. No media download was started; existing files were kept.");
                string output = result.Output + Environment.NewLine + result.Error;
                if (result.ExitCode != 0 || output.IndexOf(tool + " version ", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    string reason = IsMissingDll(result.ExitCode) ? " A required DLL is missing or could not be initialized. Restore all bundled tool files together." : " The bundled tool could not be verified as usable.";
                    string detail = UsefulError(result);
                    throw new InvalidOperationException(tool + " failed its startup check (" + ExitDescription(result.ExitCode) + ")." + reason
                        + " No media download was started; existing files were kept." + (String.IsNullOrEmpty(detail) ? "" : Environment.NewLine + detail));
                }
                log.Write(tool + " startup check passed.");
            }
        }

        private List<string> BaseArguments()
        {
            string exe = Path.Combine(toolsDir, "yt-dlp.exe");
            if (!File.Exists(exe)) throw new FileNotFoundException("The download engine is missing. Restart the application to restore it.", exe);
            // Use Windows' certificate store so enterprise/system CAs work without
            // weakening HTTPS certificate verification.
            List<string> args = new List<string>(new[] { "--ignore-config", "--abort-on-error", "--no-plugin-dirs", "--no-playlist", "--no-colors", "--compat-options", "no-certifi", "--encoding", "utf-8", "--socket-timeout", "25", "--retries", "3", "--extractor-retries", "2", "--ffmpeg-location", toolsDir });
            string deno = Path.Combine(toolsDir, "deno.exe");
            if (File.Exists(deno)) args.AddRange(new[] { "--js-runtimes", "deno:" + deno });
            return args;
        }

        private Task<RunResult> RunAsync(string executableName, List<string> args, Action<string> onLine, CancellationToken token, DownloadLog log, int timeoutMilliseconds)
        {
            return Task.Run(delegate
            {
                token.ThrowIfCancellationRequested();
                StringBuilder stdout = new StringBuilder(), stderr = new StringBuilder();
                ProcessStartInfo start = new ProcessStartInfo
                {
                    FileName = Path.Combine(toolsDir, executableName), Arguments = String.Join(" ", args.Select(QuoteArgument)),
                    UseShellExecute = false, CreateNoWindow = true, ErrorDialog = false,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = toolsDir
                };
                start.EnvironmentVariables["LANG"] = "C";
                start.EnvironmentVariables["LC_ALL"] = "C";
                start.EnvironmentVariables["LANGUAGE"] = "en";
                using (Process process = new Process { StartInfo = start })
                using (ProcessJob job = new ProcessJob())
                {
                    process.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
                    {
                        if (e.Data == null) return;
                        lock (stdout) { if (stdout.Length < 64 * 1024 * 1024) stdout.AppendLine(e.Data); }
                        if (log != null) log.Write(executableName + " stdout: " + e.Data);
                        if (onLine != null) onLine(e.Data);
                    };
                    process.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
                    {
                        if (e.Data == null) return;
                        lock (stderr)
                        {
                            stderr.AppendLine(e.Data);
                            if (stderr.Length > 65536) stderr.Remove(0, stderr.Length - 32768);
                        }
                        if (log != null) log.Write(executableName + " stderr: " + e.Data);
                        if (onLine != null) onLine(e.Data);
                    };
                    if (log != null) log.Write("Starting " + executableName + (timeoutMilliseconds > 0 ? " startup check" : " download") + ". Arguments and source URLs are not logged.");
                    try { process.Start(); }
                    catch (System.ComponentModel.Win32Exception ex)
                    {
                        string reason;
                        if (ex.NativeErrorCode == 1260 || ex.NativeErrorCode == 577 || ex.NativeErrorCode == 4551)
                            reason = "Windows application control blocked " + executableName + ". This device requires tools trusted by its administrator.";
                        else if (ex.NativeErrorCode == 126 || ex.NativeErrorCode == 1157 || ex.NativeErrorCode == 193)
                            reason = executableName + " could not load. A required DLL may be missing, or the tool has an incompatible format. Restore all bundled tool files together.";
                        else if (ex.NativeErrorCode == 2 || ex.NativeErrorCode == 3)
                            reason = executableName + " could not be found in the bundled tools.";
                        else reason = "Windows could not start " + executableName + ": " + AppLanguage.ErrorMessage(ex);
                        throw new InvalidOperationException(reason + " (Win32 error " + ex.NativeErrorCode.ToString(CultureInfo.InvariantCulture) + ")", ex);
                    }
                    bool assigned = job.Assign(process);
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    using (token.Register(delegate { StopProcess(process, job, assigned); }))
                    {
                        bool timedOut = false;
                        if (timeoutMilliseconds > 0 && !process.WaitForExit(timeoutMilliseconds))
                        {
                            timedOut = true;
                            StopProcess(process, job, assigned);
                            if (!process.WaitForExit(3000))
                                throw new TimeoutException(executableName + " did not stop after its startup-check timeout.");
                        }
                        process.WaitForExit(); // Drain asynchronous output handlers before closing the log.
                        token.ThrowIfCancellationRequested();
                        RunResult result = new RunResult { ExitCode = process.ExitCode, Output = stdout.ToString(), Error = stderr.ToString(), TimedOut = timedOut };
                        if (log != null) log.Write(executableName + " finished: " + ExitDescription(result.ExitCode) + (timedOut ? " (startup check timed out)" : ""));
                        return result;
                    }
                }
            }, token);
        }

        private static void StopProcess(Process process, ProcessJob job, bool assigned)
        {
            try
            {
                if (process.HasExited) return;
                if (assigned) job.Terminate();
                else
                {
                    ProcessStartInfo kill = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "taskkill.exe"), "/PID " + process.Id.ToString(CultureInfo.InvariantCulture) + " /T /F") { UseShellExecute = false, CreateNoWindow = true };
                    using (Process killer = Process.Start(kill)) { if (killer != null) killer.WaitForExit(3000); }
                    if (!process.HasExited) process.Kill();
                }
            }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }

        // Implements the Windows CommandLineToArgvW/CRT quoting convention. No shell is involved.
        public static string QuoteArgument(string value)
        {
            if (value == null) value = "";
            StringBuilder result = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in value)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') { result.Append('\\', slashes * 2 + 1); result.Append(c); slashes = 0; continue; }
                result.Append('\\', slashes); slashes = 0; result.Append(c);
            }
            result.Append('\\', slashes * 2); result.Append('"');
            return result.ToString();
        }

        private static void EnsureSuccess(RunResult result)
        {
            if (result.ExitCode == 0) return;
            string detail = UsefulError(result);
            throw new InvalidOperationException("The download engine failed (" + ExitDescription(result.ExitCode) + ")."
                + (String.IsNullOrEmpty(detail) ? "" : Environment.NewLine + detail));
        }

        private static string UsefulError(RunResult result)
        {
            string detail = String.Join(Environment.NewLine, (result.Error ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(line => !line.StartsWith(ProgressPrefix, StringComparison.Ordinal) && !line.StartsWith(StagePrefix, StringComparison.Ordinal) && !line.StartsWith(FilePrefix, StringComparison.Ordinal)));
            detail = AppLanguage.NormalizeDiagnostic(SanitizeDiagnostic(detail)).Trim();
            return detail.Length <= 3500 ? detail : detail.Substring(detail.Length - 3500);
        }

        private static string ExitDescription(int exitCode)
        {
            return "exit code " + exitCode.ToString(CultureInfo.InvariantCulture) + " / 0x" + unchecked((uint)exitCode).ToString("X8", CultureInfo.InvariantCulture);
        }

        private static bool IsMissingDll(int exitCode)
        {
            uint code = unchecked((uint)exitCode);
            return code == 0xC0000135 || code == 0xC0000142 || code == 0xC000007B;
        }

        private static string SanitizeDiagnostic(string value)
        {
            value = Regex.Replace(value ?? "", @"(?i)\b(?:https?://|www\.)[^\s""<>]+", "[URL redacted]");
            return Regex.Replace(value, @"(?im)\b(cookie|set-cookie|authorization|proxy-authorization)\s*[:=][^\r\n]*", "$1: [redacted]");
        }

        private sealed class DownloadLog : IDisposable
        {
            private readonly object sync = new object();
            private StreamWriter writer;
            public string Path { get; private set; }
            public DownloadLog(string directory)
            {
                if (directory == null) return;
                Directory.CreateDirectory(directory);
                Path = System.IO.Path.Combine(directory, "download-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N") + ".log");
                writer = new StreamWriter(new FileStream(Path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
                writer.AutoFlush = true;
                Write("StreamForge download diagnostics. Source URLs, cookies and command-line arguments are omitted or redacted.");
            }
            public void Write(string message)
            {
                lock (sync)
                {
                    if (writer == null) return;
                    try { writer.WriteLine(DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + " " + SanitizeDiagnostic(message)); }
                    catch (IOException) { CloseWriter(); }
                    catch (ObjectDisposedException) { writer = null; }
                }
            }
            private void CloseWriter()
            {
                StreamWriter current = writer;
                writer = null;
                try { if (current != null) current.Dispose(); }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
            }
            public void Dispose() { lock (sync) { CloseWriter(); } }
        }

        private static string Text(Dictionary<string, object> data, string key)
        {
            object value;
            return data.TryGetValue(key, out value) && value != null ? Convert.ToString(value, CultureInfo.InvariantCulture) : "";
        }
        private static double Number(Dictionary<string, object> data, string key) { return ParseNumber(Text(data, key)); }
        private static double ParseNumber(string text)
        {
            double number;
            return Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && !Double.IsNaN(number) && !Double.IsInfinity(number) ? number : 0;
        }
        private static string HumanTime(double seconds)
        {
            TimeSpan time = TimeSpan.FromSeconds(Math.Ceiling(seconds));
            if (time.TotalHours >= 1)
                return ((long)time.TotalHours).ToString(CultureInfo.InvariantCulture) + " h "
                    + time.Minutes.ToString("00", CultureInfo.InvariantCulture) + " min "
                    + time.Seconds.ToString("00", CultureInfo.InvariantCulture) + " s";
            if (time.TotalMinutes >= 1)
                return ((long)time.TotalMinutes).ToString(CultureInfo.InvariantCulture) + " min "
                    + time.Seconds.ToString("00", CultureInfo.InvariantCulture) + " s";
            return time.Seconds.ToString(CultureInfo.InvariantCulture) + " s";
        }

        private static string HumanBytes(double bytes)
        {
            if (bytes <= 0) return "0 B";
            string[] units = { "B", "KiB", "MiB", "GiB", "TiB" };
            int index = Math.Min(4, (int)Math.Log(bytes, 1024));
            return (bytes / Math.Pow(1024, index)).ToString(index == 0 ? "0" : "0.0", CultureInfo.InvariantCulture) + " " + units[index];
        }
        private sealed class RunResult { public int ExitCode; public string Output, Error; public bool TimedOut; }

        private sealed class ProcessJob : IDisposable
        {
            private IntPtr handle;
            public ProcessJob()
            {
                handle = CreateJobObject(IntPtr.Zero, null);
                if (handle == IntPtr.Zero) return;
                JOBOBJECT_EXTENDED_LIMIT_INFORMATION info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                info.BasicLimitInformation.LimitFlags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                int size = Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
                IntPtr pointer = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(info, pointer, false);
                    if (!SetInformationJobObject(handle, 9, pointer, (uint)size)) { CloseHandle(handle); handle = IntPtr.Zero; }
                }
                finally { Marshal.FreeHGlobal(pointer); }
            }
            public bool Assign(Process process) { return handle != IntPtr.Zero && AssignProcessToJobObject(handle, process.Handle); }
            public void Terminate() { if (handle != IntPtr.Zero) TerminateJobObject(handle, 1); }
            public void Dispose() { if (handle != IntPtr.Zero) { CloseHandle(handle); handle = IntPtr.Zero; } }

            [StructLayout(LayoutKind.Sequential)] private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
            {
                public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
                public uint LimitFlags;
                public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
                public uint ActiveProcessLimit;
                public UIntPtr Affinity;
                public uint PriorityClass, SchedulingClass;
            }
            [StructLayout(LayoutKind.Sequential)] private struct IO_COUNTERS
            {
                public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
            }
            [StructLayout(LayoutKind.Sequential)] private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
            {
                public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
                public IO_COUNTERS IoInfo;
                public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
            }
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateJobObject(IntPtr attributes, string name);
            [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint length);
            [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
            [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool TerminateJobObject(IntPtr job, uint exitCode);
            [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseHandle(IntPtr handle);
        }
    }
}
