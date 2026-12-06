using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace MonitorBlackout
{
    public sealed class BlackoutOverlayForm : Form
    {
        // Valid 1x1 32bpp transparent .cur file (70 bytes):
        // ICONDIR (6) + ICONDIRENTRY (16) + BITMAPINFOHEADER (40) + XOR (4) + AND (4)
        private static readonly byte[] TransparentCursorBytes = new byte[]
        {
            // ICONDIR: idReserved=0, idType=2 (CUR), idCount=1
            0x00, 0x00, 0x02, 0x00, 0x01, 0x00,
            // ICONDIRENTRY: width=1, height=1, colorCount=0, reserved=0, hotspotX=0, hotspotY=0, bytesInRes=48, imageOffset=22
            0x01, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x30, 0x00, 0x00, 0x00, 0x16, 0x00, 0x00, 0x00,
            // BITMAPINFOHEADER: biSize=40, biWidth=1, biHeight=2, biPlanes=1, biBitCount=32, biCompression=0, biSizeImage=8, rest=0
            0x28, 0x00, 0x00, 0x00,
            0x01, 0x00, 0x00, 0x00,
            0x02, 0x00, 0x00, 0x00,
            0x01, 0x00,
            0x20, 0x00,
            0x00, 0x00, 0x00, 0x00,
            0x08, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00,
            // XOR pixel (1x1 BGRA = 0,0,0,0)
            0x00, 0x00, 0x00, 0x00,
            // AND mask (1 bit = 1 for transparent, padded to 4-byte row)
            0x80, 0x00, 0x00, 0x00
        };

        private Rectangle _targetBounds;
        private bool _hideCursor;
        private bool _allowDismiss;
        private Cursor _hiddenCursor;
        private bool _applyingBounds;

        public event EventHandler DismissRequested;

        public BlackoutOverlayForm(Rectangle targetBounds, bool hideCursor, bool allowDismiss)
        {
            _targetBounds = targetBounds;
            _hideCursor = hideCursor;
            _allowDismiss = allowDismiss;

            FormBorderStyle = FormBorderStyle.None;
            BackColor = Color.Black;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            KeyPreview = true;
            Bounds = targetBounds;

            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);
            ApplyCursor();
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TOPMOST;
                return cp;
            }
        }

        public void UpdateOptions(Rectangle targetBounds, bool hideCursor, bool allowDismiss)
        {
            _targetBounds = targetBounds;
            _hideCursor = hideCursor;
            _allowDismiss = allowDismiss;
            ApplyCursor();
            ApplyTargetBounds();
        }

        public void ApplyTargetBounds()
        {
            if (IsDisposed || !IsHandleCreated || _applyingBounds)
            {
                return;
            }

            _applyingBounds = true;
            try
            {
                NativeMethods.SetWindowPos(
                    Handle,
                    NativeMethods.HWND_TOPMOST,
                    _targetBounds.Left,
                    _targetBounds.Top,
                    _targetBounds.Width,
                    _targetBounds.Height,
                    NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
            }
            finally
            {
                _applyingBounds = false;
            }
        }

        public void ReassertTopMost()
        {
            ApplyTargetBounds();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyTargetBounds();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ApplyTargetBounds();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Color.Black);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (_allowDismiss && e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                RaiseDismissRequested();
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (_allowDismiss)
            {
                RaiseDismissRequested();
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_DPICHANGED)
            {
                // Ignore Windows's DPI-scaled suggested rect so mixed-DPI monitors stay covered edge-to-edge.
                ApplyTargetBounds();
                m.Result = IntPtr.Zero;
                return;
            }

            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeHiddenCursor();
            }
            base.Dispose(disposing);
        }

        private void ApplyCursor()
        {
            if (_hideCursor)
            {
                if (_hiddenCursor == null)
                {
                    _hiddenCursor = CreateTransparentCursor();
                }
                Cursor = _hiddenCursor != null ? _hiddenCursor : Cursors.Default;
            }
            else
            {
                Cursor = Cursors.Default;
                DisposeHiddenCursor();
            }
        }

        private void DisposeHiddenCursor()
        {
            if (_hiddenCursor != null)
            {
                if (!IsDisposed)
                {
                    Cursor = Cursors.Default;
                }
                _hiddenCursor.Dispose();
                _hiddenCursor = null;
            }
        }

        private static Cursor CreateTransparentCursor()
        {
            try
            {
                using (MemoryStream ms = new MemoryStream(TransparentCursorBytes))
                {
                    return new Cursor(ms);
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        private void RaiseDismissRequested()
        {
            EventHandler handler = DismissRequested;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }
    }
}
