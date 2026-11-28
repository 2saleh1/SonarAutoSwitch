using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace SonarAutoSwitch.Tests
{
    public static class Tier5_AdversarialRegressionTests
    {
        public static List<TestCaseEntry> GetTests()
        {
            return new List<TestCaseEntry>
            {
                new TestCaseEntry("T5-01", "P-A1: Active BT with MAC collapses unplugged same-DisplayName without MAC", T5_01),
                new TestCaseEntry("T5-02", "P-A2a/b: AudioDeviceInfo.DisplayName trims whitespace-only and trailing-space Description", T5_02),
                new TestCaseEntry("T5-03", "P-D1/D2/E6: SettingsForm normalized DefaultDevice and priority deduplication", T5_03),
                new TestCaseEntry("T5-04", "AppContext 0-arg CreateTrayMenu, Opening refresh, surrogate tooltip, and clean shutdown", T5_04),
                new TestCaseEntry("T5-05", "SonarClient HTTP 500/404, malformed JSON, and partial PUT failure resilience", T5_05),
                new TestCaseEntry("T5-06", "SonarClient.IsSonarMatchingJson edge cases (key order, nested decoy, null, single object)", T5_06),
                new TestCaseEntry("T5-07", "SonarClient.Log 2 MB rotation and .log.1 backup overwrite", T5_07),
                new TestCaseEntry("T5-08", "AppConfig JSON \\uXXXX, surrogate pairs, BOM, trailing commas, and depth > 64 guard", T5_08),
                new TestCaseEntry("T5-09", "AppConfig multi-thread Save/Load concurrency stress test", T5_09),
                new TestCaseEntry("T5-10", "SettingsForm real font+bounds DPI scaling at 125%, 150%, and 200%", T5_10),
                new TestCaseEntry("T5-11", "SettingsForm >100 items, inline save feedback geometry + timer, and ForceCloseForExit race", T5_11),
                new TestCaseEntry("T5-12", "Program.IsSilentArgument edge cases (--no-silent rejection and multi-arg matching)", T5_12),
                new TestCaseEntry("T5-13", "V-A1b: Unplugged BT with MAC collapses unplugged same-DisplayName without MAC", T5_13)
            };
        }

        private static string BeginIsolatedConfigDir(TestContext ctx, out string prevEnv)
        {
            Assert.True(TestSeam.SupportsConfigDirEnvOverride(),
                "AppConfig must honor SONAR_AUTOSWITCH_CONFIG_DIR env override before isolated Tier 5 tests run.");
            prevEnv = Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR");
            string tempDir = ctx.CreateTempDirectory("SonarCfgT5_");
            Environment.SetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR", tempDir);
            return tempDir;
        }

        private static void EndIsolatedConfigDir(TestContext ctx, string tempDir, string prevEnv)
        {
            Environment.SetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR", prevEnv);
            ctx.SafeDeleteDirectory(tempDir);
        }

        private static void T5_01(TestContext ctx)
        {
            // P-A1: Active BT w/ MAC + unplugged same-DisplayName w/o MAC must collapse to 1 Active
            var btActive = TestDataFactory.Dev(
                "{51010001-0000-0000-0000-000000000001}",
                0x1,
                "Headphones",
                "TOZO-T6",
                "BTHENUM",
                @"{1}.BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_VID&00010094\7&2E9E88A3&0&58FCC62950F6_C00000000");

            var staleUnpluggedNoMac = TestDataFactory.Dev(
                "{51010002-0000-0000-0000-000000000002}",
                0x8,
                "Headphones",
                "TOZO-T6",
                "BTHENUM",
                "");

            List<AudioDeviceInfo> collapsed = AudioHelper.FilterAndDeduplicateDevices(
                new[] { staleUnpluggedNoMac, btActive }, true);

            Assert.Equal(1, collapsed.Count, "Active BT w/ MAC + unplugged same-DisplayName w/o MAC must collapse to 1.");
            Assert.True(collapsed[0].IsActive, "Surviving device must be Active.");
            Assert.Equal(btActive.Id, collapsed[0].Id, "Active BT endpoint with MAC must survive.");
            Assert.Equal("Headphones (TOZO-T6)", collapsed[0].SelectableLabel, "Collapsed label must not carry [#1] or [Offline].");

            // Distinct simultaneous active devices sharing DisplayName must still be preserved and disambiguated
            var secondActiveNoMac = TestDataFactory.Dev(
                "{51010003-0000-0000-0000-000000000003}",
                0x1,
                "Headphones",
                "TOZO-T6",
                "USB",
                @"USB\VID_1234\1");

            List<AudioDeviceInfo> bothActive = AudioHelper.FilterAndDeduplicateDevices(
                new[] { btActive, staleUnpluggedNoMac, secondActiveNoMac }, true);
            Assert.Equal(2, bothActive.Count, "Distinct simultaneous active devices must remain selectable while unplugged duplicate drops.");
            Assert.True(bothActive[0].IsActive && bothActive[1].IsActive, "Both surviving entries must be Active.");
        }

        private static void T5_02(TestContext ctx)
        {
            // P-A2a: Whitespace-only Description
            var wsDesc = new AudioDeviceInfo { Name = "Headphones", Description = "   " };
            Assert.Equal("Headphones", wsDesc.DisplayName, "Whitespace-only Description must be treated as empty.");

            // P-A2b: Trailing-space identical Description
            var trailDesc = new AudioDeviceInfo { Name = "HDMI", Description = "HDMI " };
            Assert.Equal("HDMI", trailDesc.DisplayName, "Trailing-space identical Description must not repeat 'HDMI (HDMI )'.");

            // Additional whitespace boundaries
            var leadTrail = new AudioDeviceInfo { Name = "  Speakers  ", Description = "  Realtek(R) Audio  " };
            Assert.Equal("Speakers (Realtek(R) Audio)", leadTrail.DisplayName, "DisplayName must trim Name and Description.");

            var emptyNameWithDesc = new AudioDeviceInfo { Name = "   ", Description = "  TOZO-T6  " };
            Assert.Equal("TOZO-T6", emptyNameWithDesc.DisplayName, "Whitespace-only Name should fall back to trimmed Description.");

            var bothWs = new AudioDeviceInfo { Name = "  ", Description = "\t" };
            Assert.Equal("Unknown Device", bothWs.DisplayName, "Whitespace-only Name and Description should return Unknown Device.");
        }

        private static void T5_03(TestContext ctx)
        {
            var q30 = TestDataFactory.Dev("{53010001-0000-0000-0000-000000000001}", 0x1, "Headphones", "soundcore  Q30", "BTHENUM", @"BTHENUM\1");
            var tozo = TestDataFactory.Dev("{53010002-0000-0000-0000-000000000002}", 0x1, "Headphones", "TOZO-T6", "BTHENUM", @"BTHENUM\2");

            // P-D1 & P-D2: Double-space legacy DefaultDevice and priority deduplication
            var cfgDoubleSpace = new AppConfig
            {
                PriorityDevices = new List<string> { "Headphones (soundcore  Q30)" },
                DefaultDevice = "Headphones (soundcore  Q30)"
            };

            using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfgDoubleSpace))
            {
                TestSeam.RequireM2FormSeams(form);
                TestSeam.SetDevicesForTesting(form, AudioHelper.FilterAndDeduplicateDevices(new[] { q30 }, true));

                var cbDefault = TestSeam.FindControl<ComboBox>(form, "comboDefaultDevice", "_comboDefaultDevice");
                var cbActive = TestSeam.FindControl<ComboBox>(form, "comboActiveDevices", "_comboActiveDevices");
                var list = TestSeam.FindControl<ListBox>(form, "listPriorities", "_listPriorities");
                var btnAdd = TestSeam.FindControl<Button>(form, "btnAddDetected", null);
                var txtKw = TestSeam.FindControl<TextBox>(form, "txtCustomKeyword", "_txtCustomKeyword");
                var btnAddKw = TestSeam.FindControl<Button>(form, "btnAddKeyword", null);

                Assert.Equal(1, cbDefault.Items.Count, "Double-space legacy DefaultDevice must match existing Q30 item without inserting LegacyDefaultItem.");
                Assert.Equal(0, cbDefault.SelectedIndex, "Existing Q30 item must be selected.");

                cbActive.SelectedIndex = 0;
                TestSeam.ClickButton(btnAdd);
                Assert.Equal(1, list.Items.Count, "Adding detected 'Headphones (soundcore Q30)' must deduplicate against 'Headphones (soundcore  Q30)'.");

                txtKw.Text = "  HEADPHONES (SOUNDCORE   Q30) ";
                TestSeam.ClickButton(btnAddKw);
                Assert.Equal(1, list.Items.Count, "Adding case/whitespace-variant custom keyword must deduplicate against existing item.");
            }

            // P-E6: Case-variant DefaultDevice
            var cfgCase = new AppConfig
            {
                PriorityDevices = new List<string>(),
                DefaultDevice = "headphones (tozo-t6)"
            };

            using (SettingsForm form2 = TestSeam.CreateOffscreenSettingsForm(cfgCase))
            {
                TestSeam.RequireM2FormSeams(form2);
                TestSeam.SetDevicesForTesting(form2, AudioHelper.FilterAndDeduplicateDevices(new[] { tozo }, true));

                var cbDefault2 = TestSeam.FindControl<ComboBox>(form2, "comboDefaultDevice", "_comboDefaultDevice");
                Assert.Equal(1, cbDefault2.Items.Count, "Case-variant DefaultDevice 'headphones (tozo-t6)' must match existing item without inserting duplicate.");
                Assert.Equal(0, cbDefault2.SelectedIndex, "Existing TOZO-T6 item must be selected.");
            }
        }

        private static void T5_04(TestContext ctx)
        {
            string prevEnv = Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR");
            string tempDir = null;
            try
            {
                tempDir = BeginIsolatedConfigDir(ctx, out prevEnv);

                // Empty selectors so any worker tick returns immediately without probing/touching host Sonar or audio devices
                var cfg = new AppConfig
                {
                    PriorityDevices = new List<string>(),
                    DefaultDevice = "",
                    ShowNotifications = false,
                    AutoStartWithWindows = false
                };

                using (var appCtx = new SonarAppContext(cfg, true, false))
                {
                    // 0-arg CreateTrayMenu() + Opening handler live refresh
                    using (ContextMenuStrip menu = appCtx.CreateTrayMenu())
                    {
                        Assert.NotNull(menu, "0-arg CreateTrayMenu() returned null.");
                        menu.Show(new Point(-20000, -20000));
                        Application.DoEvents();
                        menu.Close();
                        Application.DoEvents();

                        ToolStripItem statusItem = menu.Items["trayItemStatus"];
                        Assert.NotNull(statusItem, "trayItemStatus missing.");
                        Assert.False(string.IsNullOrWhiteSpace(statusItem.Text), "Status item text should be populated after Opening.");

                        // Ampersand escaping in UpdateTrayStatusForTesting
                        appCtx.UpdateTrayStatusForTesting(menu, true, 49853, "Speakers (Bang & Olufsen)");
                        Assert.Contains(statusItem.Text, "Bang && Olufsen", "Ampersand must be escaped in tray menu item text.");
                    }

                    // Surrogate pair boundary in FormatTrayTooltip (63-char limit)
                    string prefix = new string('A', 44) + "\uD83C\uDFA7"; // "SonarAutoSwitch: " (17) + 44 + 2 = 63; cut at 60 lands on high surrogate
                    string tip = SonarAppContext.FormatTrayTooltip(true, 49853, prefix + "Extra");
                    Assert.NotNull(tip, "FormatTrayTooltip returned null.");
                    Assert.LessOrEqual(tip.Length, 63, "Tooltip exceeded 63 chars.");
                    Assert.True(tip.EndsWith("...", StringComparison.Ordinal), "Long tooltip should end with '...'.");
                    int beforeEllipsis = tip.Length - 4;
                    Assert.False(char.IsHighSurrogate(tip[beforeEllipsis]), "FormatTrayTooltip must not split a UTF-16 surrogate pair.");

                    // Start background audio worker safely with empty config and verify clean shutdown without ObjectDisposedException
                    MethodInfo startWorker = typeof(SonarAppContext).GetMethod("StartAudioWorker", BindingFlags.Instance | BindingFlags.NonPublic);
                    Assert.NotNull(startWorker, "StartAudioWorker method missing.");
                    startWorker.Invoke(appCtx, null);

                    Thread.Sleep(50);

                    appCtx.ExitApplication();
                    appCtx.Dispose(); // Idempotent second cleanup
                }

                string logFile = Path.Combine(tempDir, "sonar_autoswitch.log");
                if (File.Exists(logFile))
                {
                    string logContent = File.ReadAllText(logFile);
                    Assert.NotContains(logContent, "Worker loop exception", "Clean shutdown logged spurious worker exception: " + logContent);
                    Assert.NotContains(logContent, "ObjectDisposedException", "Clean shutdown hit ObjectDisposedException: " + logContent);
                }
            }
            finally
            {
                if (tempDir != null) EndIsolatedConfigDir(ctx, tempDir, prevEnv);
            }
        }

        private static void T5_05(TestContext ctx)
        {
            string prevEnv = Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR");
            string tempDir = null;
            try
            {
                tempDir = BeginIsolatedConfigDir(ctx, out prevEnv);

                int mode = 0; // 0 = 500, 1 = 404, 2 = 200 malformed JSON, 3 = partial PUT failure
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                int stopFlag = 0;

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

                                int curMode = Interlocked.CompareExchange(ref mode, 0, 0);
                                string statusLine = "HTTP/1.1 200 OK";
                                string body = "[]";

                                if (curMode == 0)
                                {
                                    statusLine = "HTTP/1.1 500 Internal Server Error";
                                    body = "error";
                                }
                                else if (curMode == 1)
                                {
                                    statusLine = "HTTP/1.1 404 Not Found";
                                    body = "not found";
                                }
                                else if (curMode == 2)
                                {
                                    statusLine = "HTTP/1.1 200 OK";
                                    body = "{broken json";
                                }
                                else if (curMode == 3)
                                {
                                    if (reqLine.IndexOf("/chat/", StringComparison.OrdinalIgnoreCase) >= 0)
                                    {
                                        statusLine = "HTTP/1.1 500 Internal Server Error";
                                        body = "fail";
                                    }
                                    else
                                    {
                                        statusLine = "HTTP/1.1 200 OK";
                                        body = "ok";
                                    }
                                }

                                byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
                                string hdr = string.Format(
                                    "{0}\r\nContent-Type: application/json\r\nContent-Length: {1}\r\nConnection: close\r\n\r\n",
                                    statusLine, bodyBytes.Length);
                                byte[] hdrBytes = Encoding.ASCII.GetBytes(hdr);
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

                    // Mode 0: HTTP 500
                    Interlocked.Exchange(ref mode, 0);
                    Assert.False(SonarClient.TestSonarApi(port), "HTTP 500 must return TestSonarApi=false.");
                    Assert.False(SonarClient.IsSonarMatching(port, "dev-1", channels), "HTTP 500 must return IsSonarMatching=false.");

                    // Mode 1: HTTP 404
                    Interlocked.Exchange(ref mode, 1);
                    Assert.False(SonarClient.TestSonarApi(port), "HTTP 404 must return TestSonarApi=false.");
                    Assert.False(SonarClient.IsSonarMatching(port, "dev-1", channels), "HTTP 404 must return IsSonarMatching=false.");

                    // Mode 2: HTTP 200 with malformed JSON
                    Interlocked.Exchange(ref mode, 2);
                    Assert.False(SonarClient.IsSonarMatching(port, "dev-1", channels), "Malformed JSON must return IsSonarMatching=false without throwing.");

                    // Mode 3: Partial PUT failure (game=200, chat=500)
                    Interlocked.Exchange(ref mode, 3);
                    bool switched = SonarClient.SwitchChannels(port, "dev-1", "Test Device", channels, false);
                    Assert.False(switched, "Partial PUT failure must return false.");
                    string logText = File.ReadAllText(SonarClient.LogPath);
                    Assert.Contains(logText, "Partial failure", "Partial PUT failure must be logged.");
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

        private static void T5_06(TestContext ctx)
        {
            string target = "{0.0.0.00000000}.{11111111-1111-1111-1111-111111111111}";

            // Reversed key order (deviceId before id)
            string reversed = string.Format(
                "[{{\"deviceId\":\"{0}\",\"id\":\"game\"}},{{\"deviceId\":\"{0}\",\"id\":\"chat\"}}]",
                target);
            Assert.True(SonarClient.IsSonarMatchingJson(reversed, target, new[] { "game", "chat" }),
                "Reversed key order (deviceId before id) must match.");

            // Nested decoy object inside redirection item
            string nestedDecoy = string.Format(
                "[{{\"id\":\"game\",\"nested\":{{\"id\":\"chat\",\"deviceId\":\"wrong\"}},\"deviceId\":\"{0}\"}},{{\"id\":\"chat\",\"deviceId\":\"{0}\"}}]",
                target);
            Assert.True(SonarClient.IsSonarMatchingJson(nestedDecoy, target, new[] { "game", "chat" }),
                "Nested decoy object must not overwrite top-level channel mapping.");

            // deviceId: null
            string nullDevice = "[{\"id\":\"game\",\"deviceId\":null}]";
            Assert.False(SonarClient.IsSonarMatchingJson(nullDevice, target, new[] { "game" }),
                "deviceId: null must return false.");

            // Single-object JSON
            string singleObj = string.Format("{{\"id\":\"game\",\"deviceId\":\"{0}\"}}", target);
            Assert.True(SonarClient.IsSonarMatchingJson(singleObj, target, new[] { "game" }),
                "Single-object JSON must match requested channel.");
            Assert.False(SonarClient.IsSonarMatchingJson(singleObj, target, new[] { "game", "chat" }),
                "Single-object JSON missing chat channel must return false.");

            // Empty channel entries ignored safely
            Assert.True(SonarClient.IsSonarMatchingJson(singleObj, target, new[] { "", "game", null }),
                "Empty/null channel names should be ignored.");
        }

        private static void T5_07(TestContext ctx)
        {
            string prevEnv = Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR");
            string tempDir = null;
            try
            {
                tempDir = BeginIsolatedConfigDir(ctx, out prevEnv);
                string logPath = SonarClient.LogPath;
                string backupPath = logPath + ".1";

                // Seed >2 MB log file + existing .1 backup
                byte[] bigPayload = new byte[(2 * 1024 * 1024) + 256];
                for (int i = 0; i < bigPayload.Length; i++) bigPayload[i] = (byte)'X';
                File.WriteAllBytes(logPath, bigPayload);
                File.WriteAllText(backupPath, "OLD_BACKUP_CONTENT", Encoding.UTF8);

                SonarClient.Log("Fresh post-rotation entry");

                Assert.True(File.Exists(backupPath), ".log.1 backup file must exist after rotation.");
                Assert.True(new FileInfo(backupPath).Length > 2 * 1024 * 1024, ".log.1 must hold the rotated >2MB file (old backup overwritten).");
                Assert.True(File.Exists(logPath), "New sonar_autoswitch.log must exist after rotation.");
                string currentLog = File.ReadAllText(logPath, Encoding.UTF8);
                Assert.Contains(currentLog, "Fresh post-rotation entry", "New log file must contain post-rotation message.");
                Assert.LessOrEqual(new FileInfo(logPath).Length, 4096, "New rotated log file must be small.");
            }
            finally
            {
                if (tempDir != null) EndIsolatedConfigDir(ctx, tempDir, prevEnv);
            }
        }

        private static void T5_08(TestContext ctx)
        {
            string deepNested = new string('{', 120) + "\"k\":1" + new string('}', 120);
            string trickyJson = "\uFEFF" +
                "{\n" +
                "  \"priorityDevices\": [\"Dev\\u0041\", \"Emoji\\uD83D\\uDE00\", \"Lit\\\\u0041\", \"Trail\\\\\", ],\n" +
                "  \"defaultDevice\": \"\",\n" +
                "  \"showNotifications\": TRUE,\n" +
                "  \"autoStartWithWindows\": true_ish,\n" +
                "  \"deepExtra\": " + deepNested + ",\n" +
                "  \"includeMonitoring\": false,\n" +
                "}";

            AppConfig cfg = AppConfig.LoadFromJson(trickyJson);
            Assert.NotNull(cfg, "LoadFromJson returned null on tricky JSON.");
            Assert.Equal(4, cfg.PriorityDevices.Count, "PriorityDevices count mismatch with BOM/escapes/trailing comma.");
            Assert.Equal("DevA", cfg.PriorityDevices[0], "\\u0041 unescape mismatch.");
            Assert.Equal("Emoji\uD83D\uDE00", cfg.PriorityDevices[1], "Surrogate pair unescape mismatch.");
            Assert.Equal("Lit\\u0041", cfg.PriorityDevices[2], "Escaped backslash before u0041 must stay literal.");
            Assert.Equal("Trail\\", cfg.PriorityDevices[3], "Trailing escaped backslash mismatch.");
            Assert.Equal("", cfg.DefaultDevice, "Explicit empty defaultDevice must stay empty.");
            Assert.True(cfg.ShowNotifications, "Uppercase TRUE must parse as true.");
            Assert.True(cfg.AutoStartWithWindows, "Invalid 'true_ish' token should keep default value (true).");

            // Standalone depth > 64 guard test
            string hugeDepthOnly = "{\"extra\":" + new string('[', 150) + "1" + new string(']', 150) + ",\"defaultDevice\":\"AfterDeep\"}";
            AppConfig deepCfg = AppConfig.LoadFromJson(hugeDepthOnly);
            Assert.NotNull(deepCfg, "Depth > 64 guard must prevent StackOverflowException.");
        }

        private static void T5_09(TestContext ctx)
        {
            string tempDir = ctx.CreateTempDirectory("SonarCfgConc_");
            try
            {
                string cfgPath = Path.Combine(tempDir, "config.json");
                int threadCount = 8;
                int itersPerThread = 15;
                int completed = 0;
                Exception firstError = null;
                var allDone = new ManualResetEvent(false);

                for (int t = 0; t < threadCount; t++)
                {
                    int tid = t;
                    ThreadPool.QueueUserWorkItem(delegate(object state)
                    {
                        try
                        {
                            for (int i = 0; i < itersPerThread; i++)
                            {
                                var c = new AppConfig
                                {
                                    PriorityDevices = new List<string> { "Dev-" + tid + "-" + i },
                                    DefaultDevice = "Default-" + tid,
                                    ShowNotifications = (i % 2 == 0)
                                };
                                c.Save(cfgPath);
                                AppConfig loaded = AppConfig.Load(cfgPath);
                                Assert.NotNull(loaded, "Concurrent Load returned null.");
                                Assert.NotNull(loaded.PriorityDevices, "Concurrent Load returned null PriorityDevices.");
                            }
                        }
                        catch (Exception ex)
                        {
                            Interlocked.CompareExchange(ref firstError, ex, null);
                        }
                        finally
                        {
                            if (Interlocked.Increment(ref completed) == threadCount)
                            {
                                allDone.Set();
                            }
                        }
                    });
                }

                Assert.True(allDone.WaitOne(15000), "Concurrent AppConfig Save/Load timed out.");
                Assert.Null(firstError, firstError != null ? ("Concurrent Save/Load threw: " + firstError.Message) : "");

                string[] leftoverTmps = Directory.GetFiles(tempDir, "*.tmp");
                Assert.Equal(0, leftoverTmps.Length, "Atomic Save left behind temporary .tmp files.");
                AppConfig finalCfg = AppConfig.Load(cfgPath);
                Assert.Equal(1, finalCfg.PriorityDevices.Count, "Final persisted config corrupted.");
            }
            finally
            {
                ctx.SafeDeleteDirectory(tempDir);
            }
        }

        private static void T5_10(TestContext ctx)
        {
            var devices = AudioHelper.FilterAndDeduplicateDevices(new[]
            {
                TestDataFactory.Dev("{51000001-0000-0000-0000-000000000001}", 0x1, "Headphones", "Sony WH-1000XM5 Wireless Studio Reference Edition", "BTHENUM", @"BTHENUM\1"),
                TestDataFactory.Dev("{51000002-0000-0000-0000-000000000002}", 0x1, "Speakers", "Focusrite Scarlett 18i20 USB-C Audio Interface", "USB", @"USB\2")
            }, true);

            var cfg = new AppConfig
            {
                PriorityDevices = new List<string> { "Headphones (Sony WH-1000XM5 Wireless Studio Reference Edition)" },
                DefaultDevice = "Speakers (Focusrite Scarlett 18i20 USB-C Audio Interface)"
            };

            float[] cumulativeFactors = new float[] { 1.25f, 1.50f / 1.25f, 2.00f / 1.50f };
            string[] labels = new string[] { "T5-10-125DPI", "T5-10-150DPI", "T5-10-200DPI" };

            using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
            {
                TestSeam.RequireM2FormSeams(form);
                TestSeam.SetDevicesForTesting(form, devices);
                TestSeam.SetSonarStatusForTesting(form, true, 49853, devices[0].DisplayName);

                var scaledFonts = new List<Font>();
                try
                {
                    for (int i = 0; i < cumulativeFactors.Length; i++)
                    {
                        float f = cumulativeFactors[i];
                        ScaleFormAndFonts(form, f, scaledFonts);
                        using (Bitmap bmp = TestSeam.RenderFormToBitmap(form))
                        {
                            UiAuditHelper.AuditSettingsForm(form, bmp, true, labels[i]);
                        }
                    }
                }
                finally
                {
                    for (int i = 0; i < scaledFonts.Count; i++)
                    {
                        try { scaledFonts[i].Dispose(); } catch { }
                    }
                }
            }
        }

        private static void ScaleFormAndFonts(SettingsForm form, float factor, List<Font> createdFonts)
        {
            var fontMap = new Dictionary<Font, Font>();
            ScaleFontsRecursive(form, factor, fontMap, createdFonts);
            form.Scale(new SizeF(factor, factor));
        }

        private static void ScaleFontsRecursive(Control ctrl, float factor, Dictionary<Font, Font> fontMap, List<Font> createdFonts)
        {
            if (ctrl.Font != null)
            {
                Font newFont;
                if (!fontMap.TryGetValue(ctrl.Font, out newFont))
                {
                    newFont = new Font(ctrl.Font.FontFamily, ctrl.Font.Size * factor, ctrl.Font.Style);
                    fontMap[ctrl.Font] = newFont;
                    createdFonts.Add(newFont);
                }
                ctrl.Font = newFont;
            }

            foreach (Control child in ctrl.Controls)
            {
                ScaleFontsRecursive(child, factor, fontMap, createdFonts);
            }
        }

        private static void T5_11(TestContext ctx)
        {
            string prevEnv = Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR");
            string tempDir = null;
            try
            {
                tempDir = BeginIsolatedConfigDir(ctx, out prevEnv);

                // >100 priority items in DarkListBox + _lblSaveFeedback geometry & timer tick
                var priorities = new List<string>();
                for (int i = 1; i <= 108; i++)
                {
                    priorities.Add("Audio Endpoint Priority #" + i);
                }

                var cfg = new AppConfig
                {
                    PriorityDevices = priorities,
                    DefaultDevice = "",
                    AutoStartWithWindows = false
                };

                using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
                {
                    TestSeam.RequireM2FormSeams(form);
                    TestSeam.SetDevicesForTesting(form, new List<AudioDeviceInfo>());
                    TestSeam.SetSonarStatusForTesting(form, false, -1, null);

                    var list = TestSeam.FindControl<ListBox>(form, "listPriorities", "_listPriorities");
                    list.TopIndex = 99; // Scroll to #100..#108

                    using (Bitmap bmp = TestSeam.RenderFormToBitmap(form))
                    {
                        UiAuditHelper.AuditSettingsForm(form, bmp, false, "T5-11-108Items");
                    }

                    var lblFeedback = TestSeam.FindControl<Label>(form, "lblSaveFeedback", "_lblSaveFeedback");
                    var btnSave = TestSeam.FindControl<Button>(form, "btnSave", null);
                    Assert.NotNull(lblFeedback, "lblSaveFeedback missing.");

                    TestSeam.ClickSaveIsolated(ctx, form, btnSave);
                    Application.DoEvents();

                    Assert.True(lblFeedback.Visible, "lblSaveFeedback must be visible after Save on shown form.");
                    Assert.Contains(lblFeedback.Text, "Settings saved", "lblSaveFeedback text mismatch.");
                    Assert.True(lblFeedback.Right <= btnSave.Left,
                        string.Format("lblSaveFeedback ({0}) overlaps btnSave ({1}).", lblFeedback.Right, btnSave.Left));

                    // Invoke _feedbackTimer tick to confirm feedback hides cleanly
                    FieldInfo fiTimer = typeof(SettingsForm).GetField("_feedbackTimer", BindingFlags.Instance | BindingFlags.NonPublic);
                    Assert.NotNull(fiTimer, "_feedbackTimer field missing.");
                    var timer = fiTimer.GetValue(form) as System.Windows.Forms.Timer;
                    Assert.NotNull(timer, "_feedbackTimer is null.");
                    MethodInfo onTick = typeof(System.Windows.Forms.Timer).GetMethod("OnTick", BindingFlags.Instance | BindingFlags.NonPublic);
                    Assert.NotNull(onTick, "Timer.OnTick missing.");
                    onTick.Invoke(timer, new object[] { EventArgs.Empty });
                    Application.DoEvents();
                    Assert.False(lblFeedback.Visible, "lblSaveFeedback must hide after _feedbackTimer tick.");
                }

                // Rapid Show -> ForceCloseForExit -> Dispose race with in-flight CheckSonarStatusAsync
                for (int r = 0; r < 3; r++)
                {
                    using (SettingsForm raceForm = TestSeam.CreateOffscreenSettingsForm(new AppConfig()))
                    {
                        raceForm.Show();
                        raceForm.ForceCloseForExit();
                    }
                    Application.DoEvents();
                }
            }
            finally
            {
                if (tempDir != null) EndIsolatedConfigDir(ctx, tempDir, prevEnv);
            }
        }

        private static void T5_12(TestContext ctx)
        {
            MethodInfo mSilent = typeof(Program).GetMethod("IsSilentArgument", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.NotNull(mSilent, "Program.IsSilentArgument missing.");

            Assert.False((bool)mSilent.Invoke(null, new object[] { null }), "null args must return false.");
            Assert.False((bool)mSilent.Invoke(null, new object[] { new string[0] }), "empty args must return false.");
            Assert.False((bool)mSilent.Invoke(null, new object[] { new string[] { "--no-silent" } }), "--no-silent must be rejected.");
            Assert.False((bool)mSilent.Invoke(null, new object[] { new string[] { "--silent=false" } }), "--silent=false must be rejected.");
            Assert.False((bool)mSilent.Invoke(null, new object[] { new string[] { "silent-mode" } }), "silent-mode must be rejected.");
            Assert.False((bool)mSilent.Invoke(null, new object[] { new string[] { "   " } }), "whitespace arg must be rejected.");

            Assert.True((bool)mSilent.Invoke(null, new object[] { new string[] { "--silent" } }), "--silent must return true.");
            Assert.True((bool)mSilent.Invoke(null, new object[] { new string[] { "-silent" } }), "-silent must return true.");
            Assert.True((bool)mSilent.Invoke(null, new object[] { new string[] { "/silent" } }), "/silent must return true.");
            Assert.True((bool)mSilent.Invoke(null, new object[] { new string[] { "silent" } }), "silent must return true.");
            Assert.True((bool)mSilent.Invoke(null, new object[] { new string[] { "--other", "  --SILENT  " } }), "multi-arg trimmed --SILENT must return true.");
        }

        private static void T5_13(TestContext ctx)
        {
            // V-A1b: Unplugged BTHENUM w/ MAC + stale unplugged non-MAC w/o MAC sharing DisplayName
            string btInst = @"{1}.BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_VID&00010094\7&2E9E88A3&0&58FCC62950F6_C00000000";
            var btUnpluggedWithMac = TestDataFactory.Dev(
                "{51010004-0000-0000-0000-000000000004}",
                0x8,
                "Headphones",
                "TOZO-T6",
                "BTHENUM",
                btInst);

            var staleUnpluggedNoMac = TestDataFactory.Dev(
                "{51010002-0000-0000-0000-000000000002}",
                0x8,
                "Headphones",
                "TOZO-T6",
                "BTHENUM",
                "");

            List<AudioDeviceInfo> result = AudioHelper.FilterAndDeduplicateDevices(
                new[] { staleUnpluggedNoMac, btUnpluggedWithMac }, true);

            Assert.Equal(1, result.Count, "Unplugged BT w/ MAC + unplugged non-MAC duplicate must collapse to 1.");
            Assert.True(result[0].IsUnplugged, "Surviving collapsed device must be Unplugged.");
            Assert.Equal(btUnpluggedWithMac.Id, result[0].Id, "Real BT endpoint with MAC must survive.");
            Assert.Equal("Headphones (TOZO-T6) [Offline]", result[0].SelectableLabel, "Collapsed label must be 'Headphones (TOZO-T6) [Offline]'.");
            Assert.Equal("Headphones (TOZO-T6)", result[0].SelectorValue, "SelectorValue must be clean DisplayName 'Headphones (TOZO-T6)'.");

            // When the BT headset later connects, SelectorValue captured while offline must resolve it
            var btConnectedWithMac = TestDataFactory.Dev(
                "{51010004-0000-0000-0000-000000000004}",
                0x1,
                "Headphones",
                "TOZO-T6",
                "BTHENUM",
                btInst);

            AudioDeviceInfo resolved = AudioHelper.FindMatchingDevice(new[] { btConnectedWithMac }, result[0].SelectorValue);
            Assert.NotNull(resolved, "SelectorValue saved while offline must resolve connected BT device.");
            Assert.Equal(btConnectedWithMac.Id, resolved.Id, "Resolved device must be btConnectedWithMac.");

            // V-A1a guard: Active BT w/ MAC + active non-MAC sharing DisplayName must still return 2 disambiguated active entries
            var activeNonMac = TestDataFactory.Dev(
                "{51010005-0000-0000-0000-000000000005}",
                0x1,
                "Headphones",
                "TOZO-T6",
                "USB",
                @"USB\VID_1234\1");

            List<AudioDeviceInfo> bothActive = AudioHelper.FilterAndDeduplicateDevices(
                new[] { btConnectedWithMac, activeNonMac }, true);
            Assert.Equal(2, bothActive.Count, "Active BT w/ MAC + active non-MAC must remain 2 distinct active entries.");
            Assert.True(bothActive[0].IsActive && bothActive[1].IsActive, "Both active entries must stay Active.");
            Assert.True(bothActive[0].SelectableLabel != bothActive[1].SelectableLabel, "Disambiguated labels must differ.");
            Assert.Equal(btConnectedWithMac.Id, AudioHelper.FindMatchingDevice(bothActive, bothActive[0].SelectorValue).Id, "First disambiguated active entry must round-trip.");
            Assert.Equal(activeNonMac.Id, AudioHelper.FindMatchingDevice(bothActive, bothActive[1].SelectorValue).Id, "Second disambiguated active entry must round-trip.");
        }
    }
}
