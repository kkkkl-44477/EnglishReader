using System;
using System.Windows.Forms;

namespace EnglishReader
{
    /// <summary>Acceptance-only host that displays the real SettingsForm without modifying saved settings.</summary>
    internal static class SettingsPreview
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            AppConfig config = new AppConfig();
            SpeechService speech = new SpeechService();
            using (SettingsForm form = new SettingsForm(
                config,
                speech.GetVoices(),
                delegate(bool save) { return null; },
                delegate(AppConfig candidate) { return "设置已应用到本次预览"; },
                delegate(AppConfig candidate) { return null; },
                TrayIconFactory.Create()))
            {
                Application.Run(form);
            }
        }
    }
}
