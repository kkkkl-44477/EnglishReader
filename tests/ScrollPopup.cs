using System;
using System.Text;
using System.Runtime.InteropServices;

/// <summary>Acceptance helper: delivers mouse-wheel messages to the reader's own popup.</summary>
internal static class ScrollPopup
{
    private delegate bool EnumProc(IntPtr hwnd, IntPtr lparam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr lparam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int length);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wparam, IntPtr lparam);
    private struct RECT { public int Left, Top, Right, Bottom; }

    private static int Main(string[] args)
    {
        bool up = args.Length > 0 && args[0] == "up";
        int count = args.Length > 1 ? int.Parse(args[1]) : 5;
        IntPtr target = IntPtr.Zero;
        RECT bounds = new RECT();
        EnumWindows(delegate(IntPtr hwnd, IntPtr unused)
        {
            if (!IsWindowVisible(hwnd)) return true;
            StringBuilder title = new StringBuilder(128);
            GetWindowText(hwnd, title, title.Capacity);
            if (title.ToString() == "EnglishReader 朗读卡片") { target = hwnd; GetWindowRect(hwnd, out bounds); return false; }
            return true;
        }, IntPtr.Zero);
        if (target == IntPtr.Zero) { Console.WriteLine("No visible reading card."); return 2; }
        int delta = up ? 120 : -120;
        int x = bounds.Left + 150;
        int y = bounds.Top + 200;
        IntPtr wparam = (IntPtr)(delta << 16);
        IntPtr lparam = (IntPtr)((y << 16) | (x & 0xffff));
        for (int i = 0; i < count; i++) PostMessage(target, 0x020A, wparam, lparam);
        Console.WriteLine("Posted " + count + " wheel messages (" + (up ? "up" : "down") + ") to " + target.ToString("X"));
        return 0;
    }
}
