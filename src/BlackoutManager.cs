using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace MonitorBlackout
{
    public sealed class BlackoutManager : IDisposable
    {
        private readonly List<BlackoutOverlayForm> _overlays;
        private readonly List<IdentifyBadgeForm> _identifyBadges;
        private Timer _identifyTimer;
        private bool _disposed;

        public event EventHandler DismissRequested;

        public BlackoutManager()
        {
            _overlays = new List<BlackoutOverlayForm>();
            _identifyBadges = new List<IdentifyBadgeForm>();
        }

        public bool IsBlackoutActive
        {
            get { return _overlays.Count > 0; }
        }

        public int ActiveOverlayCount
        {
            get { return _overlays.Count; }
        }

        public void Activate(List<MonitorInfoItem> targets, bool hideCursor, bool allowDismiss)
        {
            if (_disposed)
            {
                return;
            }

            Deactivate();

            if (targets == null || targets.Count == 0)
            {
                return;
            }

            for (int i = 0; i < targets.Count; i++)
            {
                MonitorInfoItem target = targets[i];
                if (target == null || target.Bounds.Width <= 0 || target.Bounds.Height <= 0)
                {
                    continue;
                }

                BlackoutOverlayForm overlay = new BlackoutOverlayForm(target.Bounds, hideCursor, allowDismiss);
                overlay.DismissRequested += OnOverlayDismissRequested;
                _overlays.Add(overlay);
                overlay.Show();
                overlay.ApplyTargetBounds();
            }
        }

        public void Deactivate()
        {
            for (int i = _overlays.Count - 1; i >= 0; i--)
            {
                BlackoutOverlayForm overlay = _overlays[i];
                overlay.DismissRequested -= OnOverlayDismissRequested;
                if (!overlay.IsDisposed)
                {
                    overlay.Close();
                    overlay.Dispose();
                }
            }
            _overlays.Clear();
        }

        public void RefreshOverlays(List<MonitorInfoItem> targets, bool hideCursor, bool allowDismiss)
        {
            if (_disposed)
            {
                return;
            }

            if (targets == null || targets.Count == 0)
            {
                Deactivate();
                return;
            }

            List<MonitorInfoItem> validTargets = new List<MonitorInfoItem>();
            for (int i = 0; i < targets.Count; i++)
            {
                MonitorInfoItem item = targets[i];
                if (item != null && item.Bounds.Width > 0 && item.Bounds.Height > 0)
                {
                    validTargets.Add(item);
                }
            }

            if (validTargets.Count == 0)
            {
                Deactivate();
                return;
            }

            int commonCount = _overlays.Count < validTargets.Count ? _overlays.Count : validTargets.Count;
            for (int i = 0; i < commonCount; i++)
            {
                BlackoutOverlayForm existing = _overlays[i];
                if (!existing.IsDisposed)
                {
                    existing.UpdateOptions(validTargets[i].Bounds, hideCursor, allowDismiss);
                }
            }

            while (_overlays.Count > validTargets.Count)
            {
                int lastIndex = _overlays.Count - 1;
                BlackoutOverlayForm extra = _overlays[lastIndex];
                _overlays.RemoveAt(lastIndex);
                extra.DismissRequested -= OnOverlayDismissRequested;
                if (!extra.IsDisposed)
                {
                    extra.Close();
                    extra.Dispose();
                }
            }

            for (int i = commonCount; i < validTargets.Count; i++)
            {
                BlackoutOverlayForm overlay = new BlackoutOverlayForm(validTargets[i].Bounds, hideCursor, allowDismiss);
                overlay.DismissRequested += OnOverlayDismissRequested;
                _overlays.Add(overlay);
                overlay.Show();
                overlay.ApplyTargetBounds();
            }
        }

        public void ReassertTopMost()
        {
            if (_disposed)
            {
                return;
            }

            for (int i = 0; i < _overlays.Count; i++)
            {
                BlackoutOverlayForm overlay = _overlays[i];
                if (!overlay.IsDisposed)
                {
                    overlay.ReassertTopMost();
                }
            }
        }

        public void ShowIdentifyBadges(List<MonitorInfoItem> monitors, int durationMs)
        {
            if (_disposed)
            {
                return;
            }

            CloseIdentifyBadges();

            if (monitors == null || monitors.Count == 0)
            {
                return;
            }

            int timeout = durationMs > 0 ? durationMs : 2500;

            for (int i = 0; i < monitors.Count; i++)
            {
                MonitorInfoItem monitor = monitors[i];
                if (monitor == null || monitor.Bounds.Width <= 0 || monitor.Bounds.Height <= 0)
                {
                    continue;
                }

                IdentifyBadgeForm badge = new IdentifyBadgeForm(monitor);
                _identifyBadges.Add(badge);
                badge.Show();
                badge.ApplyCenteredBounds();
            }

            _identifyTimer = new Timer();
            _identifyTimer.Interval = timeout;
            _identifyTimer.Tick += OnIdentifyTimerTick;
            _identifyTimer.Start();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            CloseIdentifyBadges();
            Deactivate();
        }

        private void CloseIdentifyBadges()
        {
            if (_identifyTimer != null)
            {
                _identifyTimer.Stop();
                _identifyTimer.Tick -= OnIdentifyTimerTick;
                _identifyTimer.Dispose();
                _identifyTimer = null;
            }

            for (int i = _identifyBadges.Count - 1; i >= 0; i--)
            {
                IdentifyBadgeForm badge = _identifyBadges[i];
                if (!badge.IsDisposed)
                {
                    badge.Close();
                    badge.Dispose();
                }
            }
            _identifyBadges.Clear();
        }

        private void OnIdentifyTimerTick(object sender, EventArgs e)
        {
            CloseIdentifyBadges();
        }

        private void OnOverlayDismissRequested(object sender, EventArgs e)
        {
            EventHandler handler = DismissRequested;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        private sealed class IdentifyBadgeForm : Form
        {
            private readonly MonitorInfoItem _monitor;
            private readonly Rectangle _badgeBounds;

            public IdentifyBadgeForm(MonitorInfoItem monitor)
            {
                _monitor = monitor;

                int width = 200;
                int height = 150;
                int x = monitor.Bounds.Left + (monitor.Bounds.Width - width) / 2;
                int y = monitor.Bounds.Top + (monitor.Bounds.Height - height) / 2;
                _badgeBounds = new Rectangle(x, y, width, height);

                FormBorderStyle = FormBorderStyle.None;
                BackColor = Color.FromArgb(24, 27, 34);
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                TopMost = true;
                Bounds = _badgeBounds;

                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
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

            public void ApplyCenteredBounds()
            {
                if (IsDisposed || !IsHandleCreated)
                {
                    return;
                }

                NativeMethods.SetWindowPos(
                    Handle,
                    NativeMethods.HWND_TOPMOST,
                    _badgeBounds.Left,
                    _badgeBounds.Top,
                    _badgeBounds.Width,
                    _badgeBounds.Height,
                    NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
            }

            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                ApplyCenteredBounds();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);

                Rectangle rect = ClientRectangle;
                using (SolidBrush bgBrush = new SolidBrush(Color.FromArgb(24, 27, 34)))
                {
                    e.Graphics.FillRectangle(bgBrush, rect);
                }

                using (Pen borderPen = new Pen(Color.FromArgb(76, 141, 255), 3f))
                {
                    e.Graphics.DrawRectangle(borderPen, 1, 1, rect.Width - 3, rect.Height - 3);
                }

                using (StringFormat format = new StringFormat())
                {
                    format.Alignment = StringAlignment.Center;
                    format.LineAlignment = StringAlignment.Center;

                    using (Font numberFont = new Font("Segoe UI", 48f, FontStyle.Bold, GraphicsUnit.Point))
                    using (SolidBrush numberBrush = new SolidBrush(Color.FromArgb(232, 236, 242)))
                    {
                        Rectangle numRect = new Rectangle(0, 12, rect.Width, 88);
                        e.Graphics.DrawString(_monitor.Index.ToString(), numberFont, numberBrush, numRect, format);
                    }

                    string subtitle = _monitor.IsPrimary ? "Primary Display" : _monitor.FriendlyName;
                    if (string.IsNullOrEmpty(subtitle))
                    {
                        subtitle = _monitor.DeviceName;
                    }

                    using (Font subFont = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Point))
                    using (SolidBrush subBrush = new SolidBrush(Color.FromArgb(165, 174, 190)))
                    {
                        Rectangle subRect = new Rectangle(12, 102, rect.Width - 24, 34);
                        format.Trimming = StringTrimming.EllipsisCharacter;
                        e.Graphics.DrawString(subtitle, subFont, subBrush, subRect, format);
                    }
                }
            }
        }
    }
}
