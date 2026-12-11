// Deterministic child-process fixture for wrapper regression tests; never uses the network.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;

internal static class FakeEngineTool
{
    private static int Main(string[] args)
    {
        string directory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        string tool = Path.GetFileNameWithoutExtension(Assembly.GetExecutingAssembly().Location);
        string mode = File.ReadAllText(Path.Combine(directory, "case.txt")).Trim();
        File.AppendAllText(Path.Combine(directory, "calls.txt"), tool + Environment.NewLine);
        if (tool == "ffmpeg" || tool == "ffprobe")
        {
            if (mode == "invalid-header" && tool == "ffmpeg") { Console.WriteLine("Not the expected media tool"); return 0; }
            if (mode == "dll-failure" && tool == "ffmpeg") return unchecked((int)0xC0000135);
            if (mode == "hang" && tool == "ffmpeg") Thread.Sleep(60000);
            Console.Error.WriteLine(tool + " version regression-fixture");
            return 0;
        }
        File.WriteAllText(Path.Combine(directory, "download-started.txt"), "started");
        if (!args.Contains("--abort-on-error")) { Console.Error.WriteLine("Missing abort-on-error"); return 98; }
        int index = Array.IndexOf(args, "--paths");
        if (index < 0 || index + 1 >= args.Length) return 97;
        string final = Path.Combine(args[index + 1], "fixture result.mp4");
        Console.WriteLine("__SFPROGRESS__100|100|NA|25|0");
        Console.WriteLine("__SFSTAGE__started");
        if (mode == "missing-output")
            Console.Error.WriteLine("WARNING: Cannot merge fixture streams. Diagnostic URL https://example.invalid/signed?token=SECRET_COOKIE Cookie: SESSION=SECRET_COOKIE");
        else File.WriteAllBytes(final, new byte[] { 1, 2, 3, 4 });
        Console.WriteLine("__SFSTAGE__finished");
        Console.WriteLine("__SFFILE__" + final);
        return 0;
    }
}
