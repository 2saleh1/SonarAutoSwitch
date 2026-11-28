using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace SonarAutoSwitch.Tests
{
    public static class Tier4_LiveRegistryE2ETests
    {
        public static List<TestCaseEntry> GetTests()
        {
            return new List<TestCaseEntry>
            {
                new TestCaseEntry("T4-01", "Full 41-entry MMDevices replica & BT connect/disconnect lifecycle", T4_01),
                new TestCaseEntry("T4-02", "Legacy user config.json upgrade & disambiguation", T4_02),
                new TestCaseEntry("T4-03", "Sonar offline -> online recovery & HTTP loopback verification", T4_03),
                new TestCaseEntry("T4-04", "Multi-monitor (BenQ RL2455 x2) & dual-controller (DualSense x2) collision", T4_04),
                new TestCaseEntry("T4-05", "Empty priority list ([]) & default-only user workflow", T4_05),
                new TestCaseEntry("T4-06", "Live HKLM read-only audit + 4 rendered PNG screenshots & Section D audit", T4_06)
            };
        }

        private static string BeginIsolatedConfigDir(TestContext ctx, out string prevEnv)
        {
            Assert.True(TestSeam.SupportsConfigDirEnvOverride(),
                "AppConfig must honor SONAR_AUTOSWITCH_CONFIG_DIR env override before isolated UI save tests can run safely.");
            prevEnv = Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR");
            string tempDir = ctx.CreateTempDirectory("SonarCfgT4_");
            Environment.SetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR", tempDir);
            return tempDir;
        }

        private static void EndIsolatedConfigDir(TestContext ctx, string tempDir, string prevEnv)
        {
            Environment.SetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR", prevEnv);
            ctx.SafeDeleteDirectory(tempDir);
        }

        private static AudioDeviceInfo EvaluateTarget(List<AudioDeviceInfo> allDevices, AppConfig cfg)
        {
            if (cfg.PriorityDevices != null)
            {
                for (int i = 0; i < cfg.PriorityDevices.Count; i++)
                {
                    AudioDeviceInfo m = AudioHelper.FindMatchingDevice(allDevices, cfg.PriorityDevices[i]);
                    if (m != null) return m;
                }
            }
            if (!string.IsNullOrEmpty(cfg.DefaultDevice))
            {
                return AudioHelper.FindMatchingDevice(allDevices, cfg.DefaultDevice);
            }
            return null;
        }

        private static void T4_01(TestContext ctx)
        {
            List<AudioDeviceInfo> entries41 = TestDataFactory.Build41EntryWindowsSnapshot();
            Assert.Equal(41, entries41.Count, "Snapshot must contain all 41 entries.");

            List<AudioDeviceInfo> activeOnly = AudioHelper.FilterAndDeduplicateDevices(entries41, false);
            Assert.Equal(3, activeOnly.Count, "41 entries with includeUnplugged=false must reduce to exactly 3 active physical devices.");

            List<AudioDeviceInfo> withUnplugged = AudioHelper.FilterAndDeduplicateDevices(entries41, true);
            Assert.Equal(9, withUnplugged.Count, "41 entries with includeUnplugged=true must reduce to 9 unique valid devices.");

            int kgCount = 0;
            for (int i = 0; i < withUnplugged.Count; i++)
            {
                AudioDeviceInfo d = withUnplugged[i];
                Assert.False(AudioHelper.IsSonarVirtualDevice(d), "Sonar leaked: " + d.DisplayName);
                Assert.False(AudioHelper.IsHandsFreeDevice(d), "Hands-Free leaked: " + d.DisplayName);
                Assert.False(d.IsNotPresent || d.IsDisabled || d.IsMasked, "Ghost/masked leaked: " + d.DisplayName);
                if (d.Name.IndexOf("KG241Q", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    kgCount++;
                    Assert.True(d.IsActive, "KG241Q S duplicate must collapse preferring Active.");
                }
            }
            Assert.Equal(1, kgCount, "KG241Q S must appear exactly once.");

            string prevEnv = Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR");
            string tempDir = null;
            try
            {
                tempDir = BeginIsolatedConfigDir(ctx, out prevEnv);
                var cfg = new AppConfig { PriorityDevices = new List<string>(), DefaultDevice = "", AutoStartWithWindows = false };
                using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
                {
                    TestSeam.RequireM2FormSeams(form);
                    TestSeam.SetDevicesForTesting(form, withUnplugged);

                    var cbActive = TestSeam.FindControl<ComboBox>(form, "comboActiveDevices", "_comboActiveDevices");
                    var cbDefault = TestSeam.FindControl<ComboBox>(form, "comboDefaultDevice", "_comboDefaultDevice");
                    var btnAdd = TestSeam.FindControl<Button>(form, "btnAddDetected", null);
                    var btnSave = TestSeam.FindControl<Button>(form, "btnSave", null);

                    SelectComboBySubstring(cbActive, "TOZO-T6");
                    TestSeam.ClickButton(btnAdd);
                    SelectComboBySubstring(cbActive, "soundcore");
                    TestSeam.ClickButton(btnAdd);
                    SelectComboBySubstring(cbDefault, "HyperX");
                    TestSeam.ClickSaveIsolated(ctx, form, btnSave);

                    AppConfig reloaded = AppConfig.LoadFromJson(File.ReadAllText(Path.Combine(tempDir, "config.json")));
                    Assert.Equal(2, reloaded.PriorityDevices.Count, "Expected 2 priority items saved.");

                    // State A: Only HyperX/monitors active -> falls back to HyperX
                    AudioDeviceInfo targetA = EvaluateTarget(entries41, reloaded);
                    Assert.NotNull(targetA, "State A must resolve fallback.");
                    Assert.Contains(targetA.Description, "HyperX", "State A must fall back to HyperX.");

                    // State B: TOZO-T6 stereo AND TOZO-T6 Hands-Free connect (0x1) -> must pick stereo TOZO-T6
                    AudioDeviceInfo tozoStereo = entries41.Find(delegate(AudioDeviceInfo d) { return d.Id.Contains("4780d444"); });
                    AudioDeviceInfo tozoHf = entries41.Find(delegate(AudioDeviceInfo d) { return d.Id.Contains("34a5d18b"); });
                    tozoStereo.DeviceState = 0x1;
                    tozoHf.DeviceState = 0x1;
                    AudioDeviceInfo targetB = EvaluateTarget(entries41, reloaded);
                    Assert.NotNull(targetB, "State B must match TOZO-T6.");
                    Assert.Equal(tozoStereo.Id, targetB.Id, "State B must select stereo TOZO-T6, NEVER Hands-Free.");

                    // State C: TOZO-T6 disconnects (0x8), soundcore Q30 connects (0x1) -> switches to soundcore Q30
                    tozoStereo.DeviceState = 0x8;
                    tozoHf.DeviceState = 0x8;
                    AudioDeviceInfo q30 = entries41.Find(delegate(AudioDeviceInfo d) { return d.Id.Contains("da85146d"); });
                    q30.DeviceState = 0x1;
                    AudioDeviceInfo targetC = EvaluateTarget(entries41, reloaded);
                    Assert.NotNull(targetC, "State C must match soundcore Q30.");
                    Assert.Equal(q30.Id, targetC.Id, "State C must select soundcore Q30.");

                    // State D: soundcore Q30 disconnects -> falls back to HyperX
                    q30.DeviceState = 0x8;
                    AudioDeviceInfo targetD = EvaluateTarget(entries41, reloaded);
                    Assert.NotNull(targetD, "State D must fall back to HyperX.");
                    Assert.Contains(targetD.Description, "HyperX", "State D must fall back to HyperX.");
                }
            }
            finally
            {
                if (tempDir != null) EndIsolatedConfigDir(ctx, tempDir, prevEnv);
            }
        }

        private static void T4_02(TestContext ctx)
        {
            string legacyJson = @"{
  ""priorityDevices"": [""TOZO"", ""Headphones"", ""Headset Earphone""],
  ""defaultDevice"": ""Headphones (soundcore  Q30)"",
  ""showNotifications"": false,
  ""autoStartWithWindows"": false
}";
            AppConfig cfg = AppConfig.LoadFromJson(legacyJson);
            Assert.Equal(3, cfg.PriorityDevices.Count, "Legacy priority list failed to load.");
            Assert.Equal("Headphones (soundcore  Q30)", cfg.DefaultDevice, "Legacy defaultDevice failed to load.");

            var tozo = TestDataFactory.Dev("{4780d444-804e-4ee0-9e43-84e8ae1ebc0d}", 0x1, "Headphones", "TOZO-T6", "BTHENUM", @"BTHENUM\1");
            var q30 = TestDataFactory.Dev("{da85146d-125b-49fc-a25e-37a3ada8f738}", 0x1, "Headphones", "soundcore  Q30", "BTHENUM", @"BTHENUM\2");
            var hyperX = TestDataFactory.Dev("{3f06e35d-3628-422c-ad46-0f6d39a186d2}", 0x1, "Headset Earphone", "HyperX Virtual Surround Sound", "USB", @"USB\1");
            var benq = TestDataFactory.Dev("{5913e21c-bb2e-411d-9464-89159d9e48d2}", 0x1, "BenQ RL2455", "NVIDIA High Definition Audio", "HDAUDIO", @"HD\1");

            // TOZO active -> matches TOZO-T6
            AudioDeviceInfo mTozo = AudioHelper.FindMatchingDevice(new[] { tozo, benq }, cfg.PriorityDevices[0]);
            Assert.NotNull(mTozo, "Legacy TOZO priority failed.");
            Assert.Equal(tozo.Id, mTozo.Id, "Matched wrong device for TOZO.");

            // Priority misses -> DefaultDevice resolves soundcore Q30 cleanly
            var noPrioCfg = new AppConfig { PriorityDevices = new List<string> { "TOZO" }, DefaultDevice = cfg.DefaultDevice };
            AudioDeviceInfo mFallback = EvaluateTarget(new List<AudioDeviceInfo> { q30, benq }, noPrioCfg);
            Assert.NotNull(mFallback, "Legacy DefaultDevice 'Headphones (soundcore  Q30)' failed to resolve.");
            Assert.Equal(q30.Id, mFallback.Id, "DefaultDevice resolved wrong device.");

            // Open UI, remove generic "Headphones", add HyperX -> verify unambiguous selector saved
            string prevEnv = Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR");
            string tempDir = null;
            try
            {
                tempDir = BeginIsolatedConfigDir(ctx, out prevEnv);
                using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
                {
                    TestSeam.RequireM2FormSeams(form);
                    TestSeam.SetDevicesForTesting(form, AudioHelper.FilterAndDeduplicateDevices(new[] { hyperX, benq }, true));

                    var list = TestSeam.FindControl<ListBox>(form, "listPriorities", "_listPriorities");
                    var cbActive = TestSeam.FindControl<ComboBox>(form, "comboActiveDevices", "_comboActiveDevices");
                    var btnAdd = TestSeam.FindControl<Button>(form, "btnAddDetected", null);
                    var btnSave = TestSeam.FindControl<Button>(form, "btnSave", null);
                    Button btnDelete = TestSeam.FindButtonContaining(form, "Delete") ?? TestSeam.FindButtonContaining(form, "Remove");

                    list.SelectedIndex = 1; // "Headphones"
                    TestSeam.ClickButton(btnDelete);
                    SelectComboBySubstring(cbActive, "HyperX");
                    TestSeam.ClickButton(btnAdd);
                    TestSeam.ClickSaveIsolated(ctx, form, btnSave);

                    AppConfig upgraded = AppConfig.LoadFromJson(File.ReadAllText(Path.Combine(tempDir, "config.json")));
                    Assert.False(upgraded.PriorityDevices.Contains("Headphones"), "Generic 'Headphones' should be removed.");
                    string addedHyperX = upgraded.PriorityDevices[upgraded.PriorityDevices.Count - 1];
                    Assert.NotEqual("Headset Earphone", addedHyperX, "HyperX selector must not be stripped to 'Headset Earphone'.");
                    Assert.Contains(addedHyperX, "HyperX", "Upgraded selector must retain HyperX identity.");
                }
            }
            finally
            {
                if (tempDir != null) EndIsolatedConfigDir(ctx, tempDir, prevEnv);
            }
        }

        private static void T4_03(TestContext ctx)
        {
            string prevEnv = Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR");
            string tempDir = null;
            try
            {
                tempDir = BeginIsolatedConfigDir(ctx, out prevEnv);

                // Offline UI open (<500ms) + transition to Online + real loopback HTTP SonarClient verification
                var cfg = new AppConfig { PriorityDevices = new List<string> { "TOZO-T6" }, DefaultDevice = "HyperX" };
                var sw = Stopwatch.StartNew();
                using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
                {
                    TestSeam.RequireM2FormSeams(form);
                    form.Show();
                    Application.DoEvents();
                    sw.Stop();
                    Assert.LessOrEqual(sw.ElapsedMilliseconds, 500, "Offline SettingsForm open blocked >500ms.");

                    TestSeam.SetSonarStatusForTesting(form, false, -1, null);
                    Application.DoEvents();
                    var lbl = TestSeam.FindControl<Label>(form, "lblStatus", "_lblStatus");
                    Assert.True(lbl.Text.IndexOf("not detected", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                lbl.Text.IndexOf("offline", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                lbl.Text.IndexOf("disconnected", StringComparison.OrdinalIgnoreCase) >= 0,
                        "Offline status text unclear: " + lbl.Text);

                    string tipOff = TestSeam.FormatTrayTooltipForTesting(false, -1, null);
                    Assert.NotNull(tipOff, "FormatTrayTooltip missing.");
                    Assert.LessOrEqual(tipOff.Length, 63, "Offline tooltip exceeded 63 chars.");

                    TestSeam.SetSonarStatusForTesting(form, true, 49853, "Headphones (TOZO-T6)");
                    Application.DoEvents();
                    Assert.True(lbl.Text.IndexOf("Connected", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                lbl.Text.IndexOf("49853", StringComparison.OrdinalIgnoreCase) >= 0,
                        "Online status text must show Connected & port: " + lbl.Text);
                }

                // Exercise real SonarClient HTTP methods against an isolated local TcpListener mock Sonar API
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                var requestedPaths = new List<string>();
                int stopFlag = 0;
                string currentDevice = "{0.0.0.00000000}.{old-id}";
                string targetDevice = "{0.0.0.00000000}.{4780d444-804e-4ee0-9e43-84e8ae1ebc0d}";

                var serverThread = new Thread(delegate()
                {
                    while (Interlocked.CompareExchange(ref stopFlag, 0, 0) == 0)
                    {
                        try
                        {
                            if (!listener.Pending())
                            {
                                Thread.Sleep(10);
                                continue;
                            }
                            using (TcpClient client = listener.AcceptTcpClient())
                            using (NetworkStream ns = client.GetStream())
                            using (var reader = new StreamReader(ns, Encoding.ASCII, false, 1024, true))
                            {
                                string reqLine = reader.ReadLine() ?? "";
                                while (true)
                                {
                                    string h = reader.ReadLine();
                                    if (string.IsNullOrEmpty(h)) break;
                                }
                                lock (requestedPaths) requestedPaths.Add(reqLine);

                                if (reqLine.StartsWith("PUT ", StringComparison.OrdinalIgnoreCase))
                                {
                                    currentDevice = targetDevice;
                                }

                                string body = string.Format(
                                    "[{{\"id\":\"game\",\"deviceId\":\"{0}\"}},{{\"id\":\"chat\",\"deviceId\":\"{0}\"}}]",
                                    currentDevice);
                                byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
                                string headers = string.Format(
                                    "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {0}\r\nConnection: close\r\n\r\n",
                                    bodyBytes.Length);
                                byte[] hdrBytes = Encoding.ASCII.GetBytes(headers);
                                ns.Write(hdrBytes, 0, hdrBytes.Length);
                                ns.Write(bodyBytes, 0, bodyBytes.Length);
                            }
                        }
                        catch { }
                    }
                }) { IsBackground = true };
                serverThread.Start();

                try
                {
                    var channels = new List<string> { "game", "chat" };
                    Assert.False(SonarClient.IsSonarMatching(port, targetDevice, channels), "Drift before PUT should return false.");
                    Assert.True(SonarClient.SwitchChannels(port, targetDevice, "Headphones (TOZO-T6)", channels, true), "SwitchChannels PUT failed.");
                    Assert.True(SonarClient.IsSonarMatching(port, targetDevice, channels), "IsSonarMatching after PUT should return true.");

                    lock (requestedPaths)
                    {
                        string joined = Uri.UnescapeDataString(string.Join("\n", requestedPaths.ToArray()));
                        Assert.Contains(joined, "/classicRedirections/game/deviceId/" + targetDevice, "Missing game PUT.");
                        Assert.Contains(joined, "/classicRedirections/chat/deviceId/" + targetDevice, "Missing chat PUT.");
                        Assert.Contains(joined, "/streamRedirections/monitoring/deviceId/" + targetDevice, "Missing monitoring PUT.");
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref stopFlag, 1);
                    try { listener.Stop(); } catch { }
                    try { serverThread.Join(500); } catch { }
                }
            }
            finally
            {
                if (tempDir != null) EndIsolatedConfigDir(ctx, tempDir, prevEnv);
            }
        }

        private static void T4_04(TestContext ctx)
        {
            var m1 = TestDataFactory.Dev("{40040001-0000-0000-0000-000000000001}", 0x1, "BenQ RL2455", "NVIDIA High Definition Audio", "HDAUDIO", @"HDAUDIO\FUNC_01\UID1");
            var m2 = TestDataFactory.Dev("{40040002-0000-0000-0000-000000000002}", 0x1, "BenQ RL2455", "NVIDIA High Definition Audio", "HDAUDIO", @"HDAUDIO\FUNC_01\UID2");
            var c1 = TestDataFactory.Dev("{40040003-0000-0000-0000-000000000003}", 0x1, "Speakers", "DualSense Wireless Controller", "USB", @"USB\VID_054C&PID_0CE6\1");
            var c2 = TestDataFactory.Dev("{40040004-0000-0000-0000-000000000004}", 0x1, "Speakers", "DualSense Wireless Controller", "USB", @"USB\VID_054C&PID_0CE6\2");

            var raw = new List<AudioDeviceInfo> { m1, m2, c1, c2 };
            var deduped = AudioHelper.FilterAndDeduplicateDevices(raw, false);
            Assert.Equal(4, deduped.Count, "All 4 distinct active collision devices must survive.");

            var labels = new HashSet<string>(StringComparer.Ordinal);
            var selectors = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < deduped.Count; i++)
            {
                Assert.True(labels.Add(deduped[i].SelectableLabel), "Collision SelectableLabel duplicate: " + deduped[i].SelectableLabel);
                Assert.True(selectors.Add(deduped[i].SelectorValue), "Collision SelectorValue duplicate: " + deduped[i].SelectorValue);
            }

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

                    var cbActive = TestSeam.FindControl<ComboBox>(form, "comboActiveDevices", "_comboActiveDevices");
                    var btnAdd = TestSeam.FindControl<Button>(form, "btnAddDetected", null);
                    var btnSave = TestSeam.FindControl<Button>(form, "btnSave", null);

                    Assert.Equal(4, cbActive.Items.Count, "Dropdown should show all 4 collision items.");
                    cbActive.SelectedIndex = 1; // 2nd BenQ RL2455
                    TestSeam.ClickButton(btnAdd);
                    TestSeam.ClickSaveIsolated(ctx, form, btnSave);

                    AppConfig reloaded = AppConfig.LoadFromJson(File.ReadAllText(Path.Combine(tempDir, "config.json")));
                    AudioDeviceInfo resolved = AudioHelper.FindMatchingDevice(raw, reloaded.PriorityDevices[0]);
                    Assert.NotNull(resolved, "Saved collision selector failed to resolve.");
                    Assert.Equal(m2.Id, resolved.Id, "Selected 2nd monitor must route to UID2 specifically.");
                }
            }
            finally
            {
                if (tempDir != null) EndIsolatedConfigDir(ctx, tempDir, prevEnv);
            }
        }

        private static void T4_05(TestContext ctx)
        {
            var hyperX = TestDataFactory.Dev("{3f06e35d-3628-422c-ad46-0f6d39a186d2}", 0x1, "Headset Earphone", "HyperX Virtual Surround Sound", "USB", @"USB\1");
            var benq = TestDataFactory.Dev("{5913e21c-bb2e-411d-9464-89159d9e48d2}", 0x1, "BenQ RL2455", "NVIDIA High Definition Audio", "HDAUDIO", @"HD\1");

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
                    TestSeam.SetDevicesForTesting(form, AudioHelper.FilterAndDeduplicateDevices(new[] { hyperX, benq }, true));

                    var list = TestSeam.FindControl<ListBox>(form, "listPriorities", "_listPriorities");
                    var cbDefault = TestSeam.FindControl<ComboBox>(form, "comboDefaultDevice", "_comboDefaultDevice");
                    var btnSave = TestSeam.FindControl<Button>(form, "btnSave", null);
                    Button btnDelete = TestSeam.FindButtonContaining(form, "Delete") ?? TestSeam.FindButtonContaining(form, "Remove");

                    list.SelectedIndex = 0;
                    TestSeam.ClickButton(btnDelete);
                    Assert.Equal(0, list.Items.Count, "Priority list should now be empty.");

                    SelectComboBySubstring(cbDefault, "HyperX");
                    TestSeam.ClickSaveIsolated(ctx, form, btnSave);

                    string json = File.ReadAllText(Path.Combine(tempDir, "config.json"));
                    Assert.Contains(json, "\"priorityDevices\"", "Saved JSON missing priorityDevices key.");

                    AppConfig reloaded = AppConfig.LoadFromJson(json);
                    Assert.Equal(0, reloaded.PriorityDevices.Count, "Empty priorityDevices: [] must NOT resurrect [TOZO].");
                    AudioDeviceInfo target = EvaluateTarget(new List<AudioDeviceInfo> { hyperX, benq }, reloaded);
                    Assert.NotNull(target, "Empty priority list must fall back to DefaultDevice.");
                    Assert.Equal(hyperX.Id, target.Id, "DefaultDevice should resolve to HyperX.");
                }
            }
            finally
            {
                if (tempDir != null) EndIsolatedConfigDir(ctx, tempDir, prevEnv);
            }
        }

        private static void T4_06(TestContext ctx)
        {
            // Part A: Read-only live HKLM registry check
            List<AudioDeviceInfo> liveAll = AudioHelper.GetAllRenderDevices();
            List<AudioDeviceInfo> liveSelectable = AudioHelper.GetSelectableRenderDevices(true);
            Assert.NotNull(liveAll, "Live GetAllRenderDevices returned null.");
            Assert.NotNull(liveSelectable, "Live GetSelectableRenderDevices returned null.");
            for (int i = 0; i < liveSelectable.Count; i++)
            {
                Assert.False(AudioHelper.IsSonarVirtualDevice(liveSelectable[i]), "Live selectable leaked Sonar: " + liveSelectable[i].DisplayName);
                Assert.False(AudioHelper.IsHandsFreeDevice(liveSelectable[i]), "Live selectable leaked Hands-Free: " + liveSelectable[i].DisplayName);
                Assert.False(liveSelectable[i].IsDisabled || liveSelectable[i].IsNotPresent || liveSelectable[i].IsMasked,
                    "Live selectable leaked inactive/masked: " + liveSelectable[i].DisplayName);
            }

            // Part B: Render & audit all 4 deterministic PNG screenshots for Agent-as-Judge
            if (!Directory.Exists(ctx.ScreenshotDir))
            {
                Directory.CreateDirectory(ctx.ScreenshotDir);
            }

            List<AudioDeviceInfo> snapshot41 = TestDataFactory.Build41EntryWindowsSnapshot();
            // Mark TOZO-T6 active for connected screenshot
            AudioDeviceInfo tozo = snapshot41.Find(delegate(AudioDeviceInfo d) { return d.Id.Contains("4780d444"); });
            tozo.DeviceState = 0x1;
            List<AudioDeviceInfo> devicesStd = AudioHelper.FilterAndDeduplicateDevices(snapshot41, true);

            // 1. 01_SettingsForm_Connected.png
            string shot1 = Path.Combine(ctx.ScreenshotDir, "01_SettingsForm_Connected.png");
            var cfgConnected = new AppConfig
            {
                PriorityDevices = new List<string>
                {
                    "Headphones (TOZO-T6)",
                    "Headphones (soundcore  Q30)",
                    "Headset Earphone (HyperX Virtual Surround Sound)"
                },
                DefaultDevice = "Headset Earphone (HyperX Virtual Surround Sound)",
                ShowNotifications = true,
                AutoStartWithWindows = true
            };
            using (SettingsForm form1 = TestSeam.CreateOffscreenSettingsForm(cfgConnected))
            {
                TestSeam.RequireM2FormSeams(form1);
                TestSeam.SetDevicesForTesting(form1, devicesStd);
                TestSeam.SetSonarStatusForTesting(form1, true, 49853, "Headphones (TOZO-T6)");
                using (Bitmap bmp1 = TestSeam.RenderFormToBitmap(form1))
                {
                    bmp1.Save(shot1, ImageFormat.Png);
                    UiAuditHelper.AuditSettingsForm(form1, bmp1, false, "01_SettingsForm_Connected");
                    UiAuditHelper.AuditPngFile(shot1);
                }
            }

            // 2. 02_SettingsForm_SonarOffline.png
            string shot2 = Path.Combine(ctx.ScreenshotDir, "02_SettingsForm_SonarOffline.png");
            using (SettingsForm form2 = TestSeam.CreateOffscreenSettingsForm(cfgConnected))
            {
                TestSeam.RequireM2FormSeams(form2);
                TestSeam.SetDevicesForTesting(form2, devicesStd);
                TestSeam.SetSonarStatusForTesting(form2, false, -1, null);
                using (Bitmap bmp2 = TestSeam.RenderFormToBitmap(form2))
                {
                    bmp2.Save(shot2, ImageFormat.Png);
                    UiAuditHelper.AuditSettingsForm(form2, bmp2, false, "02_SettingsForm_SonarOffline");
                    UiAuditHelper.AuditPngFile(shot2);
                }
            }

            // 3. 03_SettingsForm_LongNames.png
            string shot3 = Path.Combine(ctx.ScreenshotDir, "03_SettingsForm_LongNames.png");
            var longDevices = AudioHelper.FilterAndDeduplicateDevices(new[]
            {
                TestDataFactory.Dev("{50010001-0000-0000-0000-000000000001}", 0x1, "Headphones", "Sony WH-1000XM5 Wireless Noise Canceling Studio Reference Audio Edition", "BTHENUM", @"BTHENUM\1"),
                TestDataFactory.Dev("{50010002-0000-0000-0000-000000000002}", 0x1, "Speakers", "Focusrite Scarlett 18i20 USB-C Pro Multichannel Audio Interface Mk3", "USB", @"USB\2"),
                TestDataFactory.Dev("{50010003-0000-0000-0000-000000000003}", 0x8, "Speakers", "Bang & Olufsen Beoplay HX Reference Studio Monitor Edition", "BTHENUM", @"BTHENUM\3")
            }, true);
            var cfgLong = new AppConfig
            {
                PriorityDevices = new List<string>
                {
                    "Headphones (Sony WH-1000XM5 Wireless Noise Canceling Studio Reference Audio Edition)",
                    "Speakers (Focusrite Scarlett 18i20 USB-C Pro Multichannel Audio Interface Mk3)",
                    "Speakers (Bang & Olufsen Beoplay HX Reference Studio Monitor Edition)",
                    "Headset Earphone (HyperX Virtual Surround Sound)",
                    "Headphones (TOZO-T6)",
                    "Headphones (soundcore  Q30)"
                },
                DefaultDevice = "Speakers (Focusrite Scarlett 18i20 USB-C Pro Multichannel Audio Interface Mk3)"
            };
            using (SettingsForm form3 = TestSeam.CreateOffscreenSettingsForm(cfgLong))
            {
                TestSeam.RequireM2FormSeams(form3);
                TestSeam.SetDevicesForTesting(form3, longDevices);
                TestSeam.SetSonarStatusForTesting(form3, true, 49853, longDevices[0].DisplayName);
                using (Bitmap bmp3 = TestSeam.RenderFormToBitmap(form3))
                {
                    bmp3.Save(shot3, ImageFormat.Png);
                    UiAuditHelper.AuditSettingsForm(form3, bmp3, false, "03_SettingsForm_LongNames");
                    UiAuditHelper.AuditPngFile(shot3);
                }
            }

            // 4. 04_TrayMenu_Dark.png
            string shot4 = Path.Combine(ctx.ScreenshotDir, "04_TrayMenu_Dark.png");
            using (ContextMenuStrip menu = TestSeam.CreateTrayMenuForTesting(true, 49853, "Headphones (TOZO-T6)"))
            {
                Assert.NotNull(menu, "SonarAppContext.CreateTrayMenu() test seam missing.");
                using (Bitmap bmp4 = TestSeam.RenderMenuToBitmap(menu))
                {
                    bmp4.Save(shot4, ImageFormat.Png);
                    UiAuditHelper.AuditTrayMenu(menu, bmp4, "04_TrayMenu_Dark");
                    UiAuditHelper.AuditPngFile(shot4, 1500, 150, 80);
                }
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

    }
}
