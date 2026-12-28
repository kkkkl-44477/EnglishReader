using System;
using System.Drawing;
using System.Windows.Forms;

// A small foreground editor used only during local acceptance testing. It gives the
// real reader a real application to copy a selection from.
internal static class UiFixture
{
    [STAThread]
    private static void Main(string[] args)
    {
        string mode = args.Length > 0 ? args[0] : "word";
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Form form = new Form();
        form.Text = "EnglishReader 验收文本";
        form.StartPosition = FormStartPosition.CenterScreen;
        form.ClientSize = new Size(820, 330);
        form.BackColor = Color.White;
        Label label = new Label();
        label.AutoSize = false;
        label.Dock = DockStyle.Top;
        label.Height = 36;
        label.Padding = new Padding(14, 10, 14, 0);
        label.Font = new Font("Microsoft YaHei UI", 9.5f);
        label.ForeColor = Color.FromArgb(71, 85, 105);
        label.Text = "验收文本窗口 — 蓝色高亮是当前选区";
        form.Controls.Add(label);
        RichTextBox box = new RichTextBox();
        box.Dock = DockStyle.Fill;
        box.BorderStyle = BorderStyle.None;
        box.BackColor = Color.FromArgb(248, 250, 252);
        box.ForeColor = Color.FromArgb(15, 23, 42);
        box.Font = new Font("Georgia", 18f);
        box.HideSelection = false;
        box.DetectUrls = false;
        EventHandler showSelection = delegate
        {
            string picked = box.SelectedText.Replace("\r", " ").Replace("\n", " ");
            if (picked.Length > 56) picked = picked.Substring(0, 56) + "…";
            label.Text = "验收文本窗口 — 当前选区 [" + box.SelectionStart + "+" + box.SelectionLength + "]：" + picked;
        };
        box.SelectionChanged += showSelection;
        string text;
        string selected;
        if (mode == "sentence")
        {
            text = "Small steps every day can lead to remarkable results.\r\n\r\nA second paragraph is here for context.";
            selected = "Small steps every day can lead to remarkable results.";
        }
        else if (mode == "mixed")
        {
            text = "This 中文 mixed selection should not be read aloud.";
            selected = "This 中文";
        }
        else
        {
            text = "Serendipity is a lovely word.\r\n\r\nReading in context helps you remember it.";
            selected = "Serendipity";
        }
        box.Text = text;
        form.Controls.Add(box);
        box.BringToFront();
        form.Shown += delegate
        {
            form.Activate();
            box.Focus();
            int start = box.Text.IndexOf(selected, StringComparison.Ordinal);
            if (start >= 0) box.Select(start, selected.Length);
            else box.Select(0, 0);
            box.SelectionBackColor = Color.FromArgb(191, 219, 254);
            showSelection(null, EventArgs.Empty);
        };
        Application.Run(form);
    }
}
