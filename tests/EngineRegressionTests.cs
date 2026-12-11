using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using StreamForge;

internal static class EngineRegressionTests
{
    private static int assertions;
    private static string fixtureDirectory, runRoot;

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length != 2) throw new ArgumentException("Usage: EngineRegressionTests.exe fixtureBinaries runDirectory");
            fixtureDirectory = Path.GetFullPath(args[0]);
            runRoot = Path.Combine(Path.GetFullPath(args[1]), DateTime.UtcNow.ToString("yyyyMMddHHmmss") + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(runRoot);
            Run().GetAwaiter().GetResult();
            Console.WriteLine("PASS: " + assertions + " regression assertions. Evidence: " + runRoot);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine("FAIL: " + ex); return 1; }
    }

    private static async Task Run()
    {
        await MissingTool("ffmpeg");
        await MissingTool("ffprobe");
        await InvalidTool("invalid-header", "could not be verified");
        await InvalidTool("dll-failure", "0xC0000135");
        await MissingOutput();
        await CompletionProgress();
        await Timeout();
    }

    private static async Task MissingTool(string missing)
    {
        Case test = CreateCase("missing-" + missing, "success", missing);
        string existing = Path.Combine(test.Output, "preserved.f401.mp4");
        File.WriteAllBytes(existing, new byte[] { 5, 6, 7 });
        List<EngineProgress> updates = new List<EngineProgress>();
        Exception error = await Failure(test, updates, CancellationToken.None);
        Check(error.Message.Contains(missing + ".exe") && error.Message.Contains("No media download was started"), "Missing " + missing + " is diagnosed before transfer");
        Check(!File.Exists(Path.Combine(test.Tools, "download-started.txt")), "Missing " + missing + " never launches yt-dlp");
        Check(File.ReadAllBytes(existing).SequenceEqual(new byte[] { 5, 6, 7 }), "Missing " + missing + " retains existing stream data");
        Check(!updates.Any(p => p.Percent == 100), "Missing " + missing + " never reports completion");
        Check(Directory.GetFiles(test.Logs, "*.log").Length == 1, "Missing " + missing + " leaves a diagnostic log");
    }

    private static async Task InvalidTool(string mode, string expected)
    {
        Case test = CreateCase(mode, mode, null);
        Exception error = await Failure(test, new List<EngineProgress>(), CancellationToken.None);
        Check(error.Message.Contains(expected), mode + " retains useful startup diagnostic");
        Check(!File.Exists(Path.Combine(test.Tools, "download-started.txt")), mode + " stops before yt-dlp starts");
    }

    private static async Task MissingOutput()
    {
        Case test = CreateCase("missing-output", "missing-output", null);
        List<EngineProgress> updates = new List<EngineProgress>();
        Exception error = await Failure(test, updates, CancellationToken.None);
        Check(error.Message.Contains("Cannot merge fixture streams"), "Exit-zero missing output retains stderr warning");
        Check(error.Message.Contains("were not deleted"), "Missing final output explains preserved streams");
        Check(!updates.Any(p => p.Percent == 100), "No final file never reports 100 percent");
        string logPath = Convert.ToString(error.Data["DiagnosticsPath"]);
        Check(File.Exists(logPath), "Failure exposes existing diagnostic log path");
        string log = File.ReadAllText(logPath);
        Check(log.Contains("exit code 0") && log.Contains("Cannot merge"), "Diagnostic log captures exit and tool error");
        Check(!log.Contains("SECRET_COOKIE") && !log.Contains("example.invalid") && !log.Contains("input.invalid"), "Diagnostic log redacts URLs and cookies and omits input URL");
        Check(log.Contains("[URL redacted]") && log.Contains("Cookie: [redacted]"), "Diagnostic log redaction is explicit");
    }

    private static async Task CompletionProgress()
    {
        Case test = CreateCase("success", "success", null);
        List<EngineProgress> updates = new List<EngineProgress>();
        bool premature = false;
        Downloader engine = new Downloader(test.Tools, test.Logs);
        DownloadResult result = await engine.DownloadAsync("https://input.invalid/video?token=PRIVATE", Video(), test.Output,
            new InlineProgress<EngineProgress>(delegate(EngineProgress p) { updates.Add(p); if (p.Percent == 100 && (String.IsNullOrEmpty(p.FilePath) || !File.Exists(p.FilePath))) premature = true; }), CancellationToken.None);
        Check(!premature, "100 percent is emitted only with an existing final file");
        Check(updates.Any(p => p.Percent == 99 && p.FilePath == null), "Completed transfer remains at 99 percent until final validation");
        Check(updates.Last().Percent == 100 && updates.Last().FilePath == result.FilePath, "Verified final output reports 100 percent and exact path");
        Check(updates.Any(p => p.Message.Contains("processing")), "Postprocessing remains visible");
        Check(File.Exists(result.DiagnosticsPath), "Successful download exposes diagnostic log path");
        Check(File.ReadAllLines(Path.Combine(test.Tools, "calls.txt")).SequenceEqual(new[] { "ffmpeg", "ffprobe", "yt-dlp" }), "Processing tools are checked before yt-dlp starts");
        Check(new FileInfo(result.FilePath).Length > 0, "Successful result is nonempty");
    }

    private static async Task Timeout()
    {
        Case test = CreateCase("timeout", "hang", null);
        Stopwatch timer = Stopwatch.StartNew();
        Exception error = await Failure(test, new List<EngineProgress>(), CancellationToken.None);
        Check(error.Message.Contains("10 seconds"), "Unresponsive FFmpeg has clear bounded-timeout error");
        Check(timer.Elapsed < TimeSpan.FromSeconds(18), "FFmpeg preflight timeout returns within bound");
        Check(!File.Exists(Path.Combine(test.Tools, "download-started.txt")), "Unresponsive FFmpeg prevents media transfer");
    }

    private static async Task<Exception> Failure(Case test, List<EngineProgress> updates, CancellationToken token)
    {
        try
        {
            await new Downloader(test.Tools, test.Logs).DownloadAsync("https://input.invalid/video?token=PRIVATE", Video(), test.Output,
                new InlineProgress<EngineProgress>(updates.Add), token);
        }
        catch (InvalidOperationException ex) { return ex; }
        throw new InvalidOperationException("Expected failure was not raised for " + test.Tools);
    }

    private static FormatOption Video() { return new FormatOption { Id = "mp4", Label = "MP4", Selector = "bestvideo+bestaudio/best", Container = "mp4", AudioFormat = "" }; }

    private static Case CreateCase(string name, string mode, string missing)
    {
        string root = Path.Combine(runRoot, name);
        Case test = new Case { Tools = Path.Combine(root, "tools with spaces"), Output = Path.Combine(root, "output with spaces"), Logs = Path.Combine(root, "logs") };
        Directory.CreateDirectory(test.Tools); Directory.CreateDirectory(test.Output);
        foreach (string tool in new[] { "ffmpeg", "ffprobe", "yt-dlp" })
            if (tool != missing) File.Copy(Path.Combine(fixtureDirectory, tool + ".exe"), Path.Combine(test.Tools, tool + ".exe"));
        File.WriteAllText(Path.Combine(test.Tools, "case.txt"), mode);
        return test;
    }

    private static void Check(bool success, string name)
    {
        assertions++;
        if (!success) throw new InvalidOperationException("Assertion failed: " + name);
        Console.WriteLine("PASS " + name);
    }

    private sealed class Case { public string Tools, Output, Logs; }
    private sealed class InlineProgress<T> : IProgress<T>
    {
        private readonly Action<T> callback;
        public InlineProgress(Action<T> callback) { this.callback = callback; }
        public void Report(T value) { callback(value); }
    }
}
