using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace SonarAutoSwitch.Tests
{
    public static class Tier3_UiLayoutAndTrayTests
    {
        public static List<TestCaseEntry> GetTests()
        {
            return new List<TestCaseEntry>
            {
                new TestCaseEntry("T3-01", "End-to-end UI selection -> JSON -> FindMatchingDevice resolution", T3_01),
                new TestCaseEntry("T3-02", "Long device names + 96/125%/150% DPI scaling layout audit", T3_02),
                new TestCaseEntry("T3-03", "Tray ContextMenuStrip Opening refresh & 63-char tooltip across Sonar states", T3_03),
                new TestCaseEntry("T3-04", "Channels and IncludeMonitoring preserved across SettingsForm save", T3_04),
                new TestCaseEntry("T3-05", "UI add detected + Enter custom keyword + Up x2 + Delete + Save flow", T3_05),
                new TestCaseEntry("T3-06", "Legacy config load into SettingsForm, re-save, and active matching", T3_06),
                new TestCaseEntry("T3-07", "includeUnplugged mode dropdown filtering (zero Sonar/Hands-Free)", T3_07),
                new TestCaseEntry("T3-08", "Duplicate monitor collision selection in UI resolves exact GUID", T3_08),
                new TestCaseEntry("T3-09", "UserClosing hides instead of disposing and allows clean reopen", T3_09),
                new TestCaseEntry("T3-10", "ShowNotifications & AutoStartWithWindows isolated toggle persistence", T3_10),
                new TestCaseEntry("T3-11", "Non-blocking async Sonar status check on SettingsForm open (<500ms)", T3_11),
                new TestCaseEntry("T3-12", "Inline non-blocking save confirmation and Esc key hide UX", T3_12),
                new TestCaseEntry("T3-13", "Dark tray menu audit across Connected and Disconnected states", T3_13),
                new TestCaseEntry("T3-14", "Live GetSelectableRenderDevices parity with pure FilterAndDeduplicateDevices", T3_14)
            };
        }

        private static string BeginIsolatedConfigDir(TestContext ctx, out string prevEnv)
        {
            Assert.True(TestSeam.SupportsConfigDirEnvOverride(),
                "AppConfig must honor SONAR_AUTOSWITCH_CONFIG_DIR env override before isolated UI save tests can run safely.");
            prevEnv = Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR");
            string tempDir = ctx.CreateTempDirectory("SonarCfgT3_");
            Environment.SetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR", tempDir);
            return tempDir;
        }

        private static void EndIsolatedConfigDir(TestContext ctx, string tempDir, string prevEnv)
        {
            Environment.SetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR", prevEnv);
            ctx.SafeDeleteDirectory(tempDir);
        }

        private static void T3_01(TestContext ctx)
        {
            var raw = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{30010001-0000-0000-0000-000000000001}", 0x1, "Headphones", "TOZO-T6", "BTHENUM", @"BTHENUM\1"),
                TestDataFactory.Dev("{30010002-0000-0000-0000-000000000002}", 0x8, "Headphones", "soundcore  Q30", "BTHENUM", @"BTHENUM\2"),
                TestDataFactory.Dev("{30010003-0000-0000-0000-000000000003}", 0x1, "Headset Earphone", "HyperX Virtual Surround Sound", "USB", @"USB\3")
            };
            var deduped = AudioHelper.FilterAndDeduplicateDevices(raw, true);

            string prevEnv = Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR");
            string tempDir = null;
            try
            {
                tempDir = BeginIsolatedConfigDir(ctx, out prevEnv);
                var cfg = new AppConfig { PriorityDevices = new List<string>(), DefaultDevice = "", AutoStartWithWindows = false };
                using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
                {
                    TestSeam.RequireM2FormSeams(form);
                    TestSeam.SetDevicesForTesting(form, deduped);
                    TestSeam.SetSonarStatusForTesting(form, true, 49853, "Headphones (TOZO-T6)");

                    var cbActive = TestSeam.FindControl<ComboBox>(form, "comboActiveDevices", "_comboActiveDevices");
                    var cbDefault = TestSeam.FindControl<ComboBox>(form, "comboDefaultDevice", "_comboDefaultDevice");
                    var btnAdd = TestSeam.FindControl<Button>(form, "btnAddDetected", null);
                    var btnSave = TestSeam.FindControl<Button>(form, "btnSave", null);

                    SelectComboBySubstring(cbActive, "TOZO-T6");
                    TestSeam.ClickButton(btnAdd);
                    SelectComboBySubstring(cbDefault, "soundcore");
                    TestSeam.ClickSaveIsolated(ctx, form, btnSave);

                    string savedPath = Path.Combine(tempDir, "config.json");
                    Assert.True(File.Exists(savedPath), "Isolated config.json was not written on Save.");
                    AppConfig reloaded = AppConfig.LoadFromJson(File.ReadAllText(savedPath));
                    Assert.Equal(1, reloaded.PriorityDevices.Count, "Expected 1 priority device in saved JSON.");
                    Assert.NotEqual("Headphones", reloaded.PriorityDevices[0], "Selector must not be stripped to generic Headphones.");

                    AudioDeviceInfo m1 = AudioHelper.FindMatchingDevice(raw, reloaded.PriorityDevices[0]);
                    Assert.NotNull(m1, "Saved priority selector failed to match active TOZO-T6.");
                    Assert.Contains(m1.Id, "30010001", "Matched wrong device.");

                    // Simulate TOZO-T6 disconnecting and soundcore Q30 connecting
                    raw[0].DeviceState = 0x8;
                    raw[1].DeviceState = 0x1;
                    AudioDeviceInfo prioMiss = AudioHelper.FindMatchingDevice(raw, reloaded.PriorityDevices[0]);
                    Assert.Null(prioMiss, "Disconnected TOZO-T6 should not match.");
                    AudioDeviceInfo fallback = AudioHelper.FindMatchingDevice(raw, reloaded.DefaultDevice);
                    Assert.NotNull(fallback, "DefaultDevice failed to match active soundcore Q30: " + reloaded.DefaultDevice);
                    Assert.Contains(fallback.Id, "30010002", "DefaultDevice matched wrong device.");
                }
            }
            finally
            {
                if (tempDir != null) EndIsolatedConfigDir(ctx, tempDir, prevEnv);
            }
        }

        private static void T3_02(TestContext ctx)
        {
            var devices = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{30020001-0000-0000-0000-000000000001}", 0x1, "Headphones", "Sony WH-1000XM5 Wireless Noise Canceling Studio Reference Audio Edition", "BTHENUM", @"BTHENUM\1"),
                TestDataFactory.Dev("{30020002-0000-0000-0000-000000000002}", 0x1, "Speakers", "Focusrite Scarlett 18i20 USB-C Pro Multichannel Audio Interface Mk3", "USB", @"USB\2")
            };
            var deduped = AudioHelper.FilterAndDeduplicateDevices(devices, true);

            var cfg = new AppConfig
            {
                PriorityDevices = new List<string>
                {
                    "Headphones (Sony WH-1000XM5 Wireless Noise Canceling Studio Reference Audio Edition)",
                    "Speakers (Focusrite Scarlett 18i20 USB-C Pro Multichannel Audio Interface Mk3)",
                    "Bang & Olufsen Beoplay HX Reference Wireless",
                    "HyperX Cloud Alpha Wireless",
                    "TOZO-T6",
                    "soundcore  Q30"
                },
                DefaultDevice = "Speakers (Focusrite Scarlett 18i20 USB-C Pro Multichannel Audio Interface Mk3)"
            };

            using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
            {
                TestSeam.RequireM2FormSeams(form);
                Assert.Equal(AutoScaleMode.Dpi, form.AutoScaleMode, "SettingsForm must use AutoScaleMode.Dpi.");
                TestSeam.SetDevicesForTesting(form, deduped);
                TestSeam.SetSonarStatusForTesting(form, true, 49853, devices[0].DisplayName);

                using (Bitmap bmp96 = TestSeam.RenderFormToBitmap(form))
                {
                    UiAuditHelper.AuditSettingsForm(form, bmp96, false, "T3-02-96DPI");
                }

                // Programmatic 125% and 150% DPI scaling checks
                form.Scale(new SizeF(1.25f, 1.25f));
                using (Bitmap bmp125 = TestSeam.RenderFormToBitmap(form))
                {
                    UiAuditHelper.AuditSettingsForm(form, bmp125, true, "T3-02-125DPI");
                }

                form.Scale(new SizeF(1.2f, 1.2f)); // 1.25 * 1.2 = 1.50x cumulative
                using (Bitmap bmp150 = TestSeam.RenderFormToBitmap(form))
                {
                    UiAuditHelper.AuditSettingsForm(form, bmp150, true, "T3-02-150DPI");
                }
            }
        }

        private static void T3_03(TestContext ctx)
        {
            using (ContextMenuStrip menuOn = TestSeam.CreateTrayMenuForTesting(true, 49853, "Headphones (TOZO-T6)"))
            {
                Assert.NotNull(menuOn, "SonarAppContext.CreateTrayMenu() test seam missing.");
                menuOn.Show(new Point(-20000, -20000));
                Application.DoEvents();
                string textOn = CollectMenuText(menuOn);
                menuOn.Close();
                Assert.True(textOn.IndexOf("Connected", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            textOn.IndexOf("49853", StringComparison.OrdinalIgnoreCase) >= 0,
                    "Connected tray menu header must indicate Connected/Port: " + textOn);
                Assert.True(textOn.IndexOf("TOZO-T6", StringComparison.OrdinalIgnoreCase) >= 0,
                    "Connected tray menu header must show active target device: " + textOn);
            }

            using (ContextMenuStrip menuOff = TestSeam.CreateTrayMenuForTesting(false, -1, null))
            {
                Assert.NotNull(menuOff, "CreateTrayMenu disconnected failed.");
                menuOff.Show(new Point(-20000, -20000));
                Application.DoEvents();
                string textOff = CollectMenuText(menuOff);
                menuOff.Close();
                Assert.True(textOff.IndexOf("Not Detected", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            textOff.IndexOf("Offline", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            textOff.IndexOf("Disconnected", StringComparison.OrdinalIgnoreCase) >= 0,
                    "Offline tray menu header must indicate Sonar offline: " + textOff);
            }

            string tipOn = TestSeam.FormatTrayTooltipForTesting(true, 49853, "Headphones (Very Long Wireless Studio Reference Headset Name Exceeding Sixty Three Chars)");
            string tipOff = TestSeam.FormatTrayTooltipForTesting(false, -1, null);
            Assert.NotNull(tipOn, "FormatTrayTooltip returned null.");
            Assert.NotNull(tipOff, "FormatTrayTooltip offline returned null.");
            Assert.LessOrEqual(tipOn.Length, 63, "Connected tooltip exceeded 63 chars.");
            Assert.LessOrEqual(tipOff.Length, 63, "Offline tooltip exceeded 63 chars.");
        }

        private static void T3_04(TestContext ctx)
        {
            string prevEnv = Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR");
            string tempDir = null;
            try
            {
                tempDir = BeginIsolatedConfigDir(ctx, out prevEnv);
                var cfg = new AppConfig
                {
                    PriorityDevices = new List<string> { "TOZO-T6" },
                    DefaultDevice = "HyperX",
                    Channels = new List<string> { "game", "chat" },
                    IncludeMonitoring = false,
                    AutoStartWithWindows = false
                };

                using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
                {
                    TestSeam.RequireM2FormSeams(form);

                    var btnSave = TestSeam.FindControl<Button>(form, "btnSave", null);
                    TestSeam.ClickSaveIsolated(ctx, form, btnSave);

                    string savedPath = Path.Combine(tempDir, "config.json");
                    AppConfig reloaded = AppConfig.LoadFromJson(File.ReadAllText(savedPath));
                    Assert.Equal(2, reloaded.Channels.Count, "Channels list must not revert to 4 defaults.");
                    Assert.Equal("game", reloaded.Channels[0], "Channel 0 mismatch.");
                    Assert.Equal("chat", reloaded.Channels[1], "Channel 1 mismatch.");
                    Assert.False(reloaded.IncludeMonitoring, "IncludeMonitoring=false must not revert to true.");
                }
            }
            finally
            {
                if (tempDir != null) EndIsolatedConfigDir(ctx, tempDir, prevEnv);
            }
        }

        private static void T3_05(TestContext ctx)
        {
            var devices = AudioHelper.FilterAndDeduplicateDevices(new[]
            {
                TestDataFactory.Dev("{30050001-0000-0000-0000-000000000001}", 0x1, "Headset Earphone", "HyperX Virtual Surround Sound", "USB", @"USB\1")
            }, true);

            string prevEnv = Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR");
            string tempDir = null;
            try
            {
                tempDir = BeginIsolatedConfigDir(ctx, out prevEnv);
                var cfg = new AppConfig
                {
                    PriorityDevices = new List<string> { "TOZO-T6" },
                    DefaultDevice = "",
                    AutoStartWithWindows = false
                };

                using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
                {
                    TestSeam.RequireM2FormSeams(form);
                    TestSeam.SetDevicesForTesting(form, devices);
                    TestSeam.SetSonarStatusForTesting(form, false, -1, null);
                    form.Show();
                    Application.DoEvents();

                    var cbActive = TestSeam.FindControl<ComboBox>(form, "comboActiveDevices", "_comboActiveDevices");
                    var btnAddDet = TestSeam.FindControl<Button>(form, "btnAddDetected", null);
                    var txtKw = TestSeam.FindControl<TextBox>(form, "txtCustomKeyword", "_txtCustomKeyword");
                    var list = TestSeam.FindControl<ListBox>(form, "listPriorities", "_listPriorities");
                    var btnSave = TestSeam.FindControl<Button>(form, "btnSave", null);
                    Button btnUp = TestSeam.FindButtonContaining(form, "Up");
                    Button btnDelete = TestSeam.FindButtonContaining(form, "Delete") ?? TestSeam.FindButtonContaining(form, "Remove");

                    cbActive.SelectedIndex = 0;
                    TestSeam.ClickButton(btnAddDet);

                    txtKw.Focus();
                    txtKw.Text = "Sony";
                    MethodInfo onKeyDown = typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic);
                    if (onKeyDown != null)
                    {
                        onKeyDown.Invoke(txtKw, new object[] { new KeyEventArgs(Keys.Enter) });
                        Application.DoEvents();
                    }
                    if (list.Items.Count < 3)
                    {
                        MethodInfo procCmdKey = typeof(Control).GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic);
                        if (procCmdKey != null)
                        {
                            var msg = new Message();
                            procCmdKey.Invoke(txtKw, new object[] { msg, Keys.Enter });
                            Application.DoEvents();
                        }
                    }
                    Assert.Equal(3, list.Items.Count, "Expected 3 items after add detected + Enter on Sony.");
                    Assert.Equal("Sony", list.Items[2].ToString(), "Enter key on txtCustomKeyword should add Sony.");

                    list.SelectedIndex = 2;
                    TestSeam.ClickButton(btnUp);
                    TestSeam.ClickButton(btnUp);
                    Assert.Equal("Sony", list.Items[0].ToString(), "Sony should now be at index 0.");

                    list.SelectedIndex = 1; // TOZO-T6
                    TestSeam.ClickButton(btnDelete);

                    TestSeam.ClickSaveIsolated(ctx, form, btnSave);
                    AppConfig reloaded = AppConfig.LoadFromJson(File.ReadAllText(Path.Combine(tempDir, "config.json")));
                    Assert.Equal(2, reloaded.PriorityDevices.Count, "Expected 2 priority items saved.");
                    Assert.Equal("Sony", reloaded.PriorityDevices[0], "First item must be Sony.");
                    Assert.Contains(reloaded.PriorityDevices[1], "HyperX", "Second item must be HyperX.");
                }
            }
            finally
            {
                if (tempDir != null) EndIsolatedConfigDir(ctx, tempDir, prevEnv);
            }
        }

        private static void T3_06(TestContext ctx)
        {
            string legacyJson = @"{
  ""priorityDevices"": [""TOZO"", ""Headphones"", ""Headset Earphone""],
  ""defaultDevice"": ""Headphones (soundcore  Q30)"",
  ""showNotifications"": false,
  ""autoStartWithWindows"": false,
  ""channels"": [""game"", ""chat"", ""media"", ""aux""],
  ""includeMonitoring"": true
}";
            AppConfig cfg = AppConfig.LoadFromJson(legacyJson);

            var active = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{30060001-0000-0000-0000-000000000001}", 0x1, "Headphones", "TOZO-T6", "BTHENUM", @"BTHENUM\1"),
                TestDataFactory.Dev("{30060002-0000-0000-0000-000000000002}", 0x1, "Headphones", "soundcore  Q30", "BTHENUM", @"BTHENUM\2")
            };

            string prevEnv = Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR");
            string tempDir = null;
            try
            {
                tempDir = BeginIsolatedConfigDir(ctx, out prevEnv);
                using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
                {
                    TestSeam.RequireM2FormSeams(form);
                    TestSeam.SetDevicesForTesting(form, AudioHelper.FilterAndDeduplicateDevices(active, true));

                    var list = TestSeam.FindControl<ListBox>(form, "listPriorities", "_listPriorities");
                    var cbDefault = TestSeam.FindControl<ComboBox>(form, "comboDefaultDevice", "_comboDefaultDevice");
                    var btnSave = TestSeam.FindControl<Button>(form, "btnSave", null);

                    Assert.Equal(3, list.Items.Count, "Legacy priority list count mismatch.");
                    Assert.True(cbDefault.SelectedIndex >= 0 && !string.IsNullOrEmpty(cbDefault.Text),
                        "Legacy DefaultDevice must be selected and non-empty in comboDefaultDevice.");
                    Assert.True(cbDefault.Text.IndexOf("soundcore", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                cbDefault.Text.IndexOf("Q30", StringComparison.OrdinalIgnoreCase) >= 0,
                        "Legacy DefaultDevice display text must identify soundcore Q30: " + cbDefault.Text);
                    AudioDeviceInfo shownMatch = AudioHelper.FindMatchingDevice(active, cbDefault.Text);
                    Assert.NotNull(shownMatch, "Displayed DefaultDevice failed to resolve: " + cbDefault.Text);
                    Assert.Contains(shownMatch.Id, "30060002", "Displayed DefaultDevice resolved wrong device.");

                    TestSeam.ClickSaveIsolated(ctx, form, btnSave);
                    AppConfig reloaded = AppConfig.LoadFromJson(File.ReadAllText(Path.Combine(tempDir, "config.json")));
                    Assert.Equal("TOZO", reloaded.PriorityDevices[0], "Legacy priority preserved.");
                    Assert.NotNull(AudioHelper.FindMatchingDevice(active, reloaded.PriorityDevices[0]), "Legacy TOZO must match TOZO-T6.");
                    AudioDeviceInfo savedMatch = AudioHelper.FindMatchingDevice(active, reloaded.DefaultDevice);
                    Assert.NotNull(savedMatch, "Legacy DefaultDevice must match soundcore  Q30.");
                    Assert.Contains(savedMatch.Id, "30060002", "Saved DefaultDevice resolved wrong device.");
                }
            }
            finally
            {
                if (tempDir != null) EndIsolatedConfigDir(ctx, tempDir, prevEnv);
            }
        }

        private static void T3_07(TestContext ctx)
        {
            var raw = TestDataFactory.Build41EntryWindowsSnapshot();
            var activeOnly = AudioHelper.FilterAndDeduplicateDevices(raw, false);
            var withUnplugged = AudioHelper.FilterAndDeduplicateDevices(raw, true);

            Assert.Equal(3, activeOnly.Count, "Active-only should yield 3 devices.");
            Assert.Equal(9, withUnplugged.Count, "With-unplugged should yield 9 devices.");

            var cfg = new AppConfig { PriorityDevices = new List<string>(), DefaultDevice = "" };
            using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
            {
                TestSeam.RequireM2FormSeams(form);

                TestSeam.SetDevicesForTesting(form, activeOnly);
                var cbActive = TestSeam.FindControl<ComboBox>(form, "comboActiveDevices", "_comboActiveDevices");
                Assert.Equal(3, cbActive.Items.Count, "Dropdown should contain 3 active devices.");

                TestSeam.SetDevicesForTesting(form, withUnplugged);
                Assert.Equal(9, cbActive.Items.Count, "Dropdown should contain 9 deduplicated devices.");
                for (int i = 0; i < cbActive.Items.Count; i++)
                {
                    string itemText = cbActive.Items[i].ToString();
                    Assert.False(itemText.IndexOf("SteelSeries Sonar", StringComparison.OrdinalIgnoreCase) >= 0,
                        "Sonar leaked into dropdown: " + itemText);
                    Assert.False(itemText.IndexOf("Hands-Free", StringComparison.OrdinalIgnoreCase) >= 0,
                        "Hands-Free leaked into dropdown: " + itemText);
                }
            }
        }

        private static void T3_08(TestContext ctx)
        {
            var d1 = TestDataFactory.Dev("{30080001-0000-0000-0000-000000000001}", 0x1, "BenQ RL2455", "NVIDIA High Definition Audio", "HDAUDIO", @"HD\UID1");
            var d2 = TestDataFactory.Dev("{30080002-0000-0000-0000-000000000002}", 0x1, "BenQ RL2455", "NVIDIA High Definition Audio", "HDAUDIO", @"HD\UID2");
            var deduped = AudioHelper.FilterAndDeduplicateDevices(new[] { d1, d2 }, false);

            var cfg = new AppConfig { PriorityDevices = new List<string>(), DefaultDevice = "" };
            using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
            {
                TestSeam.RequireM2FormSeams(form);
                TestSeam.SetDevicesForTesting(form, deduped);

                var cbActive = TestSeam.FindControl<ComboBox>(form, "comboActiveDevices", "_comboActiveDevices");
                var list = TestSeam.FindControl<ListBox>(form, "listPriorities", "_listPriorities");
                var btnAdd = TestSeam.FindControl<Button>(form, "btnAddDetected", null);

                Assert.Equal(2, cbActive.Items.Count, "Both monitors must appear.");
                cbActive.SelectedIndex = 1; // 2nd monitor
                TestSeam.ClickButton(btnAdd);

                Assert.Equal(1, list.Items.Count, "2nd monitor must be added.");
                string selector = list.Items[0].ToString();
                AudioDeviceInfo resolved = AudioHelper.FindMatchingDevice(new[] { d1, d2 }, selector);
                Assert.NotNull(resolved, "Disambiguated selector failed to resolve: " + selector);
                Assert.Equal(d2.Id, resolved.Id, "Selected 2nd monitor must resolve to d2.Id, not d1.Id!");
            }
        }

        private static void T3_09(TestContext ctx)
        {
            var cfg = new AppConfig { PriorityDevices = new List<string> { "TOZO-T6" }, DefaultDevice = "HyperX" };
            using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
            {
                TestSeam.RequireM2FormSeams(form);
                form.Show();
                Application.DoEvents();
                Assert.True(form.Visible, "Form should be visible after Show().");

                form.Close(); // Triggers FormClosing with CloseReason.UserClosing
                Application.DoEvents();

                Assert.False(form.IsDisposed, "UserClosing must NOT dispose SettingsForm.");
                Assert.False(form.Visible, "UserClosing must hide SettingsForm.");

                form.Location = new Point(-20000, -20000);
                form.Show();
                Application.DoEvents();
                Assert.True(form.Visible, "SettingsForm must reopen cleanly after UserClosing hide.");
                Assert.False(form.IsDisposed, "Reopened SettingsForm must remain valid.");
            }
        }

        private static void T3_10(TestContext ctx)
        {
            string prevEnv = Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR");
            string tempDir = null;
            try
            {
                tempDir = BeginIsolatedConfigDir(ctx, out prevEnv);
                var cfg = new AppConfig
                {
                    ShowNotifications = false,
                    AutoStartWithWindows = false
                };

                using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
                {
                    TestSeam.RequireM2FormSeams(form);

                    var chkNotif = TestSeam.FindControl<CheckBox>(form, "chkNotifications", "_chkNotifications");
                    var chkAuto = TestSeam.FindControl<CheckBox>(form, "chkAutoStart", "_chkAutoStart");
                    var btnSave = TestSeam.FindControl<Button>(form, "btnSave", null);

                    chkNotif.Checked = true;
                    chkAuto.Checked = true;

                    TestSeam.ClickSaveIsolated(ctx, form, btnSave);
                    AppConfig reloaded = AppConfig.LoadFromJson(File.ReadAllText(Path.Combine(tempDir, "config.json")));
                    Assert.True(reloaded.ShowNotifications, "ShowNotifications toggle not saved.");
                    Assert.True(reloaded.AutoStartWithWindows, "AutoStartWithWindows toggle not saved.");
                }
            }
            finally
            {
                if (tempDir != null) EndIsolatedConfigDir(ctx, tempDir, prevEnv);
            }
        }

        private static void T3_11(TestContext ctx)
        {
            var cfg = new AppConfig { PriorityDevices = new List<string> { "TOZO-T6" }, DefaultDevice = "HyperX" };
            var sw = Stopwatch.StartNew();
            using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
            {
                TestSeam.RequireM2FormSeams(form);
                form.Show();
                Application.DoEvents();
                sw.Stop();

                Assert.LessOrEqual(sw.ElapsedMilliseconds, 500,
                    "SettingsForm constructor + Show() blocked UI thread for " + sw.ElapsedMilliseconds + " ms (>500ms).");

                TestSeam.SetSonarStatusForTesting(form, false, -1, null);
                Application.DoEvents();
                var lbl = TestSeam.FindControl<Label>(form, "lblStatus", "_lblStatus");
                Assert.NotNull(lbl, "lblStatus missing.");
                Assert.GreaterThan(lbl.Text.Length, 0, "lblStatus text should be populated.");
            }
        }

        private static void T3_12(TestContext ctx)
        {
            string prevEnv = Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR");
            string tempDir = null;
            try
            {
                tempDir = BeginIsolatedConfigDir(ctx, out prevEnv);
                var cfg = new AppConfig
                {
                    PriorityDevices = new List<string> { "TOZO-T6" },
                    DefaultDevice = "HyperX",
                    AutoStartWithWindows = false
                };

                using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
                {
                    TestSeam.RequireM2FormSeams(form);
                    TestSeam.SetSonarStatusForTesting(form, false, -1, null);
                    form.Show();
                    Application.DoEvents();

                    var btnSave = TestSeam.FindControl<Button>(form, "btnSave", null);
                    var sw = Stopwatch.StartNew();
                    TestSeam.ClickSaveIsolated(ctx, form, btnSave);
                    sw.Stop();

                    Assert.LessOrEqual(sw.ElapsedMilliseconds, 1500, "Save blocked UI thread (possible modal MessageBox).");

                    // Check inline feedback label exists and displays saved confirmation
                    bool foundFeedback = false;
                    FindInlineSaveFeedback(form, ref foundFeedback);
                    Assert.True(foundFeedback, "Expected non-blocking inline save confirmation label on SettingsForm.");

                    // Test Esc key closes/hides form cleanly
                    MethodInfo procCmdKey = typeof(Form).GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic);
                    if (procCmdKey != null && form.Visible)
                    {
                        var msg = new Message();
                        procCmdKey.Invoke(form, new object[] { msg, Keys.Escape });
                        Application.DoEvents();
                    }
                    if (form.Visible)
                    {
                        // Also try CancelButton
                        if (form.CancelButton != null)
                        {
                            form.CancelButton.PerformClick();
                            Application.DoEvents();
                        }
                    }
                    Assert.False(form.Visible, "Pressing Escape must hide SettingsForm.");
                }
            }
            finally
            {
                if (tempDir != null) EndIsolatedConfigDir(ctx, tempDir, prevEnv);
            }
        }

        private static void T3_13(TestContext ctx)
        {
            using (ContextMenuStrip menuConn = TestSeam.CreateTrayMenuForTesting(true, 49853, "Headphones (TOZO-T6)"))
            {
                Assert.NotNull(menuConn, "SonarAppContext.CreateTrayMenu() test seam missing.");
                using (Bitmap bmpConn = TestSeam.RenderMenuToBitmap(menuConn))
                {
                    UiAuditHelper.AuditTrayMenu(menuConn, bmpConn, "T3-13-Connected");
                }
            }

            using (ContextMenuStrip menuOff = TestSeam.CreateTrayMenuForTesting(false, -1, null))
            {
                Assert.NotNull(menuOff, "CreateTrayMenu disconnected failed.");
                using (Bitmap bmpOff = TestSeam.RenderMenuToBitmap(menuOff))
                {
                    UiAuditHelper.AuditTrayMenu(menuOff, bmpOff, "T3-13-Offline");
                }
            }
        }

        private static void T3_14(TestContext ctx)
        {
            List<AudioDeviceInfo> raw = AudioHelper.GetAllRenderDevices();
            List<AudioDeviceInfo> pure = AudioHelper.FilterAndDeduplicateDevices(raw, true);
            List<AudioDeviceInfo> live = AudioHelper.GetSelectableRenderDevices(true);

            Assert.Equal(pure.Count, live.Count, "GetSelectableRenderDevices(true) count must match pure FilterAndDeduplicateDevices.");
            for (int i = 0; i < pure.Count; i++)
            {
                Assert.Equal(pure[i].Id, live[i].Id, "Id parity mismatch at index " + i);
                Assert.Equal(pure[i].SelectableLabel, live[i].SelectableLabel, "SelectableLabel parity mismatch at index " + i);
                Assert.Equal(pure[i].SelectorValue, live[i].SelectorValue, "SelectorValue parity mismatch at index " + i);
            }
        }

        private static void SelectComboBySubstring(ComboBox cb, string needle)
        {
            for (int i = 0; i < cb.Items.Count; i++)
            {
                if (cb.Items[i].ToString().IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    cb.SelectedIndex = i;
                    return;
                }
            }
            Assert.Fail("ComboBox item containing '" + needle + "' not found.");
        }

        private static string CollectMenuText(ContextMenuStrip menu)
        {
            string res = "";
            for (int i = 0; i < menu.Items.Count; i++)
            {
                res += (menu.Items[i].Text ?? "") + "\n";
            }
            return res;
        }

        private static void FindInlineSaveFeedback(Control root, ref bool found)
        {
            foreach (Control c in root.Controls)
            {
                if (c is Label && c.Visible && !string.IsNullOrEmpty(c.Text))
                {
                    string t = c.Text.ToLowerInvariant();
                    if (t.Contains("saved") || t.Contains("applied"))
                    {
                        found = true;
                        return;
                    }
                }
                if (c.HasChildren)
                {
                    FindInlineSaveFeedback(c, ref found);
                    if (found) return;
                }
            }
        }
    }
}
