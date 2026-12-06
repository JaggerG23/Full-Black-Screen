using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MonitorBlackout
{
    public sealed class MainForm : Form
    {
        private static readonly Color BgColor = Color.FromArgb(22, 24, 29);
        private static readonly Color PanelColor = Color.FromArgb(31, 34, 42);
        private static readonly Color InputBgColor = Color.FromArgb(24, 27, 33);
        private static readonly Color BorderColor = Color.FromArgb(48, 54, 67);
        private static readonly Color TextPrimary = Color.FromArgb(232, 236, 242);
        private static readonly Color TextMuted = Color.FromArgb(154, 164, 178);
        private static readonly Color AccentBlue = Color.FromArgb(76, 141, 255);
        private static readonly Color AccentBlueHover = Color.FromArgb(98, 156, 255);
        private static readonly Color ButtonSecondary = Color.FromArgb(42, 47, 58);
        private static readonly Color ButtonSecondaryHover = Color.FromArgb(55, 62, 76);
        private static readonly Color StatusActiveBg = Color.FromArgb(28, 43, 68);
        private static readonly Color StatusIdleBg = Color.FromArgb(31, 34, 42);
        private static readonly Color WarnText = Color.FromArgb(245, 179, 66);

        private readonly string _configPath;
        private AppConfig _config;
        private readonly ScheduleEngine _scheduleEngine;
        private readonly BlackoutManager _blackoutManager;
        private readonly HotkeyWindow _hotkeyWindow;

        private List<MonitorInfoItem> _monitors;
        private bool _suppressEvents;
        private bool _isExiting;
        private bool _allowVisible;
        private bool _hasShownTrayTip;
        private bool _systemEventsSubscribed;
        private string _hotkeyWarning;

        private Icon _appIcon;
        private Font _titleFont;
        private Font _sectionFont;
        private Font _boldFont;
        private Font _smallFont;
        private DarkToolStripRenderer _darkMenuRenderer;

        private NotifyIcon _notifyIcon;
        private ContextMenuStrip _trayMenu;
        private ToolStripMenuItem _miShowSettings;
        private ToolStripMenuItem _miToggleBlackout;
        private ToolStripMenuItem _miToggleSchedule;
        private ToolStripMenuItem _miExit;

        private Timer _scheduleTimer;
        private Timer _topmostTimer;

        private Panel _statusBanner;
        private Label _lblStatusTitle;
        private Label _lblStatusDetail;
        private Button _btnToggleBlackout;

        private CheckBox _chkBlackoutAll;
        private CheckedListBox _clbMonitors;
        private Button _btnIdentify;
        private Button _btnRefresh;
        private Button _btnSelectAll;
        private Button _btnSelectNone;

        private CheckBox _chkScheduleEnabled;
        private DateTimePicker _dtpTriggerTime;
        private DateTimePicker _dtpDisableTime;
        private CheckBox[] _dayCheckboxes;
        private Label _lblScheduleSummary;
        private Label _lblNextTransition;

        private CheckBox _chkHideCursor;
        private CheckBox _chkAllowDismiss;
        private CheckBox _chkEnableHotkey;
        private CheckBox _chkStartMinimized;
        private CheckBox _chkLaunchAtStartup;
        private Label _lblHotkeyHint;

        public MainForm(bool startMinimized, bool startBlackout)
        {
            _configPath = AppConfig.GetDefaultConfigPath();
            _scheduleEngine = new ScheduleEngine();
            _blackoutManager = new BlackoutManager();
            _hotkeyWindow = new HotkeyWindow();
            _monitors = new List<MonitorInfoItem>();
            _dayCheckboxes = new CheckBox[7];
            _hotkeyWarning = string.Empty;

            bool existed = false;
            _config = AppConfig.Load(_configPath, out existed);
            if (!existed)
            {
                _config.LaunchAtStartup = StartupManager.IsEnabled();
            }
            else
            {
                bool registryStartup = StartupManager.IsEnabled();
                if (registryStartup != _config.LaunchAtStartup)
                {
                    _config.LaunchAtStartup = registryStartup;
                }
            }

            _allowVisible = !(startMinimized || _config.StartMinimizedToTray);

            InitializeFontsAndIcon();
            InitializeLayout();
            InitializeTrayIcon();

            _blackoutManager.DismissRequested += new EventHandler(OnBlackoutDismissRequested);
            _hotkeyWindow.HotkeyPressed += new EventHandler(OnGlobalHotkeyPressed);

            LoadConfigIntoUi();
            RefreshMonitorList(false);
            RegisterOrUnregisterHotkey();
            SubscribeSystemEvents();

            _scheduleTimer = new Timer();
            _scheduleTimer.Interval = 1000;
            _scheduleTimer.Tick += new EventHandler(OnScheduleTimerTick);
            _scheduleTimer.Start();

            _topmostTimer = new Timer();
            _topmostTimer.Interval = 5000;
            _topmostTimer.Tick += new EventHandler(OnTopmostTimerTick);
            _topmostTimer.Start();

            if (!IsHandleCreated)
            {
                CreateHandle();
            }

            if (startBlackout)
            {
                SetBlackoutActive(true, true);
            }
            else
            {
                EvaluateScheduleNow();
            }

            UpdateUiState();
        }

        public void ShowFromSingleInstanceSignal()
        {
            RestoreFromTray();
        }

        protected override void SetVisibleCore(bool value)
        {
            if (!_allowVisible)
            {
                if (!IsHandleCreated)
                {
                    CreateHandle();
                }
                value = false;
            }
            base.SetVisibleCore(value);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_isExiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideToTray(true);
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                UnsubscribeSystemEvents();

                if (_scheduleTimer != null)
                {
                    _scheduleTimer.Stop();
                    _scheduleTimer.Dispose();
                    _scheduleTimer = null;
                }

                if (_topmostTimer != null)
                {
                    _topmostTimer.Stop();
                    _topmostTimer.Dispose();
                    _topmostTimer = null;
                }

                if (_blackoutManager != null)
                {
                    _blackoutManager.DismissRequested -= new EventHandler(OnBlackoutDismissRequested);
                    _blackoutManager.Deactivate();
                    _blackoutManager.Dispose();
                }

                if (_hotkeyWindow != null)
                {
                    _hotkeyWindow.HotkeyPressed -= new EventHandler(OnGlobalHotkeyPressed);
                    _hotkeyWindow.Dispose();
                }

                if (_notifyIcon != null)
                {
                    _notifyIcon.Visible = false;
                    _notifyIcon.Dispose();
                    _notifyIcon = null;
                }

                if (_trayMenu != null)
                {
                    _trayMenu.Dispose();
                    _trayMenu = null;
                }

                if (_darkMenuRenderer != null)
                {
                    _darkMenuRenderer = null;
                }

                if (_appIcon != null)
                {
                    _appIcon.Dispose();
                    _appIcon = null;
                }

                if (_titleFont != null)
                {
                    _titleFont.Dispose();
                    _titleFont = null;
                }

                if (_sectionFont != null)
                {
                    _sectionFont.Dispose();
                    _sectionFont = null;
                }

                if (_boldFont != null)
                {
                    _boldFont.Dispose();
                    _boldFont = null;
                }

                if (_smallFont != null)
                {
                    _smallFont.Dispose();
                    _smallFont = null;
                }
            }

            base.Dispose(disposing);
        }

        private void InitializeFontsAndIcon()
        {
            this.Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
            _titleFont = new Font("Segoe UI", 13.5F, FontStyle.Bold);
            _sectionFont = new Font("Segoe UI", 10.0F, FontStyle.Bold);
            _boldFont = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            _smallFont = new Font("Segoe UI", 8.5F, FontStyle.Regular);
            _appIcon = CreateAppIcon();
        }

        private static Icon CreateAppIcon()
        {
            Bitmap bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
            IntPtr hIcon = IntPtr.Zero;
            try
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);

                    using (SolidBrush bgBrush = new SolidBrush(Color.FromArgb(22, 24, 29)))
                    using (Pen framePen = new Pen(Color.FromArgb(76, 141, 255), 2.2F))
                    using (SolidBrush screenBrush = new SolidBrush(Color.FromArgb(10, 12, 16)))
                    using (Pen standPen = new Pen(Color.FromArgb(154, 164, 178), 2.2F))
                    {
                        g.FillRectangle(bgBrush, 2, 4, 28, 19);
                        g.FillRectangle(screenBrush, 4, 6, 24, 15);
                        g.DrawRectangle(framePen, 3, 5, 26, 17);

                        // Subtle crescent / sleep dot inside the dark monitor
                        using (SolidBrush crescentBrush = new SolidBrush(Color.FromArgb(76, 141, 255)))
                        {
                            g.FillEllipse(crescentBrush, 11, 9, 9, 9);
                        }
                        using (SolidBrush cutoutBrush = new SolidBrush(Color.FromArgb(10, 12, 16)))
                        {
                            g.FillEllipse(cutoutBrush, 14, 8, 8, 8);
                        }

                        g.DrawLine(standPen, 16, 22, 16, 27);
                        g.DrawLine(standPen, 10, 27, 22, 27);
                    }
                }

                hIcon = bmp.GetHicon();
                using (Icon tempIcon = Icon.FromHandle(hIcon))
                {
                    return (Icon)tempIcon.Clone();
                }
            }
            finally
            {
                if (hIcon != IntPtr.Zero)
                {
                    NativeMethods.DestroyIcon(hIcon);
                }
                bmp.Dispose();
            }
        }

        private void InitializeLayout()
        {
            this.Text = "Monitor Blackout";
            this.Icon = _appIcon;
            this.BackColor = BgColor;
            this.ForeColor = TextPrimary;
            this.AutoScaleMode = AutoScaleMode.Dpi;
            this.AutoScaleDimensions = new SizeF(96F, 96F);
            this.FormBorderStyle = FormBorderStyle.FixedSingle;
            this.MaximizeBox = false;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.ClientSize = new Size(560, 710);

            Panel root = new Panel();
            root.Dock = DockStyle.Fill;
            root.Padding = new Padding(16);
            root.BackColor = BgColor;
            this.Controls.Add(root);

            // Header + Status Banner
            Label lblTitle = new Label();
            lblTitle.Text = "Monitor Blackout";
            lblTitle.Font = _titleFont;
            lblTitle.ForeColor = TextPrimary;
            lblTitle.AutoSize = true;
            lblTitle.Location = new Point(16, 12);
            root.Controls.Add(lblTitle);

            Label lblSubtitle = new Label();
            lblSubtitle.Text = "Blank selected displays cleanly with per-monitor DPI precision";
            lblSubtitle.Font = _smallFont;
            lblSubtitle.ForeColor = TextMuted;
            lblSubtitle.AutoSize = true;
            lblSubtitle.Location = new Point(18, 38);
            root.Controls.Add(lblSubtitle);

            _statusBanner = new Panel();
            _statusBanner.Location = new Point(16, 64);
            _statusBanner.Size = new Size(528, 64);
            _statusBanner.BackColor = StatusIdleBg;
            _statusBanner.BorderStyle = BorderStyle.FixedSingle;
            root.Controls.Add(_statusBanner);

            _lblStatusTitle = new Label();
            _lblStatusTitle.Font = _boldFont;
            _lblStatusTitle.ForeColor = TextPrimary;
            _lblStatusTitle.Location = new Point(12, 10);
            _lblStatusTitle.Size = new Size(340, 20);
            _statusBanner.Controls.Add(_lblStatusTitle);

            _lblStatusDetail = new Label();
            _lblStatusDetail.Font = _smallFont;
            _lblStatusDetail.ForeColor = TextMuted;
            _lblStatusDetail.Location = new Point(12, 33);
            _lblStatusDetail.Size = new Size(340, 20);
            _statusBanner.Controls.Add(_lblStatusDetail);

            _btnToggleBlackout = new Button();
            _btnToggleBlackout.Text = "Black Out Now";
            _btnToggleBlackout.Font = _boldFont;
            _btnToggleBlackout.Location = new Point(364, 13);
            _btnToggleBlackout.Size = new Size(150, 36);
            _btnToggleBlackout.FlatStyle = FlatStyle.Flat;
            _btnToggleBlackout.FlatAppearance.BorderSize = 0;
            _btnToggleBlackout.BackColor = AccentBlue;
            _btnToggleBlackout.ForeColor = Color.White;
            _btnToggleBlackout.Cursor = Cursors.Hand;
            _btnToggleBlackout.Click += new EventHandler(OnToggleBlackoutClicked);
            _statusBanner.Controls.Add(_btnToggleBlackout);

            // Monitors Panel
            Panel monitorsPanel = CreateSectionPanel(16, 138, 528, 178);
            root.Controls.Add(monitorsPanel);

            Label lblMonitorsHeader = CreateSectionHeader("Monitors", 12, 10);
            monitorsPanel.Controls.Add(lblMonitorsHeader);

            _chkBlackoutAll = CreateCheckBox("Black out all connected monitors", 290, 10, 226);
            _chkBlackoutAll.CheckedChanged += new EventHandler(OnBlackoutAllChanged);
            monitorsPanel.Controls.Add(_chkBlackoutAll);

            _clbMonitors = new CheckedListBox();
            _clbMonitors.Location = new Point(12, 38);
            _clbMonitors.Size = new Size(504, 92);
            _clbMonitors.BackColor = InputBgColor;
            _clbMonitors.ForeColor = TextPrimary;
            _clbMonitors.BorderStyle = BorderStyle.FixedSingle;
            _clbMonitors.CheckOnClick = true;
            _clbMonitors.IntegralHeight = false;
            _clbMonitors.ItemCheck += new ItemCheckEventHandler(OnMonitorItemCheck);
            monitorsPanel.Controls.Add(_clbMonitors);

            _btnIdentify = CreateSecondaryButton("Identify", 12, 138, 92, 28);
            _btnIdentify.Click += new EventHandler(OnIdentifyClicked);
            monitorsPanel.Controls.Add(_btnIdentify);

            _btnRefresh = CreateSecondaryButton("Refresh", 112, 138, 92, 28);
            _btnRefresh.Click += new EventHandler(OnRefreshMonitorsClicked);
            monitorsPanel.Controls.Add(_btnRefresh);

            _btnSelectAll = CreateSecondaryButton("All", 358, 138, 74, 28);
            _btnSelectAll.Click += new EventHandler(OnSelectAllMonitorsClicked);
            monitorsPanel.Controls.Add(_btnSelectAll);

            _btnSelectNone = CreateSecondaryButton("None", 442, 138, 74, 28);
            _btnSelectNone.Click += new EventHandler(OnSelectNoneMonitorsClicked);
            monitorsPanel.Controls.Add(_btnSelectNone);

            // Schedule Panel
            Panel schedulePanel = CreateSectionPanel(16, 326, 528, 176);
            root.Controls.Add(schedulePanel);

            Label lblScheduleHeader = CreateSectionHeader("Schedule", 12, 10);
            schedulePanel.Controls.Add(lblScheduleHeader);

            _chkScheduleEnabled = CreateCheckBox("Enable automatic schedule", 300, 10, 216);
            _chkScheduleEnabled.CheckedChanged += new EventHandler(OnScheduleSettingChanged);
            schedulePanel.Controls.Add(_chkScheduleEnabled);

            Label lblTrigger = new Label();
            lblTrigger.Text = "Blackout at:";
            lblTrigger.ForeColor = TextMuted;
            lblTrigger.Location = new Point(12, 43);
            lblTrigger.Size = new Size(80, 22);
            schedulePanel.Controls.Add(lblTrigger);

            _dtpTriggerTime = new DateTimePicker();
            _dtpTriggerTime.Location = new Point(94, 40);
            _dtpTriggerTime.Size = new Size(116, 24);
            _dtpTriggerTime.Format = DateTimePickerFormat.Custom;
            _dtpTriggerTime.CustomFormat = "hh:mm tt";
            _dtpTriggerTime.ShowUpDown = true;
            _dtpTriggerTime.ValueChanged += new EventHandler(OnScheduleSettingChanged);
            schedulePanel.Controls.Add(_dtpTriggerTime);

            Label lblDisable = new Label();
            lblDisable.Text = "Restore at:";
            lblDisable.ForeColor = TextMuted;
            lblDisable.Location = new Point(240, 43);
            lblDisable.Size = new Size(78, 22);
            schedulePanel.Controls.Add(lblDisable);

            _dtpDisableTime = new DateTimePicker();
            _dtpDisableTime.Location = new Point(320, 40);
            _dtpDisableTime.Size = new Size(116, 24);
            _dtpDisableTime.Format = DateTimePickerFormat.Custom;
            _dtpDisableTime.CustomFormat = "hh:mm tt";
            _dtpDisableTime.ShowUpDown = true;
            _dtpDisableTime.ValueChanged += new EventHandler(OnScheduleSettingChanged);
            schedulePanel.Controls.Add(_dtpDisableTime);

            string[] dayNames = new string[] { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" };
            for (int i = 0; i < 7; i++)
            {
                CheckBox chkDay = CreateCheckBox(dayNames[i], 12 + (i * 72), 78, 66);
                chkDay.CheckedChanged += new EventHandler(OnScheduleSettingChanged);
                _dayCheckboxes[i] = chkDay;
                schedulePanel.Controls.Add(chkDay);
            }

            _lblScheduleSummary = new Label();
            _lblScheduleSummary.Font = _smallFont;
            _lblScheduleSummary.ForeColor = TextPrimary;
            _lblScheduleSummary.Location = new Point(12, 114);
            _lblScheduleSummary.Size = new Size(504, 20);
            schedulePanel.Controls.Add(_lblScheduleSummary);

            _lblNextTransition = new Label();
            _lblNextTransition.Font = _smallFont;
            _lblNextTransition.ForeColor = AccentBlue;
            _lblNextTransition.Location = new Point(12, 138);
            _lblNextTransition.Size = new Size(504, 22);
            schedulePanel.Controls.Add(_lblNextTransition);

            // Behavior Panel
            Panel behaviorPanel = CreateSectionPanel(16, 512, 528, 182);
            root.Controls.Add(behaviorPanel);

            Label lblBehaviorHeader = CreateSectionHeader("Behavior", 12, 10);
            behaviorPanel.Controls.Add(lblBehaviorHeader);

            _chkHideCursor = CreateCheckBox("Hide mouse cursor on blacked-out screens", 12, 38, 496);
            _chkHideCursor.CheckedChanged += new EventHandler(OnBehaviorSettingChanged);
            behaviorPanel.Controls.Add(_chkHideCursor);

            _chkAllowDismiss = CreateCheckBox("Allow Esc or double-click to exit blackout", 12, 64, 496);
            _chkAllowDismiss.CheckedChanged += new EventHandler(OnBehaviorSettingChanged);
            behaviorPanel.Controls.Add(_chkAllowDismiss);

            _chkEnableHotkey = CreateCheckBox("Enable Ctrl+Alt+B global toggle hotkey", 12, 90, 320);
            _chkEnableHotkey.CheckedChanged += new EventHandler(OnHotkeySettingChanged);
            behaviorPanel.Controls.Add(_chkEnableHotkey);

            _lblHotkeyHint = new Label();
            _lblHotkeyHint.Font = _smallFont;
            _lblHotkeyHint.ForeColor = WarnText;
            _lblHotkeyHint.Location = new Point(336, 92);
            _lblHotkeyHint.Size = new Size(180, 20);
            _lblHotkeyHint.TextAlign = ContentAlignment.MiddleRight;
            behaviorPanel.Controls.Add(_lblHotkeyHint);

            _chkStartMinimized = CreateCheckBox("Start minimized to system tray", 12, 116, 496);
            _chkStartMinimized.CheckedChanged += new EventHandler(OnStartupOrMinimizeChanged);
            behaviorPanel.Controls.Add(_chkStartMinimized);

            _chkLaunchAtStartup = CreateCheckBox("Launch automatically at Windows startup", 12, 142, 496);
            _chkLaunchAtStartup.CheckedChanged += new EventHandler(OnStartupOrMinimizeChanged);
            behaviorPanel.Controls.Add(_chkLaunchAtStartup);
        }

        private Panel CreateSectionPanel(int x, int y, int width, int height)
        {
            Panel panel = new Panel();
            panel.Location = new Point(x, y);
            panel.Size = new Size(width, height);
            panel.BackColor = PanelColor;
            panel.BorderStyle = BorderStyle.FixedSingle;
            return panel;
        }

        private Label CreateSectionHeader(string text, int x, int y)
        {
            Label label = new Label();
            label.Text = text;
            label.Font = _sectionFont;
            label.ForeColor = TextPrimary;
            label.AutoSize = true;
            label.Location = new Point(x, y);
            return label;
        }

        private CheckBox CreateCheckBox(string text, int x, int y, int width)
        {
            CheckBox chk = new CheckBox();
            chk.Text = text;
            chk.ForeColor = TextPrimary;
            chk.BackColor = Color.Transparent;
            chk.Location = new Point(x, y);
            chk.Size = new Size(width, 22);
            chk.FlatStyle = FlatStyle.Standard;
            return chk;
        }

        private Button CreateSecondaryButton(string text, int x, int y, int width, int height)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.Location = new Point(x, y);
            btn.Size = new Size(width, height);
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderColor = BorderColor;
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.MouseOverBackColor = ButtonSecondaryHover;
            btn.BackColor = ButtonSecondary;
            btn.ForeColor = TextPrimary;
            btn.Cursor = Cursors.Hand;
            return btn;
        }

        private void InitializeTrayIcon()
        {
            _darkMenuRenderer = new DarkToolStripRenderer();

            _trayMenu = new ContextMenuStrip();
            _trayMenu.Renderer = _darkMenuRenderer;
            _trayMenu.ForeColor = TextPrimary;
            _trayMenu.BackColor = PanelColor;
            _trayMenu.Opening += new System.ComponentModel.CancelEventHandler(OnTrayMenuOpening);

            _miShowSettings = new ToolStripMenuItem("Show Settings");
            _miShowSettings.Font = _boldFont;
            _miShowSettings.ForeColor = TextPrimary;
            _miShowSettings.Click += new EventHandler(OnTrayShowSettingsClicked);

            _miToggleBlackout = new ToolStripMenuItem("Black Out Now");
            _miToggleBlackout.ForeColor = TextPrimary;
            _miToggleBlackout.Click += new EventHandler(OnToggleBlackoutClicked);

            _miToggleSchedule = new ToolStripMenuItem("Enable Schedule");
            _miToggleSchedule.ForeColor = TextPrimary;
            _miToggleSchedule.Click += new EventHandler(OnTrayToggleScheduleClicked);

            _miExit = new ToolStripMenuItem("Exit");
            _miExit.ForeColor = TextPrimary;
            _miExit.Click += new EventHandler(OnTrayExitClicked);

            _trayMenu.Items.Add(_miShowSettings);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(_miToggleBlackout);
            _trayMenu.Items.Add(_miToggleSchedule);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(_miExit);

            _notifyIcon = new NotifyIcon();
            _notifyIcon.Icon = _appIcon;
            _notifyIcon.Text = "Monitor Blackout";
            _notifyIcon.ContextMenuStrip = _trayMenu;
            _notifyIcon.Visible = true;
            _notifyIcon.DoubleClick += new EventHandler(OnTrayShowSettingsClicked);
        }

        private void LoadConfigIntoUi()
        {
            _suppressEvents = true;
            try
            {
                _chkBlackoutAll.Checked = _config.BlackoutAllMonitors;
                _chkScheduleEnabled.Checked = _config.ScheduleEnabled;

                DateTime today = DateTime.Today;
                _dtpTriggerTime.Value = new DateTime(today.Year, today.Month, today.Day, _config.TriggerHour, _config.TriggerMinute, 0);
                _dtpDisableTime.Value = new DateTime(today.Year, today.Month, today.Day, _config.DisableHour, _config.DisableMinute, 0);

                for (int i = 0; i < 7; i++)
                {
                    bool dayEnabled = _config.ActiveDays != null && i < _config.ActiveDays.Length ? _config.ActiveDays[i] : true;
                    _dayCheckboxes[i].Checked = dayEnabled;
                }

                _chkHideCursor.Checked = _config.HideCursorOnBlackout;
                _chkAllowDismiss.Checked = _config.AllowEscapeOrDoubleClickDismiss;
                _chkEnableHotkey.Checked = _config.EnableGlobalHotkey;
                _chkStartMinimized.Checked = _config.StartMinimizedToTray;
                _chkLaunchAtStartup.Checked = _config.LaunchAtStartup;

                UpdateMonitorListEnabledState();
                UpdateScheduleControlsEnabledState();
            }
            finally
            {
                _suppressEvents = false;
            }
        }

        private void RefreshMonitorList(bool refreshActiveOverlays)
        {
            _monitors = MonitorInfoItem.EnumerateMonitors();

            _suppressEvents = true;
            try
            {
                _clbMonitors.Items.Clear();
                for (int i = 0; i < _monitors.Count; i++)
                {
                    MonitorInfoItem item = _monitors[i];
                    bool isChecked = _config.IsMonitorIdSelected(item.StableId, item.DeviceName);
                    _clbMonitors.Items.Add(new MonitorListEntry(item), isChecked);
                }
            }
            finally
            {
                _suppressEvents = false;
            }

            if (refreshActiveOverlays && _blackoutManager.IsBlackoutActive)
            {
                List<MonitorInfoItem> targets = GetTargetMonitors();
                if (targets.Count == 0)
                {
                    _blackoutManager.Deactivate();
                }
                else
                {
                    _blackoutManager.RefreshOverlays(targets, _config.HideCursorOnBlackout, _config.AllowEscapeOrDoubleClickDismiss);
                }
            }

            UpdateUiState();
        }

        private List<MonitorInfoItem> GetTargetMonitors()
        {
            List<MonitorInfoItem> targets = new List<MonitorInfoItem>();
            if (_monitors == null)
            {
                return targets;
            }

            if (_config.BlackoutAllMonitors)
            {
                for (int i = 0; i < _monitors.Count; i++)
                {
                    targets.Add(_monitors[i]);
                }
                return targets;
            }

            for (int i = 0; i < _monitors.Count; i++)
            {
                MonitorInfoItem item = _monitors[i];
                if (_config.IsMonitorIdSelected(item.StableId, item.DeviceName))
                {
                    targets.Add(item);
                }
            }
            return targets;
        }

        private void SetBlackoutActive(bool active, bool manualAction)
        {
            if (active)
            {
                List<MonitorInfoItem> targets = GetTargetMonitors();
                if (targets.Count == 0)
                {
                    if (manualAction)
                    {
                        _scheduleEngine.SetManualBlackout(false, DateTime.Now, _config);
                        MessageBox.Show(
                            this,
                            "No monitors are selected to black out. Select one or more displays or enable \"Black out all connected monitors\".",
                            "Monitor Blackout",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                    }
                    UpdateUiState();
                    return;
                }

                if (manualAction)
                {
                    _scheduleEngine.SetManualBlackout(true, DateTime.Now, _config);
                }

                _blackoutManager.Activate(targets, _config.HideCursorOnBlackout, _config.AllowEscapeOrDoubleClickDismiss);
            }
            else
            {
                if (manualAction)
                {
                    _scheduleEngine.SetManualBlackout(false, DateTime.Now, _config);
                }

                _blackoutManager.Deactivate();
            }

            UpdateUiState();
        }

        private void EvaluateScheduleNow()
        {
            ScheduleEvaluation eval = _scheduleEngine.Evaluate(DateTime.Now, _config);
            if (eval.StateChanged)
            {
                SetBlackoutActive(eval.ShouldBeBlackout, false);
            }
            else if (eval.ShouldBeBlackout != _blackoutManager.IsBlackoutActive)
            {
                if (eval.ShouldBeBlackout)
                {
                    SetBlackoutActive(true, false);
                }
                else
                {
                    SetBlackoutActive(false, false);
                }
            }
        }

        private void SaveConfigSafe()
        {
            try
            {
                _config.Save(_configPath);
            }
            catch (Exception ex)
            {
                _lblStatusDetail.Text = string.Format("Could not save settings: {0}", ex.Message);
            }
        }

        private void RegisterOrUnregisterHotkey()
        {
            if (_config.EnableGlobalHotkey)
            {
                bool ok = _hotkeyWindow.RegisterCtrlAltB();
                _hotkeyWarning = ok ? string.Empty : "Ctrl+Alt+B unavailable";
            }
            else
            {
                _hotkeyWindow.Unregister();
                _hotkeyWarning = string.Empty;
            }
        }

        private void SubscribeSystemEvents()
        {
            if (!_systemEventsSubscribed)
            {
                SystemEvents.DisplaySettingsChanged += new EventHandler(OnDisplaySettingsChanged);
                SystemEvents.PowerModeChanged += new PowerModeChangedEventHandler(OnPowerModeChanged);
                _systemEventsSubscribed = true;
            }
        }

        private void UnsubscribeSystemEvents()
        {
            if (_systemEventsSubscribed)
            {
                SystemEvents.DisplaySettingsChanged -= new EventHandler(OnDisplaySettingsChanged);
                SystemEvents.PowerModeChanged -= new PowerModeChangedEventHandler(OnPowerModeChanged);
                _systemEventsSubscribed = false;
            }
        }

        private void UpdateMonitorListEnabledState()
        {
            bool enableSpecific = !_chkBlackoutAll.Checked;
            _clbMonitors.Enabled = enableSpecific;
            _btnSelectAll.Enabled = enableSpecific;
            _btnSelectNone.Enabled = enableSpecific;
        }

        private void UpdateScheduleControlsEnabledState()
        {
            bool enabled = _chkScheduleEnabled.Checked;
            _dtpTriggerTime.Enabled = enabled;
            _dtpDisableTime.Enabled = enabled;
            for (int i = 0; i < 7; i++)
            {
                _dayCheckboxes[i].Enabled = enabled;
            }
        }

        private void UpdateUiState()
        {
            bool isActive = _blackoutManager.IsBlackoutActive;
            int count = _blackoutManager.ActiveOverlayCount;

            if (isActive)
            {
                _statusBanner.BackColor = StatusActiveBg;
                _lblStatusTitle.Text = string.Format("Blackout Active ({0} display{1} blanked)", count, count == 1 ? string.Empty : "s");
                _btnToggleBlackout.Text = "Restore Screens";
                _btnToggleBlackout.BackColor = ButtonSecondary;
                _btnToggleBlackout.FlatAppearance.BorderSize = 1;
                _btnToggleBlackout.FlatAppearance.BorderColor = AccentBlue;
            }
            else
            {
                _statusBanner.BackColor = StatusIdleBg;
                _lblStatusTitle.Text = "Displays Active";
                _btnToggleBlackout.Text = "Black Out Now";
                _btnToggleBlackout.BackColor = AccentBlue;
                _btnToggleBlackout.FlatAppearance.BorderSize = 0;
            }

            OverrideMode overrideMode = _scheduleEngine.CurrentOverride;
            if (overrideMode == OverrideMode.ForceOn)
            {
                _lblStatusDetail.Text = "Manual blackout active until next schedule transition.";
            }
            else if (overrideMode == OverrideMode.ForceOff)
            {
                _lblStatusDetail.Text = "Manual restore active until next schedule transition.";
            }
            else if (_config.ScheduleEnabled)
            {
                _lblStatusDetail.Text = "Following automatic blackout schedule.";
            }
            else
            {
                _lblStatusDetail.Text = _config.EnableGlobalHotkey
                    ? "Manual mode. Press Ctrl+Alt+B anytime to toggle blackout."
                    : "Manual mode. Use Black Out Now or tray menu to toggle.";
            }

            DateTime now = DateTime.Now;
            _lblScheduleSummary.Text = ScheduleEngine.GetScheduleSummary(_config);
            _lblNextTransition.Text = ScheduleEngine.GetNextTransitionText(_config, now);
            _lblHotkeyHint.Text = _hotkeyWarning;

            if (_notifyIcon != null)
            {
                string trayText = isActive
                    ? string.Format("Monitor Blackout - Active ({0})", count)
                    : "Monitor Blackout - Ready";
                if (trayText.Length > 63)
                {
                    trayText = trayText.Substring(0, 63);
                }
                _notifyIcon.Text = trayText;
            }
        }

        private void HideToTray(bool showBalloon)
        {
            _allowVisible = false;
            this.Hide();
            this.ShowInTaskbar = false;

            if (showBalloon && !_hasShownTrayTip && _notifyIcon != null)
            {
                _hasShownTrayTip = true;
                _notifyIcon.ShowBalloonTip(
                    3000,
                    "Monitor Blackout",
                    "Running in the system tray. Double-click the tray icon to reopen settings or press Ctrl+Alt+B to toggle blackout.",
                    ToolTipIcon.Info);
            }
        }

        private void RestoreFromTray()
        {
            _allowVisible = true;
            this.ShowInTaskbar = true;
            if (!this.Visible)
            {
                this.Show();
            }
            if (this.WindowState == FormWindowState.Minimized)
            {
                this.WindowState = FormWindowState.Normal;
            }
            this.Activate();
            this.BringToFront();
        }

        private static string GetMonitorPersistenceId(MonitorInfoItem item)
        {
            if (item == null)
            {
                return string.Empty;
            }
            if (!string.IsNullOrEmpty(item.StableId))
            {
                return item.StableId;
            }
            return item.DeviceName ?? string.Empty;
        }

        private void AddMonitorIdIfMissing(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return;
            }
            for (int i = 0; i < _config.SelectedMonitorIds.Count; i++)
            {
                if (string.Equals(_config.SelectedMonitorIds[i], id, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            _config.SelectedMonitorIds.Add(id);
        }

        private void RemoveMonitorIds(MonitorInfoItem item)
        {
            if (item == null)
            {
                return;
            }
            for (int i = _config.SelectedMonitorIds.Count - 1; i >= 0; i--)
            {
                string existing = _config.SelectedMonitorIds[i];
                if ((!string.IsNullOrEmpty(item.StableId) && string.Equals(existing, item.StableId, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrEmpty(item.DeviceName) && string.Equals(existing, item.DeviceName, StringComparison.OrdinalIgnoreCase)))
                {
                    _config.SelectedMonitorIds.RemoveAt(i);
                }
            }
        }

        // Event handlers

        private void OnToggleBlackoutClicked(object sender, EventArgs e)
        {
            SetBlackoutActive(!_blackoutManager.IsBlackoutActive, true);
        }

        private void OnBlackoutAllChanged(object sender, EventArgs e)
        {
            if (_suppressEvents)
            {
                return;
            }

            _config.BlackoutAllMonitors = _chkBlackoutAll.Checked;
            UpdateMonitorListEnabledState();
            SaveConfigSafe();

            if (_blackoutManager.IsBlackoutActive)
            {
                List<MonitorInfoItem> targets = GetTargetMonitors();
                if (targets.Count == 0)
                {
                    SetBlackoutActive(false, false);
                }
                else
                {
                    _blackoutManager.RefreshOverlays(targets, _config.HideCursorOnBlackout, _config.AllowEscapeOrDoubleClickDismiss);
                    UpdateUiState();
                }
            }
        }

        private void OnMonitorItemCheck(object sender, ItemCheckEventArgs e)
        {
            if (_suppressEvents)
            {
                return;
            }

            if (e.Index < 0 || e.Index >= _clbMonitors.Items.Count)
            {
                return;
            }

            MonitorListEntry entry = _clbMonitors.Items[e.Index] as MonitorListEntry;
            if (entry == null || entry.Item == null)
            {
                return;
            }

            if (e.NewValue == CheckState.Checked)
            {
                AddMonitorIdIfMissing(GetMonitorPersistenceId(entry.Item));
            }
            else
            {
                RemoveMonitorIds(entry.Item);
            }

            SaveConfigSafe();

            if (_blackoutManager.IsBlackoutActive && !_config.BlackoutAllMonitors)
            {
                this.BeginInvoke(new MethodInvoker(delegate()
                {
                    List<MonitorInfoItem> targets = GetTargetMonitors();
                    if (targets.Count == 0)
                    {
                        SetBlackoutActive(false, false);
                    }
                    else
                    {
                        _blackoutManager.RefreshOverlays(targets, _config.HideCursorOnBlackout, _config.AllowEscapeOrDoubleClickDismiss);
                        UpdateUiState();
                    }
                }));
            }
        }

        private void OnIdentifyClicked(object sender, EventArgs e)
        {
            RefreshMonitorList(false);
            if (_monitors != null && _monitors.Count > 0)
            {
                _blackoutManager.ShowIdentifyBadges(_monitors, 2500);
            }
        }

        private void OnRefreshMonitorsClicked(object sender, EventArgs e)
        {
            RefreshMonitorList(true);
        }

        private void OnSelectAllMonitorsClicked(object sender, EventArgs e)
        {
            _suppressEvents = true;
            try
            {
                for (int i = 0; i < _clbMonitors.Items.Count; i++)
                {
                    _clbMonitors.SetItemChecked(i, true);
                    MonitorListEntry entry = _clbMonitors.Items[i] as MonitorListEntry;
                    if (entry != null && entry.Item != null)
                    {
                        AddMonitorIdIfMissing(GetMonitorPersistenceId(entry.Item));
                    }
                }
            }
            finally
            {
                _suppressEvents = false;
            }

            SaveConfigSafe();
            if (_blackoutManager.IsBlackoutActive)
            {
                _blackoutManager.RefreshOverlays(GetTargetMonitors(), _config.HideCursorOnBlackout, _config.AllowEscapeOrDoubleClickDismiss);
                UpdateUiState();
            }
        }

        private void OnSelectNoneMonitorsClicked(object sender, EventArgs e)
        {
            _suppressEvents = true;
            try
            {
                for (int i = 0; i < _clbMonitors.Items.Count; i++)
                {
                    _clbMonitors.SetItemChecked(i, false);
                }
                _config.SelectedMonitorIds.Clear();
            }
            finally
            {
                _suppressEvents = false;
            }

            SaveConfigSafe();
            if (_blackoutManager.IsBlackoutActive && !_config.BlackoutAllMonitors)
            {
                SetBlackoutActive(false, false);
            }
        }

        private void OnScheduleSettingChanged(object sender, EventArgs e)
        {
            if (_suppressEvents)
            {
                return;
            }

            bool wasScheduleEnabled = _config.ScheduleEnabled;

            _config.ScheduleEnabled = _chkScheduleEnabled.Checked;
            _config.TriggerHour = _dtpTriggerTime.Value.Hour;
            _config.TriggerMinute = _dtpTriggerTime.Value.Minute;
            _config.DisableHour = _dtpDisableTime.Value.Hour;
            _config.DisableMinute = _dtpDisableTime.Value.Minute;

            if (_config.ActiveDays == null || _config.ActiveDays.Length != 7)
            {
                _config.ActiveDays = new bool[7];
            }
            for (int i = 0; i < 7; i++)
            {
                _config.ActiveDays[i] = _dayCheckboxes[i].Checked;
            }

            UpdateScheduleControlsEnabledState();
            SaveConfigSafe();

            if (wasScheduleEnabled != _config.ScheduleEnabled)
            {
                _scheduleEngine.ClearOverride();
                _scheduleEngine.ResetTracking();
            }

            EvaluateScheduleNow();
            UpdateUiState();
        }

        private void OnBehaviorSettingChanged(object sender, EventArgs e)
        {
            if (_suppressEvents)
            {
                return;
            }

            _config.HideCursorOnBlackout = _chkHideCursor.Checked;
            _config.AllowEscapeOrDoubleClickDismiss = _chkAllowDismiss.Checked;
            SaveConfigSafe();

            if (_blackoutManager.IsBlackoutActive)
            {
                _blackoutManager.RefreshOverlays(GetTargetMonitors(), _config.HideCursorOnBlackout, _config.AllowEscapeOrDoubleClickDismiss);
            }
        }

        private void OnHotkeySettingChanged(object sender, EventArgs e)
        {
            if (_suppressEvents)
            {
                return;
            }

            _config.EnableGlobalHotkey = _chkEnableHotkey.Checked;
            SaveConfigSafe();
            RegisterOrUnregisterHotkey();
            UpdateUiState();
        }

        private void OnStartupOrMinimizeChanged(object sender, EventArgs e)
        {
            if (_suppressEvents)
            {
                return;
            }

            _config.StartMinimizedToTray = _chkStartMinimized.Checked;
            bool desiredStartup = _chkLaunchAtStartup.Checked;

            if (sender == _chkLaunchAtStartup || desiredStartup)
            {
                string errorMessage = string.Empty;
                bool ok = StartupManager.SetEnabled(desiredStartup, Application.ExecutablePath, _config.StartMinimizedToTray, out errorMessage);
                if (!ok)
                {
                    _suppressEvents = true;
                    try
                    {
                        _chkLaunchAtStartup.Checked = StartupManager.IsEnabled();
                        desiredStartup = _chkLaunchAtStartup.Checked;
                    }
                    finally
                    {
                        _suppressEvents = false;
                    }

                    MessageBox.Show(
                        this,
                        string.IsNullOrEmpty(errorMessage) ? "Failed to update Windows startup setting." : errorMessage,
                        "Monitor Blackout",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            }

            _config.LaunchAtStartup = desiredStartup;
            SaveConfigSafe();
        }

        private void OnScheduleTimerTick(object sender, EventArgs e)
        {
            EvaluateScheduleNow();
            UpdateUiState();
        }

        private void OnTopmostTimerTick(object sender, EventArgs e)
        {
            if (_blackoutManager.IsBlackoutActive)
            {
                _blackoutManager.ReassertTopMost();
            }
        }

        private void OnBlackoutDismissRequested(object sender, EventArgs e)
        {
            if (this.InvokeRequired)
            {
                this.BeginInvoke(new MethodInvoker(delegate()
                {
                    SetBlackoutActive(false, true);
                }));
                return;
            }

            SetBlackoutActive(false, true);
        }

        private void OnGlobalHotkeyPressed(object sender, EventArgs e)
        {
            if (this.InvokeRequired)
            {
                this.BeginInvoke(new MethodInvoker(delegate()
                {
                    SetBlackoutActive(!_blackoutManager.IsBlackoutActive, true);
                }));
                return;
            }

            SetBlackoutActive(!_blackoutManager.IsBlackoutActive, true);
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            if (IsDisposed || !IsHandleCreated)
            {
                return;
            }

            try
            {
                this.BeginInvoke(new MethodInvoker(delegate()
                {
                    if (!IsDisposed)
                    {
                        RefreshMonitorList(true);
                    }
                }));
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode != PowerModes.Resume || IsDisposed || !IsHandleCreated)
            {
                return;
            }

            try
            {
                this.BeginInvoke(new MethodInvoker(delegate()
                {
                    if (IsDisposed)
                    {
                        return;
                    }

                    RefreshMonitorList(true);
                    EvaluateScheduleNow();
                    if (_blackoutManager.IsBlackoutActive)
                    {
                        _blackoutManager.ReassertTopMost();
                    }
                    UpdateUiState();
                }));
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }
        }

        private void OnTrayMenuOpening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            _miToggleBlackout.Text = _blackoutManager.IsBlackoutActive ? "Restore Screens" : "Black Out Now";
            _miToggleSchedule.Text = _config.ScheduleEnabled ? "Disable Schedule" : "Enable Schedule";
        }

        private void OnTrayShowSettingsClicked(object sender, EventArgs e)
        {
            RestoreFromTray();
        }

        private void OnTrayToggleScheduleClicked(object sender, EventArgs e)
        {
            _suppressEvents = true;
            try
            {
                _config.ScheduleEnabled = !_config.ScheduleEnabled;
                _chkScheduleEnabled.Checked = _config.ScheduleEnabled;
                UpdateScheduleControlsEnabledState();
            }
            finally
            {
                _suppressEvents = false;
            }

            _scheduleEngine.ClearOverride();
            _scheduleEngine.ResetTracking();
            SaveConfigSafe();
            EvaluateScheduleNow();
            UpdateUiState();
        }

        private void OnTrayExitClicked(object sender, EventArgs e)
        {
            _isExiting = true;
            _blackoutManager.Deactivate();
            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
            }
            this.Close();
            Application.Exit();
        }

        private sealed class MonitorListEntry
        {
            public MonitorInfoItem Item { get; private set; }

            public MonitorListEntry(MonitorInfoItem item)
            {
                Item = item;
            }

            public override string ToString()
            {
                if (Item == null || string.IsNullOrEmpty(Item.DisplayLabel))
                {
                    return "Unknown Display";
                }
                return Item.DisplayLabel;
            }
        }

        private sealed class DarkColorTable : ProfessionalColorTable
        {
            public override Color MenuBorder { get { return BorderColor; } }
            public override Color MenuItemBorder { get { return BorderColor; } }
            public override Color MenuItemSelected { get { return ButtonSecondaryHover; } }
            public override Color MenuItemSelectedGradientBegin { get { return ButtonSecondaryHover; } }
            public override Color MenuItemSelectedGradientEnd { get { return ButtonSecondaryHover; } }
            public override Color MenuStripGradientBegin { get { return PanelColor; } }
            public override Color MenuStripGradientEnd { get { return PanelColor; } }
            public override Color ToolStripDropDownBackground { get { return PanelColor; } }
            public override Color ImageMarginGradientBegin { get { return PanelColor; } }
            public override Color ImageMarginGradientMiddle { get { return PanelColor; } }
            public override Color ImageMarginGradientEnd { get { return PanelColor; } }
            public override Color SeparatorDark { get { return BorderColor; } }
            public override Color SeparatorLight { get { return BorderColor; } }
        }

        private sealed class DarkToolStripRenderer : ToolStripProfessionalRenderer
        {
            public DarkToolStripRenderer()
                : base(new DarkColorTable())
            {
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = TextPrimary;
                base.OnRenderItemText(e);
            }
        }
    }
}
