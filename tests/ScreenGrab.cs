using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

/// <summary>Acceptance helper: captures the actual desktop, including layered topmost windows.</summary>
internal static class ScreenGrab
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length < 1) { Console.Error.WriteLine("Usage: ScreenGrab out.png [x y w h]"); return 2; }
        Rectangle area = args.Length == 5
            ? new Rectangle(int.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]), int.Parse(args[4]))
            : SystemInformation.VirtualScreen;
        using (Bitmap bitmap = new Bitmap(area.Width, area.Height, PixelFormat.Format24bppRgb))
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(area.Left, area.Top, 0, 0, bitmap.Size, CopyPixelOperation.SourceCopy);
            bitmap.Save(args[0], ImageFormat.Png);
        }
        Console.WriteLine("Captured " + area.Width + "x" + area.Height + " at " + area.Left + "," + area.Top);
        return 0;
    }
}
