using System;
using System.Text;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

/// <summary>Acceptance helper: posts the app's own WM_HOTKEY message without touching other applications.</summary>
internal static class HotkeyTrigger
{
    private delegate bool EnumProc(IntPtr hwnd, IntPtr lparam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr lparam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int length);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wparam, IntPtr lparam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int length);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc proc, IntPtr lparam);
    private struct RECT { public int Left, Top, Right, Bottom; }

    private static int Main()
    {
        Process[] processes = Process.GetProcessesByName("EnglishReader");
        if (processes.Length != 1) { Console.Error.WriteLine("Expected exactly one reader process."); return 2; }
        uint target = (uint)processes[0].Id;
        int sent = 0;
        EnumWindows(delegate(IntPtr hwnd, IntPtr unused)
        {
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid != target || IsWindowVisible(hwnd)) return true;
            StringBuilder name = new StringBuilder(256);
            GetClassName(hwnd, name, name.Capacity);
            if (name.ToString().StartsWith("WindowsForms10.Window.0."))
            {
                if (PostMessage(hwnd, 0x0312, (IntPtr)0xE001, IntPtr.Zero)) sent++;
            }
            return true;
        }, IntPtr.Zero);
        Console.WriteLine("Hotkey messages posted: " + sent);
        Thread.Sleep(650);
        EnumWindows(delegate(IntPtr hwnd, IntPtr unused)
        {
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid != target) return true;
            StringBuilder title = new StringBuilder(256);
            GetWindowText(hwnd, title, title.Capacity);
            RECT rect;
            GetWindowRect(hwnd, out rect);
            if (title.ToString() == "EnglishReader 朗读卡片" || IsWindowVisible(hwnd))
            {
                Console.WriteLine("Window visible=" + IsWindowVisible(hwnd) + " title=[" + title + "] rect=" + rect.Left + "," + rect.Top + "," + rect.Right + "," + rect.Bottom);
                EnumChildWindows(hwnd, delegate(IntPtr child, IntPtr childUnused)
                {
                    RECT cr;
                    GetWindowRect(child, out cr);
                    StringBuilder childTitle = new StringBuilder(128);
                    GetWindowText(child, childTitle, childTitle.Capacity);
                    Console.WriteLine("  Child visible=" + IsWindowVisible(child) + " text=[" + childTitle + "] rect=" + cr.Left + "," + cr.Top + "," + cr.Right + "," + cr.Bottom);
                    return true;
                }, IntPtr.Zero);
            }
            return true;
        }, IntPtr.Zero);
        return sent > 0 ? 0 : 3;
    }
}
