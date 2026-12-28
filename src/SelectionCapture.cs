using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace EnglishReader
{
    internal sealed class ClipboardSnapshot : IDisposable
    {
        private int _attempts = 6;

        public bool WasEmpty { get; private set; }
        public bool HasText { get; private set; }
        public string Text { get; private set; }
        public bool HasRtf { get; private set; }
        public string Rtf { get; private set; }
        public bool HasImage { get; private set; }
        public Bitmap Image { get; private set; }
        public bool HasFiles { get; private set; }
        public string[] Files { get; private set; }

        public ClipboardSnapshot()
        {
            Text = "";
            Rtf = "";
        }

        public bool Capture()
        {
            for (int attempt = 0; attempt < _attempts; attempt++)
            {
                try
                {
                    Reset();
                    if (Clipboard.ContainsText(TextDataFormat.UnicodeText))
                    {
                        string text = Clipboard.GetText(TextDataFormat.UnicodeText);
                        if (text != null)
                        {
                            Text = text;
                            HasText = true;
                        }
                    }
                    try
                    {
                        if (Clipboard.ContainsData(DataFormats.Rtf))
                        {
                            string rtf = Clipboard.GetData(DataFormats.Rtf) as string;
                            if (!string.IsNullOrEmpty(rtf))
                            {
                                Rtf = rtf;
                                HasRtf = true;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn("Clipboard snapshot: RTF skipped; type=" + ex.GetType().Name);
                    }
                    try
                    {
                        if (Clipboard.ContainsImage())
                        {
                            using (Image img = Clipboard.GetImage())
                            {
                                if (img != null)
                                {
                                    Image = new Bitmap(img);
                                    HasImage = true;
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn("Clipboard snapshot: image skipped; type=" + ex.GetType().Name);
                    }
                    try
                    {
                        if (Clipboard.ContainsFileDropList())
                        {
                            System.Collections.Specialized.StringCollection list = Clipboard.GetFileDropList();
                            if (list != null && list.Count > 0)
                            {
                                Files = new string[list.Count];
                                list.CopyTo(Files, 0);
                                HasFiles = true;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn("Clipboard snapshot: file list skipped; type=" + ex.GetType().Name);
                    }
                    WasEmpty = !HasText && !HasRtf && !HasImage && !HasFiles;
                    return true;
                }
                catch (ExternalException)
                {
                    Reset();
                    Thread.Sleep(40 + attempt * 45);
                }
                catch (Exception ex)
                {
                    Logger.Warn("Clipboard snapshot: failed; type=" + ex.GetType().Name + "; detail=" + ex.Message);
                    Reset();
                    return false;
                }
            }
            return false;
        }

        private void Reset()
        {
            WasEmpty = false;
            HasText = false;
            Text = "";
            HasRtf = false;
            Rtf = "";
            HasImage = false;
            if (Image != null)
            {
                try { Image.Dispose(); } catch { }
                Image = null;
            }
            HasFiles = false;
            Files = null;
        }

        public bool Restore()
        {
            if (WasEmpty)
            {
                for (int attempt = 0; attempt < _attempts; attempt++)
                {
                    try
                    {
                        Clipboard.Clear();
                        return true;
                    }
                    catch (ExternalException)
                    {
                        Thread.Sleep(40 + attempt * 45);
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn("Clipboard restore: clear failed; detail=" + ex.Message);
                        return false;
                    }
                }
                Logger.Warn("Clipboard restore: clipboard busy; original empty state not restored");
                return false;
            }
            try
            {
                DataObject data = new DataObject();
                bool hasAny = false;
                if (HasText && Text != null)
                {
                    data.SetData(DataFormats.UnicodeText, true, Text);
                    hasAny = true;
                }
                if (HasRtf && Rtf != null)
                {
                    try
                    {
                        data.SetData(DataFormats.Rtf, true, Rtf);
                        hasAny = true;
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn("Clipboard restore: RTF skipped; type=" + ex.GetType().Name);
                    }
                }
                if (HasImage && Image != null)
                {
                    try
                    {
                        data.SetData(DataFormats.Bitmap, true, Image);
                        hasAny = true;
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn("Clipboard restore: image skipped; type=" + ex.GetType().Name);
                    }
                }
                if (HasFiles && Files != null)
                {
                    try
                    {
                        data.SetData(DataFormats.FileDrop, true, Files);
                        hasAny = true;
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn("Clipboard restore: file list skipped; type=" + ex.GetType().Name);
                    }
                }
                if (!hasAny)
                {
                    Clipboard.Clear();
                    return true;
                }
                Clipboard.SetDataObject(data, true, 5, 60);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Warn("Clipboard restore: failed; type=" + ex.GetType().Name + "; detail=" + ex.Message);
                return false;
            }
        }

        public void Dispose()
        {
            Reset();
        }
    }

    internal static class CaptureService
    {
        public static void CaptureAsync(Action<CaptureOutcome> callback)
        {
            Thread worker = new Thread(delegate()
            {
                CaptureOutcome outcome;
                try
                {
                    outcome = CaptureSelection();
                }
                catch (Exception ex)
                {
                    Logger.Warn("Capture: unexpected failure; type=" + ex.GetType().Name + "; detail=" + ex.Message);
                    outcome = Failure(CaptureFailure.Error, "读取选区时出现异常，请重试。");
                }
                try { callback(outcome); }
                catch (Exception ex) { Logger.Error("Capture callback: " + ex.Message); }
            });
            worker.IsBackground = true;
            worker.Name = "EnglishReader.SelectionCapture";
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }

        private static CaptureOutcome Failure(CaptureFailure failure, string message)
        {
            CaptureOutcome outcome = new CaptureOutcome();
            outcome.Success = false;
            outcome.Failure = failure;
            outcome.Message = message;
            return outcome;
        }

        private static string TryReadUnicodeText()
        {
            try
            {
                if (Clipboard.ContainsText(TextDataFormat.UnicodeText))
                    return Clipboard.GetText(TextDataFormat.UnicodeText);
            }
            catch (ExternalException)
            {
                // Another process is using the clipboard; poll again.
            }
            catch (Exception)
            {
            }
            return null;
        }

        private static void SendCtrlC()
        {
            try
            {
                NativeMethods.keybd_event(NativeMethods.VK_CONTROL, 0, 0, UIntPtr.Zero);
                Thread.Sleep(14);
                NativeMethods.keybd_event(NativeMethods.VK_C, 0, 0, UIntPtr.Zero);
                Thread.Sleep(24);
                NativeMethods.keybd_event(NativeMethods.VK_C, 0, NativeMethods.KEYEVENTF_KEYUP, UIntPtr.Zero);
                Thread.Sleep(12);
            }
            finally
            {
                NativeMethods.keybd_event(NativeMethods.VK_CONTROL, 0, NativeMethods.KEYEVENTF_KEYUP, UIntPtr.Zero);
            }
        }

        private static CaptureOutcome CaptureSelection()
        {
            ClipboardSnapshot snapshot = new ClipboardSnapshot();
            if (!snapshot.Capture())
            {
                Logger.Info("Capture: could not snapshot clipboard (busy/unavailable)");
                snapshot.Dispose();
                return Failure(CaptureFailure.ClipboardBusy, "剪贴板暂时被其他程序占用，请稍后重试。");
            }
            try
            {
                uint before = NativeMethods.GetClipboardSequenceNumber();
                SendCtrlC();
                uint after = before;
                bool changed = false;
                string captured = null;
                Stopwatch watch = Stopwatch.StartNew();
                while (watch.ElapsedMilliseconds < 900)
                {
                    uint sequence = NativeMethods.GetClipboardSequenceNumber();
                    if (sequence != before)
                    {
                        changed = true;
                        after = sequence;
                        string text = TryReadUnicodeText();
                        if (!string.IsNullOrEmpty(text))
                        {
                            captured = text;
                            break;
                        }
                    }
                    Thread.Sleep(15);
                }
                if (!changed)
                {
                    Logger.Info("Capture: no clipboard change after Ctrl+C");
                    return Failure(CaptureFailure.NoText, "没有读到选中文字，请先选中英文再试。");
                }
                if (string.IsNullOrEmpty(captured))
                {
                    Logger.Info("Capture: clipboard changed but contained no Unicode text");
                    if (NativeMethods.GetClipboardSequenceNumber() == after) snapshot.Restore();
                    return Failure(CaptureFailure.NoText, "没有读到文本选区，请选择英文后再试。");
                }
                uint current = NativeMethods.GetClipboardSequenceNumber();
                if (current == after)
                {
                    bool restored = snapshot.Restore();
                    Logger.Info("Capture: ok; chars=" + captured.Length.ToString() + "; clipboardRestored=" + (restored ? "true" : "false"));
                }
                else
                {
                    Logger.Info("Capture: ok; chars=" + captured.Length.ToString() + "; clipboard changed by another app, not restored");
                }
                CaptureOutcome outcome = new CaptureOutcome();
                outcome.Success = true;
                outcome.Text = captured;
                return outcome;
            }
            finally
            {
                snapshot.Dispose();
            }
        }
    }
}
