using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace SonarAutoSwitch
{
    public class SonarAppContext : ApplicationContext
    {
        private const int WorkerIntervalMs = 1500;
        private const int DriftAuditCycleCount = 10;
        private const int MaxTooltipLength = 63;
        private const int MaxMenuTargetLength = 38;

        private static readonly Color BgCard = Color.FromArgb(30, 30, 46);
        private static readonly Color BgInput = Color.FromArgb(49, 50, 68);
        private static readonly Color BorderDark = Color.FromArgb(59, 62, 84);
        private static readonly Color TextPrimary = Color.FromArgb(205, 214, 244);
        private static readonly Color TextMuted = Color.FromArgb(166, 173, 200);
        private static readonly Color AccentBlue = Color.FromArgb(137, 180, 250);
        private static readonly Color AccentGreen = Color.FromArgb(166, 227, 161);
        private static readonly Color AccentRed = Color.FromArgb(243, 139, 168);

        private readonly object _stateLock = new object();
        private readonly object _switchLock = new object();
        private readonly ManualResetEvent _stopEvent = new ManualResetEvent(false);

        private AppConfig _config;
        private NotifyIcon _trayIcon;
        private Icon _ownedAppIcon;
        private ContextMenuStrip _trayMenu;
        private SettingsForm _settingsForm;
        private Thread _workerThread;
        private Thread _ipcThread;
        private volatile bool _isRunning = true;
        private bool _disposed;
        private string _currentTargetId;
        private string _currentTargetName;
        private int _cachedPort = -1;
        private int _isRefreshingStatus;
        private DateTime _lastAsyncProbeUtc = DateTime.MinValue;
        private Control _invoker;

        public SonarAppContext(AppConfig config, bool startSilent)
            : this(config, startSilent, true)
        {
        }

        public SonarAppContext(AppConfig config, bool startSilent, bool startBackgroundServices)
        {
            _config = config ?? new AppConfig();

            _invoker = new Control();
            IntPtr forcedHandle = _invoker.Handle;
            if (forcedHandle == IntPtr.Zero)
            {
                SonarClient.Log("Warning: UI invoker handle could not be initialized.");
            }

            if (startBackgroundServices)
            {
                InitializeTray();
                StartIpcListener();
                StartAudioWorker();

                if (!startSilent)
                {
                    ShowSettingsWindow();
                }
            }
        }

        private void InitializeTray()
        {
            try
            {
                _trayMenu = CreateTrayMenu();

                Icon iconToUse = null;
                try
                {
                    _ownedAppIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                    iconToUse = _ownedAppIcon;
                }
                catch { }

                if (iconToUse == null)
                {
                    iconToUse = SystemIcons.Application;
                }

                _trayIcon = new NotifyIcon
                {
                    Text = FormatTrayTooltip(false, -1, null),
                    ContextMenuStrip = _trayMenu,
                    Icon = iconToUse,
                    Visible = true
                };

                _trayIcon.MouseClick += delegate(object s, MouseEventArgs e)
                {
                    if (e.Button == MouseButtons.Left)
                    {
                        ShowSettingsWindow();
                    }
                };
                _trayIcon.DoubleClick += delegate(object s, EventArgs e)
                {
                    ShowSettingsWindow();
                };
            }
            catch (Exception ex)
            {
                SonarClient.Log("Error initializing tray icon: " + ex.Message);
            }
        }

        public ContextMenuStrip CreateTrayMenu()
        {
            bool connected;
            int port;
            string targetName;
            GetCurrentStatusSnapshot(out connected, out port, out targetName);

            ContextMenuStrip menu = CreateTrayMenu(connected, port, targetName);
            menu.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                RefreshLiveTrayMenuStatus(menu);
            };
            return menu;
        }

        public ContextMenuStrip CreateTrayMenu(bool connected, int port, string activeTargetName)
        {
            var ownedResources = new List<IDisposable>();
            var regularFont = new Font("Segoe UI", 9f, FontStyle.Regular);
            var boldFont = new Font("Segoe UI", 9f, FontStyle.Bold);
            ownedResources.Add(regularFont);
            ownedResources.Add(boldFont);

            var menu = new ContextMenuStrip
            {
                BackColor = BgCard,
                ForeColor = TextPrimary,
                Font = regularFont,
                ShowImageMargin = true,
                ShowCheckMargin = false,
                Renderer = new DarkToolStripRenderer()
            };

            var itemTitle = new ToolStripMenuItem("Sonar Auto Switcher")
            {
                Enabled = false,
                Font = boldFont,
                ForeColor = AccentBlue,
                Padding = new Padding(0, 2, 10, 2)
            };
            menu.Items.Add(itemTitle);

            var itemStatus = new ToolStripMenuItem
            {
                Name = "trayItemStatus",
                Enabled = false,
                Font = regularFont,
                ForeColor = TextMuted,
                Padding = new Padding(0, 2, 12, 2)
            };
            menu.Items.Add(itemStatus);

            menu.Items.Add(new ToolStripSeparator());

            Image settingsIcon = CreateSettingsVectorIcon();
            ownedResources.Add(settingsIcon);
            var itemSettings = new ToolStripMenuItem("Settings...", settingsIcon, delegate(object s, EventArgs e)
            {
                ShowSettingsWindow();
            })
            {
                Font = boldFont,
                ForeColor = TextPrimary,
                Padding = new Padding(0, 2, 10, 2)
            };
            menu.Items.Add(itemSettings);

            Image switchIcon = CreateSwitchVectorIcon();
            ownedResources.Add(switchIcon);
            var itemSwitch = new ToolStripMenuItem("Switch Now", switchIcon, delegate(object s, EventArgs e)
            {
                ForceSwitch();
            })
            {
                Font = regularFont,
                ForeColor = TextPrimary,
                Padding = new Padding(0, 2, 10, 2)
            };
            menu.Items.Add(itemSwitch);

            Image logsIcon = CreateLogsVectorIcon();
            ownedResources.Add(logsIcon);
            var itemLogs = new ToolStripMenuItem("View Logs...", logsIcon, delegate(object s, EventArgs e)
            {
                OpenLogFile();
            })
            {
                Font = regularFont,
                ForeColor = TextPrimary,
                Padding = new Padding(0, 2, 10, 2)
            };
            menu.Items.Add(itemLogs);

            menu.Items.Add(new ToolStripSeparator());

            Image exitIcon = CreateExitVectorIcon();
            ownedResources.Add(exitIcon);
            var itemExit = new ToolStripMenuItem("Exit", exitIcon, delegate(object s, EventArgs e)
            {
                ExitApplication();
            })
            {
                Font = regularFont,
                ForeColor = TextPrimary,
                Padding = new Padding(0, 2, 10, 2)
            };
            menu.Items.Add(itemExit);

            UpdateTrayStatusForTesting(menu, connected, port, activeTargetName);

            menu.Disposed += delegate(object s, EventArgs e)
            {
                DisposeStatusImage(itemStatus);
                for (int i = 0; i < ownedResources.Count; i++)
                {
                    try { ownedResources[i].Dispose(); } catch { }
                }
                ownedResources.Clear();
            };

            return menu;
        }

        public void UpdateTrayStatusForTesting(ContextMenuStrip menu, bool connected, int port, string activeTargetName)
        {
            if (menu == null) return;

            ToolStripItem statusItem = null;
            for (int i = 0; i < menu.Items.Count; i++)
            {
                if (string.Equals(menu.Items[i].Name, "trayItemStatus", StringComparison.Ordinal))
                {
                    statusItem = menu.Items[i];
                    break;
                }
            }

            if (statusItem == null && menu.Items.Count > 1)
            {
                statusItem = menu.Items[1];
            }

            if (statusItem == null) return;

            DisposeStatusImage(statusItem);

            if (connected && port > 0)
            {
                string trimmedTarget = activeTargetName != null ? activeTargetName.Trim() : "";
                if (!string.IsNullOrEmpty(trimmedTarget))
                {
                    trimmedTarget = TruncateWithEllipsis(trimmedTarget, MaxMenuTargetLength);
                    statusItem.Text = string.Format("Connected (Port {0}) - {1}", port, EscapeMenuText(trimmedTarget));
                }
                else
                {
                    statusItem.Text = string.Format("Connected (Port {0})", port);
                }
                statusItem.ForeColor = AccentGreen;
                statusItem.Image = CreateStatusDotVectorIcon(true);
            }
            else
            {
                statusItem.Text = "Sonar Not Detected";
                statusItem.ForeColor = AccentRed;
                statusItem.Image = CreateStatusDotVectorIcon(false);
            }
        }

        public static string FormatTrayTooltip(bool connected, int port, string activeTargetName)
        {
            string raw;
            if (connected && port > 0)
            {
                string target = activeTargetName != null ? activeTargetName.Trim() : "";
                if (!string.IsNullOrEmpty(target))
                {
                    raw = "SonarAutoSwitch: " + target;
                }
                else
                {
                    raw = string.Format("SonarAutoSwitch: Connected (Port {0})", port);
                }
            }
            else
            {
                raw = "SonarAutoSwitch: Sonar Not Detected";
            }

            return TruncateWithEllipsis(raw, MaxTooltipLength);
        }

        private static string TruncateWithEllipsis(string value, int maxLength)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
            {
                return value;
            }

            int cut = Math.Max(0, maxLength - 3);
            if (cut > 0 && char.IsHighSurrogate(value[cut - 1]))
            {
                cut--;
            }
            return value.Substring(0, cut) + "...";
        }

        private void GetCurrentStatusSnapshot(out bool connected, out int port, out string targetName)
        {
            SonarStatusSnapshot snap = SonarClient.LastStatus;
            lock (_stateLock)
            {
                targetName = _currentTargetName;
                if (snap != null && snap.CheckedAtUtc != DateTime.MinValue)
                {
                    connected = snap.IsConnected && snap.Port > 0;
                    port = connected ? snap.Port : -1;
                }
                else
                {
                    connected = _cachedPort > 0;
                    port = _cachedPort;
                }
            }
        }

        private void RefreshLiveTrayMenuStatus(ContextMenuStrip menu)
        {
            if (menu == null || menu.IsDisposed) return;

            bool connected;
            int port;
            string targetName;
            GetCurrentStatusSnapshot(out connected, out port, out targetName);
            UpdateTrayStatusForTesting(menu, connected, port, targetName);

            DateTime nowUtc = DateTime.UtcNow;
            bool shouldProbe;
            lock (_stateLock)
            {
                shouldProbe = (nowUtc - _lastAsyncProbeUtc).TotalSeconds >= 5.0;
                if (shouldProbe)
                {
                    _lastAsyncProbeUtc = nowUtc;
                }
            }

            if (shouldProbe && Interlocked.CompareExchange(ref _isRefreshingStatus, 1, 0) == 0)
            {
                ThreadPool.QueueUserWorkItem(delegate(object state)
                {
                    try
                    {
                        SonarStatusSnapshot latest = SonarClient.GetActiveSonarStatus();
                        bool isConn = latest != null && latest.IsConnected && latest.Port > 0;
                        int latestPort = isConn ? latest.Port : -1;
                        string latestTarget;
                        lock (_stateLock)
                        {
                            _cachedPort = latestPort;
                            latestTarget = _currentTargetName;
                        }

                        MarshalToUi(delegate()
                        {
                            if (_disposed) return;
                            if (_trayIcon != null)
                            {
                                _trayIcon.Text = FormatTrayTooltip(isConn, latestPort, latestTarget);
                            }
                            if (menu != null && !menu.IsDisposed)
                            {
                                UpdateTrayStatusForTesting(menu, isConn, latestPort, latestTarget);
                            }
                        });
                    }
                    catch { }
                    finally
                    {
                        Interlocked.Exchange(ref _isRefreshingStatus, 0);
                    }
                });
            }
        }

        public void ShowSettingsWindow()
        {
            if (_disposed) return;

            if (_invoker != null && _invoker.InvokeRequired)
            {
                try
                {
                    _invoker.BeginInvoke(new Action(ShowSettingsWindow));
                }
                catch { }
                return;
            }

            try
            {
                SonarClient.Log("Opening/restoring SettingsForm on PrimaryScreen");
                AppConfig cfg;
                lock (_stateLock)
                {
                    cfg = _config;
                }

                if (_settingsForm == null || _settingsForm.IsDisposed)
                {
                    _settingsForm = new SettingsForm(cfg, this);
                }

                _settingsForm.BringToFrontOfPrimaryScreen();
            }
            catch (Exception ex)
            {
                SonarClient.Log("Error showing settings window: " + ex.Message);
            }
        }

        public void NotifyConfigUpdated(AppConfig newConfig)
        {
            lock (_stateLock)
            {
                _config = newConfig ?? new AppConfig();
                _currentTargetId = null;
                _currentTargetName = null;
            }
        }

        public void ShowNotification(string title, string message, ToolTipIcon icon)
        {
            bool showNotifications;
            lock (_stateLock)
            {
                showNotifications = _config != null && _config.ShowNotifications;
            }

            if (!showNotifications) return;

            MarshalToUi(delegate()
            {
                try
                {
                    if (_trayIcon != null)
                    {
                        _trayIcon.ShowBalloonTip(3000, title, message, icon);
                    }
                }
                catch { }
            });
        }

        private void MarshalToUi(Action action)
        {
            if (action == null || _disposed) return;

            try
            {
                if (_invoker != null && !_invoker.IsDisposed && _invoker.IsHandleCreated)
                {
                    if (_invoker.InvokeRequired)
                    {
                        _invoker.BeginInvoke(action);
                    }
                    else
                    {
                        action();
                    }
                }
            }
            catch { }
        }

        private void StartIpcListener()
        {
            _ipcThread = new Thread(delegate()
            {
                try
                {
                    using (var evt = new EventWaitHandle(false, EventResetMode.AutoReset, Program.EventName))
                    {
                        var waitHandles = new WaitHandle[] { _stopEvent, evt };
                        while (_isRunning)
                        {
                            int idx;
                            try
                            {
                                if (!_isRunning) break;
                                idx = WaitHandle.WaitAny(waitHandles, 250);
                            }
                            catch (ObjectDisposedException)
                            {
                                break;
                            }

                            if (idx == 0 || !_isRunning)
                            {
                                break;
                            }
                            if (idx == 1 && _isRunning)
                            {
                                try
                                {
                                    ShowSettingsWindow();
                                }
                                catch (Exception ex)
                                {
                                    SonarClient.Log("Error invoking ShowSettingsWindow from IPC: " + ex.Message);
                                }
                            }
                        }
                    }
                }
                catch (ObjectDisposedException)
                {
                    if (_isRunning)
                    {
                        SonarClient.Log("IPC listener error: Stop event disposed unexpectedly.");
                    }
                }
                catch (Exception ex)
                {
                    if (_isRunning)
                    {
                        SonarClient.Log("IPC listener error: " + ex.Message);
                    }
                }
            })
            {
                IsBackground = true,
                Name = "IpcListenerThread"
            };
            _ipcThread.Start();
        }

        private void StartAudioWorker()
        {
            _workerThread = new Thread(WorkerLoop)
            {
                IsBackground = true,
                Name = "SonarAudioWorker"
            };
            _workerThread.Start();
        }

        private void WorkerLoop()
        {
            int verifyCounter = 0;

            while (_isRunning)
            {
                try
                {
                    EvaluateAndSwitch();

                    verifyCounter++;
                    if (verifyCounter >= DriftAuditCycleCount)
                    {
                        verifyCounter = 0;
                        AppConfig reloaded = null;
                        try
                        {
                            reloaded = AppConfig.Load();
                        }
                        catch { }

                        int port;
                        string targetId;
                        List<string> channels;
                        lock (_stateLock)
                        {
                            if (reloaded != null)
                            {
                                _config = reloaded;
                            }
                            port = _cachedPort;
                            targetId = _currentTargetId;
                            channels = (_config != null && _config.Channels != null)
                                ? new List<string>(_config.Channels)
                                : new List<string>();
                        }

                        if (port > 0 && !string.IsNullOrEmpty(targetId))
                        {
                            if (!SonarClient.IsSonarMatching(port, targetId, channels))
                            {
                                SonarClient.Log("Drift detected in Sonar output channels. Re-applying current target...");
                                lock (_stateLock)
                                {
                                    _currentTargetId = null;
                                    _currentTargetName = null;
                                }
                            }
                        }
                    }
                }
                catch (ObjectDisposedException ex)
                {
                    if (_isRunning)
                    {
                        SonarClient.Log("Worker loop exception: " + ex.Message);
                    }
                    else
                    {
                        break;
                    }
                }
                catch (Exception ex)
                {
                    if (_isRunning)
                    {
                        SonarClient.Log("Worker loop exception: " + ex.Message);
                    }
                }

                if (!_isRunning)
                {
                    break;
                }

                try
                {
                    if (_stopEvent.WaitOne(WorkerIntervalMs))
                    {
                        break;
                    }
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
            }
        }

        private void EvaluateAndSwitch()
        {
            lock (_switchLock)
            {
                if (!_isRunning) return;

                List<string> priorityDevices;
                string defaultDevice;
                List<string> channels;
                bool includeMonitoring;
                bool showNotifications;
                string currentTargetId;
                int cachedPort;

                lock (_stateLock)
                {
                    AppConfig cfg = _config ?? new AppConfig();
                    priorityDevices = cfg.PriorityDevices != null ? new List<string>(cfg.PriorityDevices) : new List<string>();
                    defaultDevice = cfg.DefaultDevice;
                    channels = cfg.Channels != null ? new List<string>(cfg.Channels) : new List<string>();
                    includeMonitoring = cfg.IncludeMonitoring;
                    showNotifications = cfg.ShowNotifications;
                    currentTargetId = _currentTargetId;
                    cachedPort = _cachedPort;
                }

                AudioDeviceInfo desiredDevice = null;
                for (int i = 0; i < priorityDevices.Count; i++)
                {
                    AudioDeviceInfo match = AudioHelper.FindMatchingActiveDevice(priorityDevices[i]);
                    if (match != null)
                    {
                        desiredDevice = match;
                        break;
                    }
                }

                if (desiredDevice == null && !string.IsNullOrEmpty(defaultDevice))
                {
                    desiredDevice = AudioHelper.FindMatchingActiveDevice(defaultDevice);
                }

                if (desiredDevice == null) return;

                if (desiredDevice.Id != currentTargetId)
                {
                    if (cachedPort <= 0)
                    {
                        cachedPort = SonarClient.GetSonarPort();
                    }

                    if (cachedPort > 0)
                    {
                        bool ok = SonarClient.SwitchChannels(
                            cachedPort,
                            desiredDevice.Id,
                            desiredDevice.DisplayName,
                            channels,
                            includeMonitoring);

                        if (!ok)
                        {
                            cachedPort = SonarClient.GetSonarPort();
                            if (cachedPort > 0)
                            {
                                ok = SonarClient.SwitchChannels(
                                    cachedPort,
                                    desiredDevice.Id,
                                    desiredDevice.DisplayName,
                                    channels,
                                    includeMonitoring);
                            }
                        }

                        if (ok)
                        {
                            string targetLabel = desiredDevice.SelectableLabel;
                            lock (_stateLock)
                            {
                                _cachedPort = cachedPort;
                                _currentTargetId = desiredDevice.Id;
                                _currentTargetName = targetLabel;
                            }

                            int finalPort = cachedPort;
                            MarshalToUi(delegate()
                            {
                                if (_trayIcon != null && !_disposed)
                                {
                                    _trayIcon.Text = FormatTrayTooltip(true, finalPort, targetLabel);
                                }
                            });

                            if (showNotifications)
                            {
                                string msg = "Switched Sonar output to:\n" + targetLabel;
                                ShowNotification("Sonar Auto Switch", msg, ToolTipIcon.Info);
                            }
                        }
                        else
                        {
                            lock (_stateLock)
                            {
                                _cachedPort = cachedPort;
                            }
                        }
                    }
                    else
                    {
                        lock (_stateLock)
                        {
                            _cachedPort = -1;
                        }
                        MarshalToUi(delegate()
                        {
                            if (_trayIcon != null && !_disposed)
                            {
                                _trayIcon.Text = FormatTrayTooltip(false, -1, null);
                            }
                        });
                    }
                }
            }
        }

        public void ForceSwitch()
        {
            lock (_stateLock)
            {
                _currentTargetId = null;
                _currentTargetName = null;
            }
            SonarClient.Log("Manual switch requested by user.");
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                EvaluateAndSwitch();
            });
        }

        public void ExitApplication()
        {
            CleanupResources();
            ExitThread();
        }

        private void CleanupResources()
        {
            if (_disposed) return;
            _disposed = true;
            _isRunning = false;

            try { _stopEvent.Set(); } catch { }

            if (_trayIcon != null)
            {
                try
                {
                    _trayIcon.Visible = false;
                    _trayIcon.Dispose();
                }
                catch { }
                _trayIcon = null;
            }

            if (_ownedAppIcon != null)
            {
                try { _ownedAppIcon.Dispose(); } catch { }
                _ownedAppIcon = null;
            }

            if (_trayMenu != null)
            {
                try { _trayMenu.Dispose(); } catch { }
                _trayMenu = null;
            }

            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                try
                {
                    _settingsForm.ForceCloseForExit();
                    _settingsForm.Dispose();
                }
                catch { }
                _settingsForm = null;
            }

            if (_invoker != null && !_invoker.IsDisposed)
            {
                try { _invoker.Dispose(); } catch { }
                _invoker = null;
            }

            bool workerExited = true;
            if (_workerThread != null && _workerThread.IsAlive && Thread.CurrentThread != _workerThread)
            {
                try { workerExited = _workerThread.Join(500); } catch { }
            }

            bool ipcExited = true;
            if (_ipcThread != null && _ipcThread.IsAlive && Thread.CurrentThread != _ipcThread)
            {
                try { ipcExited = _ipcThread.Join(500); } catch { }
            }

            if (workerExited && ipcExited)
            {
                try { _stopEvent.Dispose(); } catch { }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                CleanupResources();
            }
            base.Dispose(disposing);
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

        private static string EscapeMenuText(string text)
        {
            return string.IsNullOrEmpty(text) ? "" : text.Replace("&", "&&");
        }

        private static void DisposeStatusImage(ToolStripItem item)
        {
            if (item != null && item.Image != null)
            {
                Image old = item.Image;
                item.Image = null;
                try { old.Dispose(); } catch { }
            }
        }

        private static Bitmap CreateStatusDotVectorIcon(bool connected)
        {
            var bmp = new Bitmap(16, 16);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                Color dotColor = connected ? AccentGreen : AccentRed;
                Color ringColor = connected
                    ? Color.FromArgb(65, 166, 227, 161)
                    : Color.FromArgb(65, 243, 139, 168);

                using (var ringBrush = new SolidBrush(ringColor))
                using (var dotBrush = new SolidBrush(dotColor))
                {
                    g.FillEllipse(ringBrush, 2, 2, 12, 12);
                    g.FillEllipse(dotBrush, 4, 4, 8, 8);
                }
            }
            return bmp;
        }

        private static Bitmap CreateSettingsVectorIcon()
        {
            var bmp = new Bitmap(16, 16);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var pen = new Pen(AccentBlue, 1.5f))
                using (var brush = new SolidBrush(AccentBlue))
                {
                    g.DrawLine(pen, 2, 5, 14, 5);
                    g.FillEllipse(brush, 9, 3, 4, 4);
                    g.DrawLine(pen, 2, 11, 14, 11);
                    g.FillEllipse(brush, 3, 9, 4, 4);
                }
            }
            return bmp;
        }

        private static Bitmap CreateSwitchVectorIcon()
        {
            var bmp = new Bitmap(16, 16);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var pen = new Pen(AccentGreen, 1.6f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, 3, 5, 13, 5);
                    g.DrawLine(pen, 10, 2, 13, 5);
                    g.DrawLine(pen, 10, 8, 13, 5);

                    g.DrawLine(pen, 3, 11, 13, 11);
                    g.DrawLine(pen, 6, 8, 3, 11);
                    g.DrawLine(pen, 6, 14, 3, 11);
                }
            }
            return bmp;
        }

        private static Bitmap CreateLogsVectorIcon()
        {
            var bmp = new Bitmap(16, 16);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var pen = new Pen(TextPrimary, 1.3f))
                {
                    g.DrawRectangle(pen, 3, 2, 10, 12);
                    g.DrawLine(pen, 5, 5, 11, 5);
                    g.DrawLine(pen, 5, 8, 11, 8);
                    g.DrawLine(pen, 5, 11, 9, 11);
                }
            }
            return bmp;
        }

        private static Bitmap CreateExitVectorIcon()
        {
            var bmp = new Bitmap(16, 16);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var pen = new Pen(AccentRed, 1.7f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, 4, 4, 12, 12);
                    g.DrawLine(pen, 12, 4, 4, 12);
                }
            }
            return bmp;
        }

        private sealed class DarkColorTable : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return BgCard; } }
            public override Color ImageMarginGradientBegin { get { return BgCard; } }
            public override Color ImageMarginGradientMiddle { get { return BgCard; } }
            public override Color ImageMarginGradientEnd { get { return BgCard; } }
            public override Color MenuBorder { get { return BorderDark; } }
            public override Color MenuItemBorder { get { return BorderDark; } }
            public override Color MenuItemSelected { get { return BgInput; } }
            public override Color MenuItemSelectedGradientBegin { get { return BgInput; } }
            public override Color MenuItemSelectedGradientEnd { get { return BgInput; } }
            public override Color MenuItemPressedGradientBegin { get { return BgInput; } }
            public override Color MenuItemPressedGradientEnd { get { return BgInput; } }
            public override Color SeparatorDark { get { return BorderDark; } }
            public override Color SeparatorLight { get { return BgCard; } }
        }

        private sealed class DarkToolStripRenderer : ToolStripProfessionalRenderer
        {
            public DarkToolStripRenderer()
                : base(new DarkColorTable())
            {
                this.RoundedEdges = false;
            }

            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {
                using (var brush = new SolidBrush(BgCard))
                {
                    e.Graphics.FillRectangle(brush, e.AffectedBounds);
                }
            }

            protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
            {
                using (var brush = new SolidBrush(BgCard))
                {
                    e.Graphics.FillRectangle(brush, e.AffectedBounds);
                }
            }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                var rect = new Rectangle(0, 0, e.Item.Width, e.Item.Height);
                using (var bgBrush = new SolidBrush(BgCard))
                {
                    e.Graphics.FillRectangle(bgBrush, rect);
                }

                if (e.Item.Enabled && (e.Item.Selected || e.Item.Pressed))
                {
                    var hlRect = new Rectangle(3, 1, Math.Max(1, e.Item.Width - 6), Math.Max(1, e.Item.Height - 2));
                    using (var hlBrush = new SolidBrush(BgInput))
                    using (var borderPen = new Pen(BorderDark))
                    {
                        e.Graphics.FillRectangle(hlBrush, hlRect);
                        e.Graphics.DrawRectangle(borderPen, hlRect.X, hlRect.Y, hlRect.Width - 1, hlRect.Height - 1);
                    }
                }
            }

            protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
            {
                if (e.Image != null)
                {
                    e.Graphics.DrawImage(e.Image, e.ImageRectangle);
                    return;
                }
                base.OnRenderItemImage(e);
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                Color color = e.Item.ForeColor != Color.Empty
                    ? e.Item.ForeColor
                    : (e.Item.Enabled ? TextPrimary : TextMuted);

                if (!e.Item.Enabled)
                {
                    TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, color, e.TextFormat);
                    return;
                }

                e.TextColor = color;
                base.OnRenderItemText(e);
            }

            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                int y = e.Item.Height / 2;
                using (var pen = new Pen(BorderDark))
                {
                    e.Graphics.DrawLine(pen, 8, y, Math.Max(8, e.Item.Width - 8), y);
                }
            }

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                using (var pen = new Pen(BorderDark))
                {
                    e.Graphics.DrawRectangle(
                        pen,
                        0,
                        0,
                        Math.Max(1, e.AffectedBounds.Width - 1),
                        Math.Max(1, e.AffectedBounds.Height - 1));
                }
            }
        }
    }
}
