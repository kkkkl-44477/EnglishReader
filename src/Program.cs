using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace EnglishReader
{
    internal static class Program
    {
        private const string SingleInstanceName = "Local\\EnglishReader.Tray.SingleInstance";

        [STAThread]
        private static void Main(string[] args)
        {
            string exePath = Path.GetFullPath(Application.ExecutablePath);
            string baseDir = Path.GetDirectoryName(exePath);
            string dataDir = Path.Combine(baseDir, "data");
            try
            {
                Directory.CreateDirectory(dataDir);
                Logger.Initialize(Path.Combine(dataDir, "logs"));
            }
            catch
            {
                // If the data directory is unavailable, the context will report the failure below.
            }

            bool createdNew;
            using (Mutex singleInstance = new Mutex(true, SingleInstanceName, out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show(
                        "EnglishReader 已在运行，请查看桌面右下角通知区域中的羽毛笔图标。",
                        "EnglishReader",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    Logger.Error("UI thread exception: " + e.Exception);
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
                {
                    Logger.Error("Unhandled exception: " + e.ExceptionObject);
                };

                try
                {
                    using (TrayApplicationContext context = new TrayApplicationContext(dataDir, exePath))
                    {
                        Application.Run(context);
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error("Fatal startup error: " + ex);
                    MessageBox.Show(
                        "EnglishReader 启动失败：" + ex.Message + "\n\n详细信息已写入程序目录下的 data\\logs\\english-reader.log。",
                        "EnglishReader",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
                finally
                {
                    try { singleInstance.ReleaseMutex(); } catch { }
                }
            }
        }
    }
}
