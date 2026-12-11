using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using StreamForge;

internal static class EngineTests
{
    private static int assertions;

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 1 && args[0] == "--static")
            {
                CheckUrlValidation();
                CheckQuoting();
                Console.WriteLine("PASS: " + assertions + " static assertions.");
                return 0;
            }
            if (args.Length != 3) throw new ArgumentException("Usage: EngineTests.exe toolsDir fixtureBaseUrl outputDir");
            Run(args[0], args[1].TrimEnd('/'), args[2]).GetAwaiter().GetResult();
            Console.WriteLine("PASS: " + assertions + " assertions.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("FAIL: " + ex.ToString());
            return 1;
        }
    }

    private static async Task Run(string toolsDir, string fixtureUrl, string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        CheckUrlValidation();
        CheckQuoting();
        Downloader engine = new Downloader(toolsDir);
        Console.WriteLine("Inspecting local MP4 fixture...");
        MediaInfo info = await engine.InspectAsync(fixtureUrl + "/sample.mp4", new InlineProgress<string>(Console.WriteLine), CancellationToken.None);
        Check(!String.IsNullOrWhiteSpace(info.Title), "Inspection returns a title");
        Check(info.Formats != null && info.Formats.Count >= 3, "Inspection returns usable formats");
        FormatOption video = info.Formats.FirstOrDefault(x => x.Container == "mp4" && String.IsNullOrEmpty(x.AudioFormat));
        FormatOption mp3 = info.Formats.FirstOrDefault(x => x.AudioFormat == "mp3");
        FormatOption audio = info.Formats.FirstOrDefault(x => x.AudioFormat == "best");
        Check(video != null && mp3 != null && audio != null, "Video, MP3 and original audio choices are present");

        Console.WriteLine("Downloading video fixture...");
        List<EngineProgress> updates = new List<EngineProgress>();
        DownloadResult videoResult = await engine.DownloadAsync(fixtureUrl + "/sample.mp4", video, Path.Combine(outputDir, "video"), new InlineProgress<EngineProgress>(delegate(EngineProgress p) { lock(updates) updates.Add(p); }), CancellationToken.None);
        CheckFile(videoResult, "Video");
        Check(Path.GetExtension(videoResult.FilePath).Equals(".mp4", StringComparison.OrdinalIgnoreCase), "Video has MP4 extension");
        string[] videoStreams = Probe(toolsDir, videoResult.FilePath);
        Check(videoStreams.Contains("video") && videoStreams.Contains("audio"), "Video output has video and audio streams");
        Check(updates.Any(x => x.Percent == 100 && !String.IsNullOrEmpty(x.FilePath)), "Progress reports verified completion with filepath");
        Check(updates.Any(x => x.Message != null && x.Message.StartsWith("Downloading ")), "Download byte progress is parsed");

        Console.WriteLine("Extracting MP3 fixture...");
        DownloadResult mp3Result = await engine.DownloadAsync(fixtureUrl + "/sample.mp4", mp3, Path.Combine(outputDir, "mp3"), null, CancellationToken.None);
        CheckFile(mp3Result, "MP3");
        Check(Path.GetExtension(mp3Result.FilePath).Equals(".mp3", StringComparison.OrdinalIgnoreCase), "MP3 output has MP3 extension");
        string[] mp3Streams = Probe(toolsDir, mp3Result.FilePath);
        Check(mp3Streams.Contains("audio") && !mp3Streams.Contains("video"), "MP3 output contains only audio");

        Console.WriteLine("Extracting original audio fixture...");
        DownloadResult audioResult = await engine.DownloadAsync(fixtureUrl + "/sample.mp4", audio, Path.Combine(outputDir, "audio"), null, CancellationToken.None);
        CheckFile(audioResult, "Original audio");
        string[] audioStreams = Probe(toolsDir, audioResult.FilePath);
        Check(audioStreams.Contains("audio") && !audioStreams.Contains("video"), "Original audio output contains only audio");

        Console.WriteLine("Checking already-downloaded behavior...");
        long length = new FileInfo(videoResult.FilePath).Length;
        DateTime modified = File.GetLastWriteTimeUtc(videoResult.FilePath);
        DownloadResult repeated = await engine.DownloadAsync(fixtureUrl + "/sample.mp4", video, Path.Combine(outputDir, "video"), null, CancellationToken.None);
        Check(String.Equals(repeated.FilePath, videoResult.FilePath, StringComparison.OrdinalIgnoreCase), "Repeated download reports existing output");
        Check(new FileInfo(repeated.FilePath).Length == length && File.GetLastWriteTimeUtc(repeated.FilePath) == modified, "Repeated download does not overwrite existing output");

        Console.WriteLine("Checking cancellation against throttled fixture...");
        HashSet<int> baseline = EngineProcessIds();
        bool cancelled = false;
        bool transferStarted = false;
        bool resumableDataSeen = false;
        Stopwatch timer = Stopwatch.StartNew();
        using (CancellationTokenSource cts = new CancellationTokenSource())
        {
            cts.CancelAfter(15000); // Safety ceiling if transfer data never reaches disk.
            InlineProgress<EngineProgress> cancellationProgress = new InlineProgress<EngineProgress>(delegate(EngineProgress p)
            {
                if (p.Message != null && p.Message.StartsWith("Downloading "))
                {
                    transferStarted = true;
                    // A progress event can precede Python's buffered write. Wait for
                    // actual persisted bytes so this checks resume rather than startup.
                    if (!resumableDataSeen)
                    {
                        try
                        {
                            string partialDirectory = Path.Combine(outputDir, "cancel");
                            resumableDataSeen = Directory.GetFiles(partialDirectory, "*.part", SearchOption.AllDirectories)
                                .Any(path => new FileInfo(path).Length >= 65536);
                            if (resumableDataSeen) cts.CancelAfter(100);
                        }
                        catch (IOException) { }
                    }
                }
            });
            try { await engine.DownloadAsync(fixtureUrl + "/slow.mp4", video, Path.Combine(outputDir, "cancel"), cancellationProgress, cts.Token); }
            catch (OperationCanceledException) { cancelled = true; }
        }
        Check(transferStarted, "Cancellation occurs during an actual file transfer");
        Check(resumableDataSeen, "Cancellation waits for at least 64 KiB of persisted partial data");
        Check(cancelled, "Cancellation throws OperationCanceledException");
        Check(timer.Elapsed < TimeSpan.FromSeconds(20), "Cancellation returns promptly");
        await Task.Delay(1500);
        HashSet<int> after = EngineProcessIds();
        after.ExceptWith(baseline);
        Check(after.Count == 0, "Cancellation leaves no new yt-dlp, FFmpeg or Deno processes");

        string cancelledDir = Path.Combine(outputDir, "cancel");
        Check(Directory.GetFiles(cancelledDir, "*.part", SearchOption.AllDirectories).Any(x => new FileInfo(x).Length > 0), "Cancelled transfer retains a nonempty resumable partial file");
        Console.WriteLine("Resuming cancelled fixture download...");
        DownloadResult resumed = await engine.DownloadAsync(fixtureUrl + "/slow.mp4", video, cancelledDir, null, CancellationToken.None);
        CheckFile(resumed, "Resumed video");
        string[] resumedStreams = Probe(toolsDir, resumed.FilePath);
        Check(resumedStreams.Contains("audio") && resumedStreams.Contains("video"), "Resumed output has valid video and audio streams");

        Console.WriteLine("Checking immediate cancellation...");
        using (CancellationTokenSource cts = new CancellationTokenSource())
        {
            cts.Cancel(); cancelled = false;
            try { await engine.InspectAsync(fixtureUrl + "/sample.mp4", null, cts.Token); }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled, "Already-cancelled inspection does not start work");
        }
    }

    private static void CheckUrlValidation()
    {
        string valid = "https://example.com/watch?v=one&list=two";
        Check(Downloader.ValidateUrl("  " + valid + "  ") == valid, "HTTP(S) URL is preserved and trimmed");
        string[,] normalized = {
            { "example.com/watch", "https://example.com/watch" },
            { "  youtube.com/watch?v=AbC_dE-F123&list=MiXeD  ", "https://www.youtube.com/watch?v=AbC_dE-F123&list=MiXeD" },
            { "www.youtube.com/watch?v=MiXeD", "https://www.youtube.com/watch?v=MiXeD" },
            { "youtu.be/AbC_dE-F123?t=42", "https://youtu.be/AbC_dE-F123?t=42" },
            { "vimeo.com/123456", "https://vimeo.com/123456" },
            { "player.vimeo.com/video/123456", "https://player.vimeo.com/video/123456" },
            { "//cdn.example.com/Video%20Name.mp4?token=MiXeD#PartA", "https://cdn.example.com/Video%20Name.mp4?token=MiXeD#PartA" },
            { "//youtube.com/watch?v=CaseSensitive", "https://www.youtube.com/watch?v=CaseSensitive" },
            { "example.com:8443/Video?Key=MiXeD", "https://example.com:8443/Video?Key=MiXeD" },
            { "localhost:18761/sample.mp4", "https://localhost:18761/sample.mp4" },
            { "127.0.0.1:18761/sample.mp4", "https://127.0.0.1:18761/sample.mp4" },
            { "[::1]:18761/sample.mp4", "https://[::1]:18761/sample.mp4" },
            { "http://127.0.0.1:18761/sample.mp4", "http://127.0.0.1:18761/sample.mp4" },
            { "http://localhost:18761/sample.mp4", "http://localhost:18761/sample.mp4" },
            { "http://[::1]:18761/sample.mp4", "http://[::1]:18761/sample.mp4" },
            { "http://youtube.com/watch?v=NoChange", "http://youtube.com/watch?v=NoChange" },
            { "HTTPS://Example.COM/Path/AbC?Token=MiXeD", "HTTPS://Example.COM/Path/AbC?Token=MiXeD" }
        };
        for (int i = 0; i < normalized.GetLength(0); i++)
        {
            string actual = Downloader.ValidateUrl(normalized[i, 0]);
            Check(actual == normalized[i, 1], "Video link normalization " + i);
            Check(Downloader.ValidateUrl(actual) == actual, "Video link normalization remains stable " + i);
        }
        string[] invalid = {
            "", "watch/AbC", "videos/watch", "just-a-word", "file:///C:/Windows/win.ini", "javascript:alert(1)",
            "--exec calc.exe", "--exec.example.com/", "https://example.com/a\r\n--exec calc.exe", "\nhttps://example.com/video",
            "https://user:password@example.com/video", "user:password@example.com/video", "//user@example.com/video",
            "https://", "http:/example.com/video", "https:example.com/video", "https:///example.com/video",
            "ftp://example.com/video", "custom.scheme://example.com/video", "example.com:/video", "example.com:99999/video",
            "-bad.example.com/video", "example..com/video", "https://example.com/video extra", "https:\\example.com\\video"
        };
        foreach (string value in invalid)
        {
            bool rejected = false;
            try { Downloader.ValidateUrl(value); } catch (ArgumentException) { rejected = true; }
            Check(rejected, "Invalid or unsafe URL rejected: " + value.Replace("\r", "\\r").Replace("\n", "\\n"));
        }
    }

    private static void CheckQuoting()
    {
        string[] values = { "", "normal", "two words", "a\"b", @"C:\folder with spaces\", @"C:\one\\two\", "https://example.com/watch?v=x&y=two", "$(Get-Content secret) & --exec calc.exe", "日本語 video", "ends in \\", "\\\"quoted\\\"" };
        string commandLine = "test.exe " + String.Join(" ", values.Select(Downloader.QuoteArgument));
        int count;
        IntPtr pointer = CommandLineToArgvW(commandLine, out count);
        if (pointer == IntPtr.Zero) throw new InvalidOperationException("CommandLineToArgvW failed");
        try
        {
            Check(count == values.Length + 1, "Windows argument count roundtrips");
            for (int i = 0; i < values.Length; i++)
                Check(Marshal.PtrToStringUni(Marshal.ReadIntPtr(pointer, (i + 1) * IntPtr.Size)) == values[i], "Windows argument roundtrip " + i);
        }
        finally { LocalFree(pointer); }
    }

    private static string[] Probe(string toolsDir, string file)
    {
        ProcessStartInfo start = new ProcessStartInfo(Path.Combine(toolsDir, "ffprobe.exe"), "-v error -show_entries stream=codec_type -of json " + Downloader.QuoteArgument(file))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        using (Process process = Process.Start(start))
        {
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            string json = stdout.GetAwaiter().GetResult(), error = stderr.GetAwaiter().GetResult();
            Check(process.ExitCode == 0, "FFprobe accepts output: " + Path.GetFileName(file) + (error.Length > 0 ? " " + error : ""));
            Dictionary<string, object> data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            List<string> types = new List<string>();
            foreach (object value in (IEnumerable)data["streams"])
            {
                Dictionary<string, object> stream = (Dictionary<string, object>)value;
                types.Add(Convert.ToString(stream["codec_type"]));
            }
            return types.ToArray();
        }
    }

    private static HashSet<int> EngineProcessIds()
    {
        HashSet<int> ids = new HashSet<int>();
        foreach (string name in new[] { "yt-dlp", "ffmpeg", "ffprobe", "deno" })
            foreach (Process process in Process.GetProcessesByName(name))
                using(process) { try { ids.Add(process.Id); } catch(InvalidOperationException) { } }
        return ids;
    }

    private static void CheckFile(DownloadResult result, string description)
    {
        Check(result != null && File.Exists(result.FilePath), description + " result exists");
        Check(new FileInfo(result.FilePath).Length > 0, description + " result is nonempty");
    }

    private static void Check(bool success, string name)
    {
        assertions++;
        if (!success) throw new InvalidOperationException("Assertion failed: " + name);
        Console.WriteLine("  PASS " + name);
    }

    private sealed class InlineProgress<T> : IProgress<T>
    {
        private readonly Action<T> callback;
        public InlineProgress(Action<T> callback) { this.callback = callback; }
        public void Report(T value) { callback(value); }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CommandLineToArgvW(string commandLine, out int argc);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr pointer);
}
