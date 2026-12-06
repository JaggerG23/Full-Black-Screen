using System;
using System.Windows.Forms;

namespace MonitorBlackout
{
    public sealed class HotkeyWindow : NativeWindow, IDisposable
    {
        private const int HotkeyId = 0x4D42;
        private bool _isRegistered;
        private bool _disposed;

        public event EventHandler HotkeyPressed;

        public HotkeyWindow()
        {
            CreateHandle(new CreateParams());
        }

        public bool IsRegistered
        {
            get { return _isRegistered; }
        }

        public bool RegisterCtrlAltB()
        {
            if (_disposed)
            {
                return false;
            }

            if (_isRegistered)
            {
                return true;
            }

            if (Handle == IntPtr.Zero)
            {
                CreateHandle(new CreateParams());
            }

            bool ok = NativeMethods.RegisterHotKey(
                Handle,
                HotkeyId,
                NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT,
                NativeMethods.VK_B);

            _isRegistered = ok;
            return ok;
        }

        public void Unregister()
        {
            if (_isRegistered && Handle != IntPtr.Zero)
            {
                NativeMethods.UnregisterHotKey(Handle, HotkeyId);
            }
            _isRegistered = false;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_HOTKEY && m.WParam == new IntPtr(HotkeyId))
            {
                EventHandler handler = HotkeyPressed;
                if (handler != null)
                {
                    handler(this, EventArgs.Empty);
                }
            }

            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            Unregister();
            if (Handle != IntPtr.Zero)
            {
                DestroyHandle();
            }
        }
    }
}
