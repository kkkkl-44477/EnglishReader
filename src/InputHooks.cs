using System;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace EnglishReader
{
    internal sealed class MessageWindow : NativeWindow, IDisposable
    {
        public const int HotkeyId = 0xE001;
        private bool _disposed;

        public event EventHandler HotkeyPressed;

        public MessageWindow()
        {
            CreateHandle(new CreateParams());
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
            {
                EventHandler handler = HotkeyPressed;
                if (handler != null)
                {
                    try { handler(this, EventArgs.Empty); }
                    catch (Exception ex) { Logger.Error("Hotkey handler failed: " + ex.Message); }
                }
                return;
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { DestroyHandle(); } catch { }
        }
    }

    /// <summary>
    /// Passive low-level mouse observer. It never blocks input. A double-click or a drag
    /// (both button-ups) is reported as an auto-read candidate; text validation and the
    /// short debounce happen later.
    /// </summary>
    internal sealed class LowLevelMouseHook : IDisposable
    {
        private readonly NativeMethods.HookProc _proc;
        private IntPtr _hook;
        private bool _disposed;
        private bool _buttonDown;
        private bool _dragged;
        private bool _secondClick;
        private bool _hadDown;
        private Point _downPoint;
        private Point _lastDownPoint;
        private uint _lastDownTime;
        private int _dragWidth;
        private int _dragHeight;
        private int _doubleWidth;
        private int _doubleHeight;
        private uint _doubleTime;

        public event Action<Point> AutoCandidate;

        public LowLevelMouseHook()
        {
            _proc = new NativeMethods.HookProc(HookCallback);
            _dragWidth = Math.Max(4, NativeMethods.GetSystemMetrics(NativeMethods.SM_CXDRAG));
            _dragHeight = Math.Max(4, NativeMethods.GetSystemMetrics(NativeMethods.SM_CYDRAG));
            _doubleWidth = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXDOUBLECLK);
            if (_doubleWidth <= 0) _doubleWidth = 4;
            _doubleHeight = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYDOUBLECLK);
            if (_doubleHeight <= 0) _doubleHeight = 4;
            _doubleTime = NativeMethods.GetDoubleClickTime();
            if (_doubleTime == 0) _doubleTime = 500;
            IntPtr module = NativeMethods.GetModuleHandle(null);
            _hook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _proc, module, 0);
            if (_hook == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法安装鼠标观察钩子");
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                try
                {
                    int message = wParam.ToInt32();
                    if (message == NativeMethods.WM_LBUTTONDOWN || message == NativeMethods.WM_MOUSEMOVE || message == NativeMethods.WM_LBUTTONUP)
                    {
                        NativeMethods.MSLLHOOKSTRUCT info = (NativeMethods.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(NativeMethods.MSLLHOOKSTRUCT));
                        if (message == NativeMethods.WM_LBUTTONDOWN) OnLeftDown(info.pt, info.time);
                        else if (message == NativeMethods.WM_MOUSEMOVE) OnMouseMove(info.pt);
                        else OnLeftUp(info.pt, info.time);
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn("Mouse hook callback failed: " + ex.Message);
                }
            }
            return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        private void OnLeftDown(NativeMethods.POINT point, uint time)
        {
            uint elapsed = unchecked(time - _lastDownTime);
            bool near = Math.Abs(point.X - _lastDownPoint.X) <= _doubleWidth && Math.Abs(point.Y - _lastDownPoint.Y) <= _doubleHeight;
            bool isSecond = _hadDown && elapsed <= _doubleTime && near;
            _hadDown = true;
            _lastDownPoint = new Point(point.X, point.Y);
            _lastDownTime = time;
            _buttonDown = true;
            _dragged = false;
            _secondClick = isSecond;
            _downPoint = new Point(point.X, point.Y);
        }

        private void OnMouseMove(NativeMethods.POINT point)
        {
            if (!_buttonDown || _dragged) return;
            if (Math.Abs(point.X - _downPoint.X) > _dragWidth || Math.Abs(point.Y - _downPoint.Y) > _dragHeight)
                _dragged = true;
        }

        private void OnLeftUp(NativeMethods.POINT point, uint time)
        {
            if (!_buttonDown) return;
            _buttonDown = false;
            bool candidate = _dragged || _secondClick;
            _secondClick = false;
            _dragged = false;
            if (!candidate) return;
            Action<Point> handler = AutoCandidate;
            if (handler != null) handler(new Point(point.X, point.Y));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_hook != IntPtr.Zero)
            {
                try { NativeMethods.UnhookWindowsHookEx(_hook); } catch { }
                _hook = IntPtr.Zero;
            }
        }
    }

    /// <summary>
    /// Passive Esc observer used to stop playback. The key is never swallowed.
    /// </summary>
    internal sealed class LowLevelKeyboardHook : IDisposable
    {
        private readonly NativeMethods.HookProc _proc;
        private IntPtr _hook;
        private bool _disposed;

        public event Action EscapePressed;

        public LowLevelKeyboardHook()
        {
            _proc = new NativeMethods.HookProc(HookCallback);
            IntPtr module = NativeMethods.GetModuleHandle(null);
            _hook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _proc, module, 0);
            if (_hook == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法安装键盘观察钩子");
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                try
                {
                    int message = wParam.ToInt32();
                    if (message == NativeMethods.WM_KEYDOWN || message == NativeMethods.WM_SYSKEYDOWN)
                    {
                        NativeMethods.KBDLLHOOKSTRUCT info = (NativeMethods.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(NativeMethods.KBDLLHOOKSTRUCT));
                        if (info.vkCode == NativeMethods.VK_ESCAPE)
                        {
                            Action handler = EscapePressed;
                            if (handler != null) handler();
                        }
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn("Keyboard hook callback failed: " + ex.Message);
                }
            }
            return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_hook != IntPtr.Zero)
            {
                try { NativeMethods.UnhookWindowsHookEx(_hook); } catch { }
                _hook = IntPtr.Zero;
            }
        }
    }
}
