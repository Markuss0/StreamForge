using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using StreamForge;

internal static class LanguageTests
{
    private static int assertions;

    [STAThread]
    private static int Main()
    {
        try
        {
            CultureInfo german = CultureInfo.GetCultureInfo("de-DE");
            CultureInfo.DefaultThreadCurrentCulture = german;
            CultureInfo.DefaultThreadCurrentUICulture = german;
            Thread.CurrentThread.CurrentCulture = german;
            Thread.CurrentThread.CurrentUICulture = german;
            AppLanguage.Initialize();
            Check(CultureInfo.CurrentCulture.Name == "en-US", "Application numbers use English culture");
            Check(CultureInfo.CurrentUICulture.Name == "en-US", "Application resources use English culture");
            Check(CultureInfo.DefaultThreadCurrentCulture.Name == "en-US", "Worker default formatting is English");
            Check(CultureInfo.DefaultThreadCurrentUICulture.Name == "en-US", "Worker default resources are English");
            Check(Task.Run(delegate { return CultureInfo.CurrentCulture.Name + "/" + CultureInfo.CurrentUICulture.Name; }).Result == "en-US/en-US", "Background tasks inherit English formatting and resources");
            string workerLanguage = null;
            Thread worker = new Thread(delegate() { workerLanguage = CultureInfo.CurrentCulture.Name + "/" + CultureInfo.CurrentUICulture.Name; });
            worker.Start();
            Check(worker.Join(5000) && workerLanguage == "en-US/en-US", "New threads use English formatting and resources");

            // These displays must remain stable even if a caller changes its locale.
            Thread.CurrentThread.CurrentCulture = german;
            MethodInfo progress = typeof(MainForm).GetMethod("ProgressText", BindingFlags.NonPublic | BindingFlags.Static);
            Check((string)progress.Invoke(null, new object[] { new QueueJob { Status = "Downloading", Percent = 12.5 } }) == "12.5%", "Progress percentages never inherit a decimal comma");
            MethodInfo bytes = typeof(Downloader).GetMethod("HumanBytes", BindingFlags.NonPublic | BindingFlags.Static);
            Check((string)bytes.Invoke(null, new object[] { 1536.0 }) == "1.5 KiB", "Transfer sizes retain English decimal formatting");
            MethodInfo time = typeof(Downloader).GetMethod("HumanTime", BindingFlags.NonPublic | BindingFlags.Static);
            Check((string)time.Invoke(null, new object[] { 3669.0 }) == "1 h 01 min 09 s", "Remaining time retains English units");
            Check(Downloader.ValidateUrl("youtube.com/watch?v=MiXeD") == "https://www.youtube.com/watch?v=MiXeD", "Locale-independent URL completion preserves video IDs");

            string denied = AppLanguage.ErrorMessage(new Win32Exception(5, "Zugriff verweigert."));
            Check(denied.IndexOf("denied", StringComparison.OrdinalIgnoreCase) >= 0 && !denied.Contains("Zugriff"), "Native access-denied errors are presented in English");
            string wrapped = AppLanguage.ErrorMessage(new InvalidOperationException("Could not start the tool: Zugriff verweigert.", new Win32Exception(5, "Zugriff verweigert.")));
            Check(wrapped.StartsWith("Could not start the tool:") && !wrapped.Contains("Zugriff"), "Wrapped native errors retain English context and details");
            IOException diskFull = new IOException("Auf dem Datenträger ist nicht genügend Speicherplatz vorhanden.", unchecked((int)0x80070070));
            string diskMessage = AppLanguage.ErrorMessage(diskFull);
            Check(diskMessage.IndexOf("space", StringComparison.OrdinalIgnoreCase) >= 0 && !diskMessage.Contains("Speicherplatz"), "Native IO disk-full errors are presented in English");
            UnauthorizedAccessException unauthorized = new UnauthorizedAccessException("Zugriff verweigert.");
            string unauthorizedMessage = AppLanguage.ErrorMessage(unauthorized);
            Check(unauthorizedMessage.IndexOf("denied", StringComparison.OrdinalIgnoreCase) >= 0 && !unauthorizedMessage.Contains("Zugriff"), "Unauthorized-access errors are presented in English");
            string wrappedDisk = AppLanguage.ErrorMessage(new InvalidOperationException("Could not save settings: " + diskFull.Message, diskFull));
            Check(wrappedDisk.StartsWith("Could not save settings:") && wrappedDisk.IndexOf("space", StringComparison.OrdinalIgnoreCase) >= 0 && !wrappedDisk.Contains("Speicherplatz"), "Wrapped native IO errors retain application context in English");
            string wrappedAccess = AppLanguage.ErrorMessage(new InvalidOperationException("Could not open the folder: " + unauthorized.Message, unauthorized));
            Check(wrappedAccess.StartsWith("Could not open the folder:") && wrappedAccess.IndexOf("denied", StringComparison.OrdinalIgnoreCase) >= 0 && !wrappedAccess.Contains("Zugriff"), "Wrapped unauthorized-access errors retain application context in English");
            Check(AppLanguage.ErrorMessage(new IOException("Could not write settings.")) == "Could not write settings.", "Managed IO errors retain their useful application message");
            string diagnostic = AppLanguage.NormalizeDiagnostic("ERROR: [WinError 5] Zugriff verweigert: private-path");
            Check(diagnostic.StartsWith("ERROR: [WinError 5]") && !diagnostic.Contains("Zugriff"), "Localized external Windows diagnostics become English");
            Check(AppLanguage.WindowsErrorMessage(987654321) == "Windows error 987654321.", "Unknown native errors have an English numeric fallback");

            AppLanguage.Initialize();
            try { File.OpenRead(Path.Combine(Path.GetTempPath(), "StreamForge-missing-" + Guid.NewGuid().ToString("N"))); }
            catch (FileNotFoundException ex)
            {
                string missing = AppLanguage.ErrorMessage(ex);
                Check(missing.IndexOf("file", StringComparison.OrdinalIgnoreCase) >= 0 && (missing.IndexOf("not find", StringComparison.OrdinalIgnoreCase) >= 0 || missing.IndexOf("not found", StringComparison.OrdinalIgnoreCase) >= 0), "Framework file errors use English after initialization");
            }
            Console.WriteLine("PASS: " + assertions + " English-language assertions under an initially German environment.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine("FAIL: " + ex); return 1; }
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
        assertions++;
        Console.WriteLine("PASS " + message);
    }
}
