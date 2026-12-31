using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace EnglishReader
{
    // Detects the Windows screenshot UI before automatic selection capture starts.
    // The Snipping Tool overlay can be a XAML window whose process is an app package
    // host, so both the visible top-level windows and the foreground window are checked.
    internal static class ScreenshotToolGuard
    {
        private static readonly string[] ScreenshotProcessNames = new string[]
        {
            "SnippingTool", "ScreenClippingHost", "ScreenSketch", "SnipAndSketch"
        };

        private static readonly string[] ScreenshotWindowClasses = new string[]
        {
            "SnipOverlayRootWindow"
        };

        public static bool IsScreenshotProcessName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            string normalized = name.Trim();
            if (normalized.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                normalized = normalized.Substring(0, normalized.Length - 4);
            for (int i = 0; i < ScreenshotProcessNames.Length; i++)
            {
                if (string.Equals(normalized, ScreenshotProcessNames[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public static bool IsScreenshotWindowClass(string className)
        {
            if (string.IsNullOrWhiteSpace(className)) return false;
            for (int i = 0; i < ScreenshotWindowClasses.Length; i++)
            {
                if (string.Equals(className.Trim(), ScreenshotWindowClasses[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public static bool IsScreenshotActive()
        {
            IntPtr foreground = NativeMethods.GetForegroundWindow();
            if (foreground != IntPtr.Zero && IsScreenshotWindow(foreground)) return true;

            bool active = false;
            NativeMethods.EnumWindowsProc callback = delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (active) return false;
                if (!NativeMethods.IsWindowVisible(hWnd)) return true;
                if (NativeMethods.IsIconic(hWnd)) return true;
                if (IsScreenshotWindow(hWnd))
                {
                    active = true;
                    return false;
                }
                return true;
            };
            NativeMethods.EnumWindows(callback, IntPtr.Zero);
            GC.KeepAlive(callback);
            return active;
        }

        private static bool IsScreenshotWindow(IntPtr hWnd)
        {
            try
            {
                StringBuilder className = new StringBuilder(160);
                int length = NativeMethods.GetClassName(hWnd, className, className.Capacity);
                if (length > 0 && IsScreenshotWindowClass(className.ToString())) return true;

                uint processId;
                NativeMethods.GetWindowThreadProcessId(hWnd, out processId);
                if (processId == 0) return false;
                using (Process process = Process.GetProcessById((int)processId))
                {
                    return IsScreenshotProcessName(process.ProcessName);
                }
            }
            catch
            {
                return false;
            }
        }
    }

    // Inspects clipboard content without assuming every image producer registers the
    // same formats. Failures are reported as "image present" so callers do not restore
    // old clipboard content when the current formats cannot be verified.
    internal static class ClipboardGuard
    {
        public static bool IsImageFormatName(string format)
        {
            if (string.IsNullOrWhiteSpace(format)) return false;
            string normalized = format.Trim();
            return normalized.Equals("Bitmap", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("DeviceIndependentBitmap", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("DIBV5", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("Format17", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("PNG", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("image/png", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("TIFF", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("image/tiff", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("JFIF", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("JPEG", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("image/jpeg", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("GIF", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("image/gif", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("image/bmp", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("WindowsMetafile", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("EnhancedMetafile", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsImagePresent()
        {
            try
            {
                IDataObject data = Clipboard.GetDataObject();
                if (data == null) return true;
                string[] formats = data.GetFormats(false);
                if (formats != null)
                {
                    for (int i = 0; i < formats.Length; i++)
                    {
                        if (IsImageFormatName(formats[i])) return true;
                    }
                }
                return Clipboard.ContainsImage();
            }
            catch (ExternalException ex)
            {
                Logger.Warn("Clipboard guard: could not inspect formats; type=" + ex.GetType().Name);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Warn("Clipboard guard: could not inspect formats; type=" + ex.GetType().Name + "; detail=" + ex.Message);
                return true;
            }
        }
    }
}
