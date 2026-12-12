using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace StreamForge
{
    internal static class AppLanguage
    {
        internal static void Initialize()
        {
            CultureInfo english = CultureInfo.GetCultureInfo("en-US");
            CultureInfo.DefaultThreadCurrentCulture = english;
            CultureInfo.DefaultThreadCurrentUICulture = english;
            Thread.CurrentThread.CurrentCulture = english;
            Thread.CurrentThread.CurrentUICulture = english;
        }

        internal static string ErrorMessage(Exception error)
        {
            if (error == null) return "An unexpected error occurred.";
            int nativeCode;
            if (TryNativeErrorCode(error, out nativeCode)) return WindowsErrorMessage(nativeCode);
            string message = error.Message;
            for (Exception inner = error.InnerException; inner != null; inner = inner.InnerException)
            {
                if (TryNativeErrorCode(inner, out nativeCode) && !String.IsNullOrEmpty(inner.Message))
                    message = message.Replace(inner.Message, WindowsErrorMessage(nativeCode));
            }
            return NormalizeDiagnostic(message);
        }

        private static bool TryNativeErrorCode(Exception error, out int code)
        {
            Win32Exception native = error as Win32Exception;
            if (native != null) { code = native.NativeErrorCode; return true; }
            // Some Framework file errors carry a localized Windows message directly
            // in an IO exception, without an inner Win32Exception.
            uint result = unchecked((uint)error.HResult);
            if ((error is IOException || error is UnauthorizedAccessException) && (result & 0xFFFF0000u) == 0x80070000u)
            {
                code = (int)(result & 0xFFFFu);
                return code != 0;
            }
            code = 0;
            return false;
        }

        internal static string NormalizeDiagnostic(string message)
        {
            // Python can include an OS-localized explanation after a WinError code.
            // Keep the numeric code and show its English Windows explanation instead.
            return Regex.Replace(message ?? "", @"\[WinError (\d+)\][^\r\n]*", delegate(Match match)
            {
                int code;
                if (!Int32.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out code)) return match.Value;
                return "[WinError " + code.ToString(CultureInfo.InvariantCulture) + "] " + WindowsErrorMessage(code);
            }, RegexOptions.IgnoreCase);
        }

        internal static string WindowsErrorMessage(int code)
        {
            try
            {
                StringBuilder message = new StringBuilder(2048);
                // Request English for this message only; do not change Windows settings.
                if (FormatMessage(0x00001000 | 0x00000200, IntPtr.Zero, unchecked((uint)code), 0x0409,
                    message, message.Capacity, IntPtr.Zero) != 0)
                    return message.ToString().Trim();
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            switch (code)
            {
                case 2: return "The file was not found.";
                case 3: return "The path was not found.";
                case 5: return "Access is denied.";
                case 32: return "The file is in use by another process.";
                case 53: return "The network path was not found.";
                case 87: return "The parameter is incorrect.";
                case 112: return "There is not enough free disk space.";
                case 206: return "The path or file name is too long.";
                case 267: return "The directory name is invalid.";
                case 995:
                case 1223: return "The operation was canceled.";
                case 577:
                case 1260:
                case 4551: return "Windows application control blocked this program.";
                default: return "Windows error " + code.ToString(CultureInfo.InvariantCulture) + ".";
            }
        }

        [DllImport("kernel32.dll", EntryPoint = "FormatMessageW", CharSet = CharSet.Unicode)]
        private static extern int FormatMessage(uint flags, IntPtr source, uint messageId, uint languageId,
            StringBuilder buffer, int size, IntPtr arguments);
    }
}
