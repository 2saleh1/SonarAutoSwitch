using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace SonarAutoSwitch
{
    public class SettingsForm : Form
    {
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19;
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int EM_SETCUEBANNER = 0x1501;
        private const int SW_RESTORE = 9;
        private const string KeywordCueBanner = "Type keyword (e.g. TOZO, Sony)";

        private AppConfig _config;
        private readonly SonarAppContext _appContext;
        private List<AudioDeviceInfo> _currentDevices = new List<AudioDeviceInfo>();
        private string _pendingDefaultDevice = "";
        private bool _isPopulatingCombos;
        private bool _allowExitClose;
        private bool _testingDevicesOverride;
        private volatile bool _statusSetByTest;
        private int _sonarCheckGeneration;

        // UI Controls
        private DarkListBox _listPriorities;
        private DarkComboBox _comboActiveDevices;
        private TextBox _txtCustomKeyword;
        private DarkComboBox _comboDefaultDevice;
        private CheckBox _chkNotifications;
        private CheckBox _chkAutoStart;
        private Label _lblStatus;
        private Label _lblSaveFeedback;
        private Button _btnAddDetected;
        private Button _btnAddKeyword;
        private Button _btnRefresh;
        private Button _btnOpenLogs;
        private Button _btnSave;
        private Button _btnCancel;
        private Button _btnUp;
        private Button _btnDown;
        private Button _btnRemove;

        // Owned GDI / Timer resources
        private Font _fontBase;
        private Font _fontBold;
        private Font _fontSection;
        private Font _fontTitle;
        private Font _fontSmall;
        private Font _fontSmallBold;
        private Font _fontBadge;
        private Icon _ownedAppIcon;
        private readonly List<Image> _ownedIcons = new List<Image>();
        private System.Windows.Forms.Timer _feedbackTimer;

        // Color Palette (Catppuccin Mocha inspired dark theme)
        private static readonly Color BgDark = Color.FromArgb(24, 24, 37);
        private static readonly Color BgCard = Color.FromArgb(30, 30, 46);
        private static readonly Color BgInput = Color.FromArgb(49, 50, 68);
        private static readonly Color BgInputAlt = Color.FromArgb(43, 44, 61);
        private static readonly Color BgSelection = Color.FromArgb(65, 68, 92);
        private static readonly Color BorderDark = Color.FromArgb(59, 62, 84);
        private static readonly Color TextPrimary = Color.FromArgb(205, 214, 244);
        private static readonly Color TextMuted = Color.FromArgb(166, 173, 200);
        private static readonly Color AccentBlue = Color.FromArgb(137, 180, 250);
        private static readonly Color AccentGreen = Color.FromArgb(166, 227, 161);
        private static readonly Color AccentRed = Color.FromArgb(243, 139, 168);

        [DllImport("user32.dll")]
        private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public bool SkipShortcutForTesting { get; set; }

        public SettingsForm(AppConfig config, SonarAppContext appContext)
        {
            _config = config ?? new AppConfig();
            _appContext = appContext;

            InitializeFonts();
            InitializeComponents();
            LoadConfigData();
            RefreshDeviceLists();
        }

        private void InitializeFonts()
        {
            _fontBase = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            _fontBold = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            _fontSection = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            _fontTitle = new Font("Segoe UI", 13f, FontStyle.Bold);
            _fontSmall = new Font("Segoe UI", 8.5f, FontStyle.Regular);
            _fontSmallBold = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            _fontBadge = new Font("Segoe UI", 7.8f, FontStyle.Bold);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyDarkTitleBar();
            ApplyKeywordCueBanner();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (!_statusSetByTest)
            {
                CheckSonarStatusAsync();
            }
        }

        private void ApplyDarkTitleBar()
        {
            if (!this.IsHandleCreated) return;
            try
            {
                int darkMode = 1;
                int hr = DwmSetWindowAttribute(this.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));
                if (hr != 0)
                {
                    DwmSetWindowAttribute(this.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref darkMode, sizeof(int));
                }
            }
            catch { }
        }

        private void ApplyKeywordCueBanner()
        {
            if (_txtCustomKeyword != null && _txtCustomKeyword.IsHandleCreated)
            {
                try
                {
                    SendMessage(_txtCustomKeyword.Handle, EM_SETCUEBANNER, new IntPtr(1), KeywordCueBanner);
                }
                catch { }
            }
        }

        public void CenterOnPrimaryScreen()
        {
            try
            {
                Rectangle primary = Screen.PrimaryScreen.WorkingArea;
                this.StartPosition = FormStartPosition.Manual;
                this.Location = new Point(
                    primary.Left + Math.Max(0, (primary.Width - this.Width) / 2),
                    primary.Top + Math.Max(0, (primary.Height - this.Height) / 2));
            }
            catch { }
        }

        public void BringToFrontOfPrimaryScreen()
        {
            try
            {
                this.ShowInTaskbar = true;
                this.Opacity = 1;
                this.Visible = true;
                if (this.WindowState == FormWindowState.Minimized)
                {
                    this.WindowState = FormWindowState.Normal;
                }
                CenterOnPrimaryScreen();
                this.Show();
                ShowWindowAsync(this.Handle, SW_RESTORE);
                this.BringToFront();
                this.Activate();
                SetForegroundWindow(this.Handle);
                if (!_statusSetByTest)
                {
                    CheckSonarStatusAsync();
                }
            }
            catch (Exception ex)
            {
                SonarClient.Log("Error in BringToFrontOfPrimaryScreen: " + ex.Message);
            }
        }

        public void ForceCloseForExit()
        {
            _allowExitClose = true;
            this.Close();
        }

        public void SetDevicesForTesting(IEnumerable<AudioDeviceInfo> devices)
        {
            _testingDevicesOverride = true;
            _currentDevices = AudioHelper.FilterAndDeduplicateDevices(devices, true);
            RefreshDeviceLists();
            if (_listPriorities != null)
            {
                _listPriorities.Invalidate();
            }
        }

        public void SetSonarStatusForTesting(bool connected, int port, string targetName)
        {
            _statusSetByTest = true;
            Interlocked.Increment(ref _sonarCheckGeneration);
            ApplySonarStatus(connected, port, targetName);
        }

        private void ApplySonarStatus(bool connected, int port, string targetName)
        {
            if (_lblStatus == null) return;

            if (connected && port > 0)
            {
                string trimmedTarget = targetName != null ? targetName.Trim() : "";
                if (!string.IsNullOrEmpty(trimmedTarget))
                {
                    _lblStatus.Text = string.Format("Status: Connected (Port {0}) - {1}", port, trimmedTarget);
                }
                else
                {
                    _lblStatus.Text = string.Format("Status: Connected to SteelSeries Sonar (Port {0})", port);
                }
                _lblStatus.ForeColor = AccentGreen;
            }
            else
            {
                _lblStatus.Text = "Status: SteelSeries Sonar not detected";
                _lblStatus.ForeColor = AccentRed;
            }
        }

        private void CheckSonarStatusAsync()
        {
            int gen = Interlocked.Increment(ref _sonarCheckGeneration);
            if (_lblStatus != null)
            {
                _lblStatus.Text = "Status: Checking SteelSeries Sonar...";
                _lblStatus.ForeColor = TextMuted;
            }

            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                SonarStatusSnapshot snap = null;
                try
                {
                    snap = SonarClient.GetActiveSonarStatus();
                }
                catch { }

                if (this.IsDisposed || !this.IsHandleCreated) return;

                try
                {
                    this.BeginInvoke(new Action(delegate()
                    {
                        int currentGen = Interlocked.CompareExchange(ref _sonarCheckGeneration, 0, 0);
                        if (this.IsDisposed || _statusSetByTest || gen != currentGen)
                        {
                            return;
                        }

                        bool connected = snap != null && snap.IsConnected && snap.Port > 0;
                        int port = connected ? snap.Port : -1;
                        ApplySonarStatus(connected, port, null);
                    }));
                }
                catch { }
            });
        }

        private void InitializeComponents()
        {
            this.SuspendLayout();

            this.Text = "SonarAutoSwitch - Settings";
            this.AutoScaleDimensions = new SizeF(96F, 96F);
            this.AutoScaleMode = AutoScaleMode.Dpi;
            this.ClientSize = new Size(600, 628);
            this.StartPosition = FormStartPosition.Manual;
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = true;
            this.BackColor = BgDark;
            this.ForeColor = TextPrimary;
            this.Font = _fontBase;

            try
            {
                _ownedAppIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (_ownedAppIcon != null)
                {
                    this.Icon = _ownedAppIcon;
                }
            }
            catch { }

            // 1. Main scrollable content container (Dock.Fill added first so Top/Bottom reserve space)
            Panel mainPanel = new Panel
            {
                Location = new Point(0, 76),
                Size = new Size(600, 490),
                Dock = DockStyle.Fill,
                BackColor = BgDark,
                AutoScroll = true
            };

            // Card 1: Priority Devices
            Panel cardPriorities = CreateCardPanel(new Point(14, 12), new Size(572, 252));

            Label lblPrioTitle = new Label
            {
                Text = "Priority Devices (Checked Top-to-Bottom)",
                Font = _fontSection,
                ForeColor = AccentGreen,
                AutoSize = false,
                UseMnemonic = false,
                Location = new Point(14, 12),
                Size = new Size(544, 20)
            };
            cardPriorities.Controls.Add(lblPrioTitle);

            Label lblPrioHelp = new Label
            {
                Text = "The topmost active device receives all Sonar audio automatically.",
                Font = _fontSmall,
                ForeColor = TextMuted,
                AutoSize = false,
                AutoEllipsis = true,
                UseMnemonic = false,
                Location = new Point(14, 33),
                Size = new Size(544, 18)
            };
            cardPriorities.Controls.Add(lblPrioHelp);

            Panel listHostPanel = CreateBorderedInputHost(new Point(14, 56), new Size(434, 108), new Padding(1));
            _listPriorities = new DarkListBox
            {
                Name = "listPriorities",
                Dock = DockStyle.Fill,
                Font = _fontBase,
                BadgeFont = _fontBadge,
                DeviceResolver = ResolveDeviceForSelector
            };
            listHostPanel.Controls.Add(_listPriorities);
            cardPriorities.Controls.Add(listHostPanel);

            Image upIcon = CreateChevronIcon(true, TextPrimary);
            _ownedIcons.Add(upIcon);
            _btnUp = CreateActionButton("btnUp", "Up", new Point(458, 56), new Size(100, 32), upIcon, TextPrimary);
            _btnUp.Click += delegate(object s, EventArgs e) { MovePriorityItem(-1); };
            cardPriorities.Controls.Add(_btnUp);

            Image downIcon = CreateChevronIcon(false, TextPrimary);
            _ownedIcons.Add(downIcon);
            _btnDown = CreateActionButton("btnDown", "Down", new Point(458, 94), new Size(100, 32), downIcon, TextPrimary);
            _btnDown.Click += delegate(object s, EventArgs e) { MovePriorityItem(1); };
            cardPriorities.Controls.Add(_btnDown);

            Image removeIcon = CreateCloseXIcon(AccentRed);
            _ownedIcons.Add(removeIcon);
            _btnRemove = CreateActionButton("btnRemove", "Remove", new Point(458, 132), new Size(100, 32), removeIcon, AccentRed);
            _btnRemove.Click += delegate(object s, EventArgs e) { RemovePriorityItem(); };
            cardPriorities.Controls.Add(_btnRemove);

            _comboActiveDevices = new DarkComboBox
            {
                Name = "comboActiveDevices",
                Location = new Point(14, 175),
                Size = new Size(314, 26),
                Font = _fontBase,
                EmptyPlaceholder = "No selectable audio devices detected"
            };
            cardPriorities.Controls.Add(_comboActiveDevices);

            _btnAddDetected = CreateActionButton("btnAddDetected", "+ Add Device", new Point(336, 174), new Size(112, 28), null, TextPrimary);
            _btnAddDetected.Click += delegate(object s, EventArgs e) { AddSelectedDetected(); };
            cardPriorities.Controls.Add(_btnAddDetected);

            Image refreshIcon = CreateRefreshVectorIcon(AccentBlue);
            _ownedIcons.Add(refreshIcon);
            _btnRefresh = CreateActionButton("btnRefresh", "Refresh", new Point(458, 174), new Size(100, 28), refreshIcon, TextPrimary);
            _btnRefresh.Click += delegate(object s, EventArgs e)
            {
                _testingDevicesOverride = false;
                _statusSetByTest = false;
                RefreshDeviceLists();
                CheckSonarStatusAsync();
            };
            cardPriorities.Controls.Add(_btnRefresh);

            Panel kwHostPanel = CreateBorderedInputHost(new Point(14, 210), new Size(314, 28), new Padding(8, 5, 8, 4));
            _txtCustomKeyword = new TextBox
            {
                Name = "txtCustomKeyword",
                Dock = DockStyle.Fill,
                BackColor = BgInput,
                ForeColor = TextPrimary,
                BorderStyle = BorderStyle.None,
                Font = _fontBase
            };
            _txtCustomKeyword.HandleCreated += delegate(object s, EventArgs e) { ApplyKeywordCueBanner(); };
            _txtCustomKeyword.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    AddCustomKeyword();
                }
            };
            kwHostPanel.Controls.Add(_txtCustomKeyword);
            cardPriorities.Controls.Add(kwHostPanel);

            _btnAddKeyword = CreateActionButton("btnAddKeyword", "+ Add Keyword", new Point(336, 210), new Size(222, 28), null, TextPrimary);
            _btnAddKeyword.Click += delegate(object s, EventArgs e) { AddCustomKeyword(); };
            cardPriorities.Controls.Add(_btnAddKeyword);

            mainPanel.Controls.Add(cardPriorities);

            // Card 2: Fallback Default Device
            Panel cardDefault = CreateCardPanel(new Point(14, 274), new Size(572, 92));

            Label lblDefTitle = new Label
            {
                Text = "Fallback Default Device",
                Font = _fontSection,
                ForeColor = AccentBlue,
                AutoSize = false,
                UseMnemonic = false,
                Location = new Point(14, 12),
                Size = new Size(544, 20)
            };
            cardDefault.Controls.Add(lblDefTitle);

            Label lblDefHelp = new Label
            {
                Text = "Used automatically when no priority devices are connected.",
                Font = _fontSmall,
                ForeColor = TextMuted,
                AutoSize = false,
                AutoEllipsis = true,
                UseMnemonic = false,
                Location = new Point(14, 33),
                Size = new Size(544, 18)
            };
            cardDefault.Controls.Add(lblDefHelp);

            _comboDefaultDevice = new DarkComboBox
            {
                Name = "comboDefaultDevice",
                Location = new Point(14, 54),
                Size = new Size(544, 26),
                Font = _fontBase,
                EmptyPlaceholder = "No fallback device selected"
            };
            _comboDefaultDevice.SelectedIndexChanged += delegate(object s, EventArgs e)
            {
                if (_isPopulatingCombos) return;
                object selected = _comboDefaultDevice.SelectedItem;
                if (selected == null) return;

                var devItem = selected as DeviceComboItem;
                if (devItem != null && devItem.Device != null)
                {
                    _pendingDefaultDevice = devItem.Device.SelectorValue;
                }
                else
                {
                    var legItem = selected as LegacyDefaultItem;
                    _pendingDefaultDevice = legItem != null ? legItem.SavedValue : selected.ToString();
                }
            };
            cardDefault.Controls.Add(_comboDefaultDevice);

            mainPanel.Controls.Add(cardDefault);

            // Card 3: Options & Behavior
            Panel cardOptions = CreateCardPanel(new Point(14, 376), new Size(572, 102));

            Label lblOptionsTitle = new Label
            {
                Text = "Options & Behavior",
                Font = _fontSection,
                ForeColor = TextPrimary,
                AutoSize = false,
                UseMnemonic = false,
                Location = new Point(14, 10),
                Size = new Size(544, 20)
            };
            cardOptions.Controls.Add(lblOptionsTitle);

            _chkNotifications = new CheckBox
            {
                Name = "chkNotifications",
                Text = "Show desktop notification when audio output switches",
                Location = new Point(14, 36),
                Size = new Size(416, 24),
                ForeColor = TextPrimary,
                Font = _fontBase,
                UseMnemonic = false
            };
            cardOptions.Controls.Add(_chkNotifications);

            _chkAutoStart = new CheckBox
            {
                Name = "chkAutoStart",
                Text = "Launch SonarAutoSwitch automatically on Windows startup",
                Location = new Point(14, 64),
                Size = new Size(416, 24),
                ForeColor = TextPrimary,
                Font = _fontBase,
                UseMnemonic = false
            };
            cardOptions.Controls.Add(_chkAutoStart);

            Image logsIcon = CreateLogsVectorIcon(TextPrimary);
            _ownedIcons.Add(logsIcon);
            _btnOpenLogs = CreateActionButton("btnOpenLogs", "View Logs", new Point(446, 56), new Size(112, 32), logsIcon, TextPrimary);
            _btnOpenLogs.Click += delegate(object s, EventArgs e) { OpenLogFile(); };
            cardOptions.Controls.Add(_btnOpenLogs);

            mainPanel.Controls.Add(cardOptions);
            this.Controls.Add(mainPanel);

            // 2. Footer Action Bar
            Panel footerPanel = new Panel
            {
                Location = new Point(0, 566),
                Size = new Size(600, 62),
                Dock = DockStyle.Bottom,
                BackColor = BgCard
            };
            footerPanel.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(BorderDark))
                {
                    e.Graphics.DrawLine(pen, 0, 0, footerPanel.Width, 0);
                }
            };

            _lblSaveFeedback = new Label
            {
                Name = "lblSaveFeedback",
                Text = "",
                Location = new Point(14, 21),
                Size = new Size(276, 20),
                AutoSize = false,
                AutoEllipsis = true,
                Visible = false,
                ForeColor = AccentGreen,
                Font = _fontSmallBold,
                UseMnemonic = false
            };
            footerPanel.Controls.Add(_lblSaveFeedback);

            _btnSave = new Button
            {
                Name = "btnSave",
                Text = "Save & Apply",
                Font = _fontBold,
                Size = new Size(140, 36),
                Location = new Point(302, 13),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                BackColor = AccentGreen,
                ForeColor = Color.FromArgb(17, 17, 27),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                UseMnemonic = false
            };
            _btnSave.FlatAppearance.BorderSize = 0;
            _btnSave.Click += delegate(object s, EventArgs e) { SaveAndApply(); };
            footerPanel.Controls.Add(_btnSave);

            _btnCancel = new Button
            {
                Name = "btnCancel",
                Text = "Hide to Tray",
                Font = _fontBase,
                Size = new Size(120, 36),
                Location = new Point(452, 13),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                BackColor = BgInput,
                ForeColor = TextPrimary,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                UseMnemonic = false
            };
            _btnCancel.FlatAppearance.BorderColor = BorderDark;
            _btnCancel.FlatAppearance.BorderSize = 1;
            _btnCancel.Click += delegate(object s, EventArgs e) { this.Hide(); };
            footerPanel.Controls.Add(_btnCancel);

            this.CancelButton = _btnCancel;
            this.Controls.Add(footerPanel);

            // 3. Header Panel
            Panel headerPanel = new Panel
            {
                Location = new Point(0, 0),
                Size = new Size(600, 76),
                Dock = DockStyle.Top,
                BackColor = BgCard
            };
            headerPanel.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                DrawHeaderHeadphoneEmblem(e.Graphics, new Rectangle(16, 22, 28, 28));
                using (var pen = new Pen(BorderDark))
                {
                    e.Graphics.DrawLine(pen, 0, headerPanel.Height - 1, headerPanel.Width, headerPanel.Height - 1);
                }
            };

            Label titleLabel = new Label
            {
                Text = "Sonar Auto Switcher",
                Font = _fontTitle,
                ForeColor = AccentBlue,
                AutoSize = false,
                UseMnemonic = false,
                Location = new Point(54, 10),
                Size = new Size(517, 24)
            };
            headerPanel.Controls.Add(titleLabel);

            _lblStatus = new Label
            {
                Name = "lblStatus",
                Text = "Status: Checking SteelSeries Sonar...",
                Font = _fontSmall,
                ForeColor = TextMuted,
                AutoSize = false,
                AutoEllipsis = true,
                UseMnemonic = false,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Location = new Point(55, 36),
                Size = new Size(517, 34)
            };
            headerPanel.Controls.Add(_lblStatus);
            this.Controls.Add(headerPanel);

            _feedbackTimer = new System.Windows.Forms.Timer { Interval = 4000 };
            _feedbackTimer.Tick += delegate(object s, EventArgs e)
            {
                _feedbackTimer.Stop();
                if (_lblSaveFeedback != null && !_lblSaveFeedback.IsDisposed)
                {
                    _lblSaveFeedback.Visible = false;
                }
            };

            CenterOnPrimaryScreen();
            this.ResumeLayout(false);
            this.PerformLayout();
        }

        private Panel CreateCardPanel(Point loc, Size sz)
        {
            var card = new Panel
            {
                Location = loc,
                Size = sz,
                BackColor = BgCard,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            card.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(BorderDark))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
                }
            };
            return card;
        }

        private Panel CreateBorderedInputHost(Point loc, Size sz, Padding padding)
        {
            var host = new Panel
            {
                Location = loc,
                Size = sz,
                BackColor = BgInput,
                Padding = padding
            };
            host.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(BorderDark))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, host.Width - 1, host.Height - 1);
                }
            };
            return host;
        }

        private Button CreateActionButton(string name, string text, Point loc, Size sz, Image icon, Color foreColor)
        {
            var btn = new Button
            {
                Name = name,
                Text = text,
                Location = loc,
                Size = sz,
                BackColor = BgInput,
                ForeColor = foreColor,
                FlatStyle = FlatStyle.Flat,
                Font = _fontSmall,
                Cursor = Cursors.Hand,
                UseMnemonic = false
            };
            btn.FlatAppearance.BorderColor = BorderDark;
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.MouseOverBackColor = BgSelection;
            btn.FlatAppearance.MouseDownBackColor = BgInputAlt;

            if (icon != null)
            {
                btn.Image = icon;
                btn.ImageAlign = ContentAlignment.MiddleLeft;
                btn.TextAlign = ContentAlignment.MiddleCenter;
                btn.TextImageRelation = TextImageRelation.ImageBeforeText;
                btn.Padding = new Padding(8, 0, 6, 0);
            }

            return btn;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                this.Hide();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowExitClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                this.Hide();
                return;
            }

            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_feedbackTimer != null)
                {
                    try
                    {
                        _feedbackTimer.Stop();
                        _feedbackTimer.Dispose();
                    }
                    catch { }
                    _feedbackTimer = null;
                }

                for (int i = 0; i < _ownedIcons.Count; i++)
                {
                    try { _ownedIcons[i].Dispose(); } catch { }
                }
                _ownedIcons.Clear();

                if (_ownedAppIcon != null)
                {
                    try { _ownedAppIcon.Dispose(); } catch { }
                    _ownedAppIcon = null;
                }

                DisposeFontSafe(ref _fontBase);
                DisposeFontSafe(ref _fontBold);
                DisposeFontSafe(ref _fontSection);
                DisposeFontSafe(ref _fontTitle);
                DisposeFontSafe(ref _fontSmall);
                DisposeFontSafe(ref _fontSmallBold);
                DisposeFontSafe(ref _fontBadge);
            }
            base.Dispose(disposing);
        }

        private static void DisposeFontSafe(ref Font font)
        {
            if (font != null)
            {
                try { font.Dispose(); } catch { }
                font = null;
            }
        }

        private void LoadConfigData()
        {
            _listPriorities.Items.Clear();
            if (_config.PriorityDevices != null)
            {
                for (int i = 0; i < _config.PriorityDevices.Count; i++)
                {
                    string item = _config.PriorityDevices[i];
                    if (!string.IsNullOrWhiteSpace(item))
                    {
                        _listPriorities.Items.Add(item);
                    }
                }
            }

            _pendingDefaultDevice = _config.DefaultDevice ?? "";
            _chkNotifications.Checked = _config.ShowNotifications;
            _chkAutoStart.Checked = _config.AutoStartWithWindows;
        }

        private void RefreshDeviceLists()
        {
            List<AudioDeviceInfo> devices = _testingDevicesOverride
                ? (_currentDevices ?? new List<AudioDeviceInfo>())
                : AudioHelper.GetSelectableRenderDevices(true);

            _currentDevices = devices;

            _isPopulatingCombos = true;
            try
            {
                _comboActiveDevices.Items.Clear();
                _comboDefaultDevice.Items.Clear();

                for (int i = 0; i < devices.Count; i++)
                {
                    var item = new DeviceComboItem(devices[i]);
                    _comboActiveDevices.Items.Add(item);
                    _comboDefaultDevice.Items.Add(item);
                }

                if (_comboActiveDevices.Items.Count > 0)
                {
                    _comboActiveDevices.SelectedIndex = 0;
                }
                else
                {
                    _comboActiveDevices.SelectedIndex = -1;
                }

                string targetDefault = _pendingDefaultDevice ?? "";
                if (!string.IsNullOrWhiteSpace(targetDefault))
                {
                    string normTarget = AudioHelper.NormalizeForMatch(targetDefault);
                    int matchIdx = -1;
                    for (int i = 0; i < _comboDefaultDevice.Items.Count; i++)
                    {
                        var devItem = _comboDefaultDevice.Items[i] as DeviceComboItem;
                        if (devItem != null && devItem.Device != null)
                        {
                            if (string.Equals(devItem.Device.Id, targetDefault, StringComparison.OrdinalIgnoreCase) ||
                                AudioHelper.NormalizeForMatch(devItem.Device.SelectorValue) == normTarget ||
                                AudioHelper.NormalizeForMatch(devItem.Device.SelectableLabel) == normTarget)
                            {
                                matchIdx = i;
                                break;
                            }
                        }
                        else if (AudioHelper.NormalizeForMatch(_comboDefaultDevice.Items[i].ToString()) == normTarget)
                        {
                            matchIdx = i;
                            break;
                        }
                    }

                    if (matchIdx < 0)
                    {
                        for (int i = 0; i < _comboDefaultDevice.Items.Count; i++)
                        {
                            var devItem = _comboDefaultDevice.Items[i] as DeviceComboItem;
                            if (devItem != null && devItem.Device != null &&
                                AudioHelper.NormalizeForMatch(devItem.Device.DisplayName) == normTarget)
                            {
                                matchIdx = i;
                                break;
                            }
                        }
                    }

                    if (matchIdx >= 0)
                    {
                        _comboDefaultDevice.SelectedIndex = matchIdx;
                    }
                    else
                    {
                        var legacy = new LegacyDefaultItem(targetDefault);
                        _comboDefaultDevice.Items.Insert(0, legacy);
                        _comboDefaultDevice.SelectedIndex = 0;
                    }
                }
                else
                {
                    _comboDefaultDevice.SelectedIndex = -1;
                }
            }
            finally
            {
                _isPopulatingCombos = false;
            }

            _comboActiveDevices.Invalidate();
            _comboDefaultDevice.Invalidate();
            _listPriorities.Invalidate();
        }

        private AudioDeviceInfo ResolveDeviceForSelector(string selector)
        {
            if (string.IsNullOrWhiteSpace(selector) || _currentDevices == null || _currentDevices.Count == 0)
            {
                return null;
            }

            AudioDeviceInfo activeMatch = AudioHelper.FindMatchingDevice(_currentDevices, selector);
            if (activeMatch != null) return activeMatch;

            // Also match unplugged known devices for display status badges in priority list
            string normSelector = AudioHelper.NormalizeForMatch(selector);
            for (int i = 0; i < _currentDevices.Count; i++)
            {
                AudioDeviceInfo dev = _currentDevices[i];
                if (dev == null) continue;
                if (string.Equals(dev.Id, selector, StringComparison.OrdinalIgnoreCase) ||
                    AudioHelper.NormalizeForMatch(dev.SelectorValue) == normSelector ||
                    AudioHelper.NormalizeForMatch(dev.DisplayName) == normSelector)
                {
                    return dev;
                }
            }

            return null;
        }

        private void AddSelectedDetected()
        {
            var item = _comboActiveDevices.SelectedItem as DeviceComboItem;
            if (item == null || item.Device == null) return;

            string selector = item.Device.SelectorValue;
            if (string.IsNullOrWhiteSpace(selector)) return;

            if (!ContainsPriorityIgnoreCase(selector))
            {
                _listPriorities.Items.Add(selector);
            }
        }

        private void AddCustomKeyword()
        {
            string kw = (_txtCustomKeyword.Text ?? "").Trim();
            if (string.IsNullOrEmpty(kw)) return;
            if (kw.StartsWith("Or type keyword", StringComparison.OrdinalIgnoreCase) ||
                kw.StartsWith("Type keyword", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!ContainsPriorityIgnoreCase(kw))
            {
                _listPriorities.Items.Add(kw);
                _txtCustomKeyword.Text = "";
            }
        }

        private bool ContainsPriorityIgnoreCase(string candidate)
        {
            string normCandidate = AudioHelper.NormalizeForMatch(candidate);
            if (string.IsNullOrEmpty(normCandidate)) return false;

            for (int i = 0; i < _listPriorities.Items.Count; i++)
            {
                string existing = _listPriorities.Items[i] != null ? _listPriorities.Items[i].ToString() : "";
                if (AudioHelper.NormalizeForMatch(existing) == normCandidate)
                {
                    return true;
                }
            }
            return false;
        }

        private void MovePriorityItem(int direction)
        {
            int idx = _listPriorities.SelectedIndex;
            if (idx < 0) return;

            int newIdx = idx + direction;
            if (newIdx < 0 || newIdx >= _listPriorities.Items.Count) return;

            object item = _listPriorities.Items[idx];
            _listPriorities.Items.RemoveAt(idx);
            _listPriorities.Items.Insert(newIdx, item);
            _listPriorities.SelectedIndex = newIdx;
        }

        private void RemovePriorityItem()
        {
            int idx = _listPriorities.SelectedIndex;
            if (idx < 0) return;
            _listPriorities.Items.RemoveAt(idx);
        }

        private void SaveAndApply()
        {
            var newList = new List<string>();
            for (int i = 0; i < _listPriorities.Items.Count; i++)
            {
                object item = _listPriorities.Items[i];
                if (item != null)
                {
                    newList.Add(item.ToString());
                }
            }

            string selectedDefault = "";
            if (_comboDefaultDevice.SelectedItem is DeviceComboItem)
            {
                selectedDefault = ((DeviceComboItem)_comboDefaultDevice.SelectedItem).Device.SelectorValue;
            }
            else if (_comboDefaultDevice.SelectedItem is LegacyDefaultItem)
            {
                selectedDefault = ((LegacyDefaultItem)_comboDefaultDevice.SelectedItem).SavedValue;
            }
            else
            {
                selectedDefault = (_comboDefaultDevice.Text ?? "").Trim();
            }

            _config.PriorityDevices = newList;
            _config.DefaultDevice = selectedDefault;
            _pendingDefaultDevice = selectedDefault;
            _config.ShowNotifications = _chkNotifications.Checked;
            _config.AutoStartWithWindows = _chkAutoStart.Checked;

            bool hasConfigDirOverride = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR"));
            if (_appContext != null || hasConfigDirOverride)
            {
                _config.Save();
            }

            if (!SkipShortcutForTesting && _appContext != null && !hasConfigDirOverride)
            {
                ConfigureStartupShortcut(_config.AutoStartWithWindows);
            }

            if (_appContext != null)
            {
                _appContext.NotifyConfigUpdated(_config);
            }

            _listPriorities.Invalidate();

            if (_lblSaveFeedback != null)
            {
                _lblSaveFeedback.Text = "Settings saved and applied.";
                _lblSaveFeedback.Visible = true;
                if (_feedbackTimer != null)
                {
                    _feedbackTimer.Stop();
                    _feedbackTimer.Start();
                }
            }
        }

        public static void ConfigureStartupShortcut(bool enable)
        {
            if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR")))
            {
                return;
            }

            try
            {
                string startupPath = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
                string lnkPath = Path.Combine(startupPath, "SonarAutoSwitch.lnk");

                if (!enable)
                {
                    if (File.Exists(lnkPath)) File.Delete(lnkPath);
                }
                else
                {
                    string exePath = Application.ExecutablePath;
                    CreateShortcut(lnkPath, exePath, "--silent");
                }
            }
            catch (Exception ex)
            {
                SonarClient.Log("Error updating startup shortcut: " + ex.Message);
            }
        }

        public static void CreateShortcut(string shortcutPath, string targetPath, string arguments = "")
        {
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;
                dynamic shell = Activator.CreateInstance(shellType);
                dynamic shortcut = shell.CreateShortcut(shortcutPath);
                shortcut.TargetPath = targetPath;
                if (!string.IsNullOrEmpty(arguments))
                {
                    shortcut.Arguments = arguments;
                }
                shortcut.WorkingDirectory = Path.GetDirectoryName(targetPath);
                shortcut.Description = "Sonar Auto Switcher";
                shortcut.IconLocation = targetPath + ",0";
                shortcut.Save();
            }
            catch { }
        }

        private void OpenLogFile()
        {
            try
            {
                string logPath = SonarClient.LogPath;
                if (File.Exists(logPath))
                {
                    Process.Start("notepad.exe", "\"" + logPath + "\"");
                }
                else
                {
                    MessageBox.Show(
                        "No log file has been created yet.",
                        "SonarAutoSwitch",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Unable to open log file: " + ex.Message,
                    "SonarAutoSwitch",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private static void DrawHeaderHeadphoneEmblem(Graphics g, Rectangle bounds)
        {
            using (var badgeBrush = new SolidBrush(Color.FromArgb(42, 48, 72)))
            using (var ringPen = new Pen(AccentBlue, 1.4f))
            using (var cupBrush = new SolidBrush(AccentBlue))
            using (var arcPen = new Pen(AccentBlue, 2.0f))
            {
                g.FillEllipse(badgeBrush, bounds);
                g.DrawEllipse(ringPen, bounds.X + 1, bounds.Y + 1, bounds.Width - 2, bounds.Height - 2);

                int cx = bounds.X + bounds.Width / 2;
                int cy = bounds.Y + bounds.Height / 2;
                g.DrawArc(arcPen, cx - 7, cy - 6, 14, 13, 180, 180);
                g.FillRectangle(cupBrush, cx - 8, cy, 3, 7);
                g.FillRectangle(cupBrush, cx + 5, cy, 3, 7);
            }
        }

        private static Bitmap CreateChevronIcon(bool up, Color color)
        {
            var bmp = new Bitmap(14, 14);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var pen = new Pen(color, 1.8f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    if (up)
                    {
                        g.DrawLine(pen, 3, 9, 7, 5);
                        g.DrawLine(pen, 7, 5, 11, 9);
                    }
                    else
                    {
                        g.DrawLine(pen, 3, 5, 7, 9);
                        g.DrawLine(pen, 7, 9, 11, 5);
                    }
                }
            }
            return bmp;
        }

        private static Bitmap CreateCloseXIcon(Color color)
        {
            var bmp = new Bitmap(14, 14);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var pen = new Pen(color, 1.7f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, 3, 3, 11, 11);
                    g.DrawLine(pen, 11, 3, 3, 11);
                }
            }
            return bmp;
        }

        private static Bitmap CreateRefreshVectorIcon(Color color)
        {
            var bmp = new Bitmap(14, 14);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var pen = new Pen(color, 1.6f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawArc(pen, 2, 2, 10, 10, 35, 275);
                    g.DrawLine(pen, 10, 2, 12, 5);
                    g.DrawLine(pen, 12, 5, 9, 5);
                }
            }
            return bmp;
        }

        private static Bitmap CreateLogsVectorIcon(Color color)
        {
            var bmp = new Bitmap(14, 14);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var pen = new Pen(color, 1.3f))
                {
                    g.DrawRectangle(pen, 2, 1, 10, 11);
                    g.DrawLine(pen, 4, 4, 10, 4);
                    g.DrawLine(pen, 4, 7, 10, 7);
                    g.DrawLine(pen, 4, 10, 8, 10);
                }
            }
            return bmp;
        }

        private sealed class DeviceComboItem
        {
            public readonly AudioDeviceInfo Device;

            public DeviceComboItem(AudioDeviceInfo device)
            {
                Device = device;
            }

            public override string ToString()
            {
                return Device != null ? Device.SelectableLabel : "";
            }
        }

        private sealed class LegacyDefaultItem
        {
            public readonly string SavedValue;

            public LegacyDefaultItem(string savedValue)
            {
                SavedValue = savedValue ?? "";
            }

            public override string ToString()
            {
                return SavedValue;
            }
        }

        private sealed class DarkComboBox : ComboBox
        {
            private const int WM_PAINT = 0x000F;
            private const int WM_PRINT = 0x0317;
            private const int WM_PRINTCLIENT = 0x0318;

            public string EmptyPlaceholder { get; set; }

            public DarkComboBox()
            {
                this.DrawMode = DrawMode.OwnerDrawFixed;
                this.DropDownStyle = ComboBoxStyle.DropDownList;
                this.FlatStyle = FlatStyle.Flat;
                this.BackColor = BgInput;
                this.ForeColor = TextPrimary;
                this.IntegralHeight = false;
            }

            protected override void OnDrawItem(DrawItemEventArgs e)
            {
                if (e.Bounds.Width <= 0 || e.Bounds.Height <= 0) return;

                bool isEditArea = (e.State & DrawItemState.ComboBoxEdit) != 0;
                bool isSelected = (e.State & DrawItemState.Selected) != 0;

                Color bg = isEditArea ? BgInput : (isSelected ? BgSelection : BgCard);
                using (var bgBrush = new SolidBrush(bg))
                {
                    e.Graphics.FillRectangle(bgBrush, e.Bounds);
                }

                if (e.Index >= 0 && e.Index < this.Items.Count)
                {
                    object item = this.Items[e.Index];
                    string text = item != null ? item.ToString() : "";
                    int textLeft = e.Bounds.Left + 8;

                    var devItem = item as DeviceComboItem;
                    if (devItem != null && devItem.Device != null)
                    {
                        Color dotColor = devItem.Device.IsActive ? AccentGreen : TextMuted;
                        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                        using (var dotBrush = new SolidBrush(dotColor))
                        {
                            int dotSize = 7;
                            int dotY = e.Bounds.Top + (e.Bounds.Height - dotSize) / 2;
                            e.Graphics.FillEllipse(dotBrush, e.Bounds.Left + 8, dotY, dotSize, dotSize);
                        }
                        textLeft = e.Bounds.Left + 21;
                    }

                    var textRect = new Rectangle(
                        textLeft,
                        e.Bounds.Top,
                        Math.Max(1, e.Bounds.Right - textLeft - 4),
                        e.Bounds.Height);

                    TextRenderer.DrawText(
                        e.Graphics,
                        text,
                        this.Font,
                        textRect,
                        TextPrimary,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
            }

            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);

                if (m.Msg == WM_PAINT || m.Msg == WM_PRINT || m.Msg == WM_PRINTCLIENT)
                {
                    Graphics g = null;
                    try
                    {
                        g = m.WParam != IntPtr.Zero
                            ? Graphics.FromHdc(m.WParam)
                            : Graphics.FromHwnd(this.Handle);

                        PaintDarkChrome(g);
                    }
                    catch { }
                    finally
                    {
                        if (g != null)
                        {
                            g.Dispose();
                        }
                    }
                }
            }

            private void PaintDarkChrome(Graphics g)
            {
                if (g == null || this.Width <= 2 || this.Height <= 2) return;

                int buttonW = Math.Min(this.Width - 4, Math.Max(18, SystemInformation.VerticalScrollBarWidth + 2));
                var arrowRect = new Rectangle(this.Width - buttonW, 1, buttonW - 1, this.Height - 2);

                if (this.SelectedIndex < 0)
                {
                    var interiorRect = new Rectangle(1, 1, Math.Max(1, this.Width - buttonW - 1), this.Height - 2);
                    using (var bgBrush = new SolidBrush(BgInput))
                    {
                        g.FillRectangle(bgBrush, interiorRect);
                    }

                    if (!string.IsNullOrEmpty(EmptyPlaceholder))
                    {
                        var textRect = new Rectangle(8, 1, Math.Max(1, interiorRect.Width - 10), interiorRect.Height);
                        TextRenderer.DrawText(
                            g,
                            EmptyPlaceholder,
                            this.Font,
                            textRect,
                            TextMuted,
                            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                    }
                }
                else
                {
                    // Overpaint the native 2px light inner frame that FlatStyle ComboBox draws around the edit area
                    using (var innerPen = new Pen(BgInput, 2f))
                    {
                        g.DrawRectangle(innerPen, 2, 2, Math.Max(1, this.Width - buttonW - 3), Math.Max(1, this.Height - 4));
                    }
                }

                using (var btnBrush = new SolidBrush(BgInput))
                {
                    g.FillRectangle(btnBrush, arrowRect);
                }

                g.SmoothingMode = SmoothingMode.AntiAlias;
                int cx = arrowRect.X + arrowRect.Width / 2;
                int cy = arrowRect.Y + arrowRect.Height / 2;
                Color chevronColor = this.Focused ? AccentBlue : TextMuted;
                using (var chevPen = new Pen(chevronColor, 1.6f))
                {
                    chevPen.StartCap = LineCap.Round;
                    chevPen.EndCap = LineCap.Round;
                    g.DrawLine(chevPen, cx - 4, cy - 2, cx, cy + 2);
                    g.DrawLine(chevPen, cx, cy + 2, cx + 4, cy - 2);
                }

                Color borderColor = this.Focused ? AccentBlue : BorderDark;
                using (var borderPen = new Pen(borderColor))
                {
                    g.DrawRectangle(borderPen, 0, 0, this.Width - 1, this.Height - 1);
                }
            }
        }

        private sealed class DarkListBox : ListBox
        {
            private Font _badgeFont;

            public Font BadgeFont
            {
                get { return _badgeFont; }
                set
                {
                    _badgeFont = value;
                    UpdateScaledItemHeight();
                }
            }

            public Func<string, AudioDeviceInfo> DeviceResolver { get; set; }

            public DarkListBox()
            {
                this.DrawMode = DrawMode.OwnerDrawFixed;
                this.IntegralHeight = false;
                this.BorderStyle = BorderStyle.None;
                this.BackColor = BgInput;
                this.ForeColor = TextPrimary;
                UpdateScaledItemHeight();
            }

            protected override void OnFontChanged(EventArgs e)
            {
                base.OnFontChanged(e);
                UpdateScaledItemHeight();
            }

            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                UpdateScaledItemHeight();
            }

            protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
            {
                base.ScaleControl(factor, specified);
                UpdateScaledItemHeight();
            }

            private void UpdateScaledItemHeight()
            {
                if (this.IsDisposed || this.Disposing) return;

                int fontH = 17;
                try
                {
                    if (this.Font != null)
                    {
                        fontH = this.Font.Height;
                    }
                }
                catch (ArgumentException) { }

                int badgeH = fontH;
                try
                {
                    if (_badgeFont != null)
                    {
                        badgeH = _badgeFont.Height;
                    }
                }
                catch (ArgumentException) { }

                int targetHeight = Math.Max(24, Math.Max(fontH, badgeH) + 7);
                if (this.ItemHeight != targetHeight)
                {
                    this.ItemHeight = targetHeight;
                }
            }

            protected override void OnDrawItem(DrawItemEventArgs e)
            {
                if (e.Bounds.Width <= 0 || e.Bounds.Height <= 0) return;

                if (e.Index < 0 || e.Index >= this.Items.Count)
                {
                    using (var emptyBrush = new SolidBrush(BgInput))
                    {
                        e.Graphics.FillRectangle(emptyBrush, e.Bounds);
                    }
                    return;
                }

                bool isSelected = (e.State & DrawItemState.Selected) != 0;
                Color rowBg = isSelected ? BgSelection : ((e.Index % 2 == 0) ? BgInput : BgInputAlt);
                using (var rowBrush = new SolidBrush(rowBg))
                {
                    e.Graphics.FillRectangle(rowBrush, e.Bounds);
                }

                if (isSelected)
                {
                    using (var barBrush = new SolidBrush(AccentBlue))
                    {
                        e.Graphics.FillRectangle(barBrush, e.Bounds.Left, e.Bounds.Top + 2, 3, Math.Max(1, e.Bounds.Height - 4));
                    }
                }
                else
                {
                    using (var divPen = new Pen(BorderDark))
                    {
                        e.Graphics.DrawLine(divPen, e.Bounds.Left + 6, e.Bounds.Bottom - 1, e.Bounds.Right - 6, e.Bounds.Bottom - 1);
                    }
                }

                Font badgeFont = BadgeFont ?? this.Font;
                string rankText = "#" + (e.Index + 1);
                string rankMeasureText = (e.Index + 1) >= 100 ? rankText : "#99";
                Size rankMeasured = TextRenderer.MeasureText(e.Graphics, rankMeasureText, badgeFont);
                int rankW = Math.Max(26, rankMeasured.Width + 4);

                Size activeMeasured = TextRenderer.MeasureText(e.Graphics, "Active", badgeFont);
                Size offlineMeasured = TextRenderer.MeasureText(e.Graphics, "Offline", badgeFont);
                int badgeTextH = Math.Max(rankMeasured.Height, Math.Max(activeMeasured.Height, offlineMeasured.Height));
                int badgeH = Math.Min(e.Bounds.Height - 4, Math.Max(14, Math.Max(e.Bounds.Height - 8, badgeTextH + 2)));
                int badgeY = e.Bounds.Top + (e.Bounds.Height - badgeH) / 2;

                var rankRect = new Rectangle(e.Bounds.Left + 7, badgeY, rankW, badgeH);
                using (var rankBg = new SolidBrush(isSelected ? AccentBlue : BgCard))
                {
                    e.Graphics.FillRectangle(rankBg, rankRect);
                }
                Color rankFg = isSelected ? Color.FromArgb(17, 17, 27) : TextMuted;
                TextRenderer.DrawText(
                    e.Graphics,
                    rankText,
                    badgeFont,
                    rankRect,
                    rankFg,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

                string rawSelector = this.Items[e.Index] != null ? this.Items[e.Index].ToString() : "";
                AudioDeviceInfo matched = DeviceResolver != null ? DeviceResolver(rawSelector) : null;

                string displayText = rawSelector;
                if (matched != null && rawSelector.StartsWith("{0.0.0.", StringComparison.OrdinalIgnoreCase))
                {
                    displayText = matched.SelectableLabel;
                }

                int rightReserved = 8;
                if (DeviceResolver != null)
                {
                    bool isActive = matched != null && matched.IsActive;
                    string statusText = isActive ? "Active" : "Offline";
                    Color statusFg = isActive ? AccentGreen : TextMuted;
                    Color statusBg = isActive ? Color.FromArgb(35, 58, 46) : BgCard;

                    int pillW = Math.Max(48, Math.Max(activeMeasured.Width, offlineMeasured.Width) + 6);
                    var pillRect = new Rectangle(e.Bounds.Right - pillW - 6, badgeY, pillW, badgeH);
                    using (var pillBrush = new SolidBrush(statusBg))
                    {
                        e.Graphics.FillRectangle(pillBrush, pillRect);
                    }
                    TextRenderer.DrawText(
                        e.Graphics,
                        statusText,
                        badgeFont,
                        pillRect,
                        statusFg,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    rightReserved = pillW + 12;
                }

                int textLeft = rankRect.Right + 8;
                var textRect = new Rectangle(
                    textLeft,
                    e.Bounds.Top,
                    Math.Max(1, e.Bounds.Right - textLeft - rightReserved),
                    e.Bounds.Height);

                TextRenderer.DrawText(
                    e.Graphics,
                    displayText,
                    this.Font,
                    textRect,
                    TextPrimary,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }
}
