using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace SonarAutoSwitch.Tests
{
    public static class Tier2_AudioDeduplicationTests
    {
        public static List<TestCaseEntry> GetTests()
        {
            return new List<TestCaseEntry>
            {
                // FA-01 Boundaries (5)
                new TestCaseEntry("T2-FA01-01", "Build from non-repo working directory via pushd/popd", T2_FA01_01),
                new TestCaseEntry("T2-FA01-02", "C# 5 strict warning level 4 compile check", T2_FA01_02),
                new TestCaseEntry("T2-FA01-03", "Silent CLI flag variants (--silent, -SILENT, /silent)", T2_FA01_03),
                new TestCaseEntry("T2-FA01-04", "Single-instance IPC EventName stability", T2_FA01_04),
                new TestCaseEntry("T2-FA01-05", "CLR target runtime version v4.0.30319 boundary", T2_FA01_05),

                // FA-02 Boundaries (5)
                new TestCaseEntry("T2-FA02-01", "Null, empty, and identical Name/Description DisplayName formatting", T2_FA02_01),
                new TestCaseEntry("T2-FA02-02", "DeviceState bitmask boundary combinations (0x0, 0x1, 0x3, 0x5, 0x9, masked)", T2_FA02_02),
                new TestCaseEntry("T2-FA02-03", "Case/punctuation variants of Sonar and Hands-Free (no false positives)", T2_FA02_03),
                new TestCaseEntry("T2-FA02-04", "Null AudioDeviceInfo passed to Sonar/Hands-Free predicates", T2_FA02_04),
                new TestCaseEntry("T2-FA02-05", "500 synthetic endpoint filter/dedupe performance under 100ms", T2_FA02_05),

                // FA-03 Boundaries (6)
                new TestCaseEntry("T2-FA03-01", "Empty and null raw device list boundary", T2_FA03_01),
                new TestCaseEntry("T2-FA03-02", "All devices inactive, masked, Sonar, or Hands-Free", T2_FA03_02),
                new TestCaseEntry("T2-FA03-03", "Three-way duplicate collapse [NotPresent, Unplugged, Active]", T2_FA03_03),
                new TestCaseEntry("T2-FA03-04", "Three distinct active identical BenQ RL2455 monitors disambiguated", T2_FA03_04),
                new TestCaseEntry("T2-FA03-05", "Double-spaced vs single-spaced adapter Description deduplication", T2_FA03_05),
                new TestCaseEntry("T2-FA03-06", "Ultra-long device Name and Description (>120 chars)", T2_FA03_06),

                // FA-04 Boundaries (6)
                new TestCaseEntry("T2-FA04-01", "Null, empty, and whitespace-only keywords return null", T2_FA04_01),
                new TestCaseEntry("T2-FA04-02", "Double-space driver Description vs single-space user keyword", T2_FA04_02),
                new TestCaseEntry("T2-FA04-03", "GUID extraction from disambiguated SelectorValue / bracketed label", T2_FA04_03),
                new TestCaseEntry("T2-FA04-04", "Hands-Free device excluded even on exact GUID match", T2_FA04_04),
                new TestCaseEntry("T2-FA04-05", "Sonar virtual device excluded even on exact DisplayName match", T2_FA04_05),
                new TestCaseEntry("T2-FA04-06", "Ambiguous generic Headphones vs specific selector matching", T2_FA04_06),

                // FA-05 Boundaries (5)
                new TestCaseEntry("T2-FA05-01", "Malformed, truncated, null, and wrong-typed JSON recovery", T2_FA05_01),
                new TestCaseEntry("T2-FA05-02", "JSON string containing escaped brackets, quotes, commas, colons", T2_FA05_02),
                new TestCaseEntry("T2-FA05-03", "Empty channels: [] vs missing channels key", T2_FA05_03),
                new TestCaseEntry("T2-FA05-04", "SonarClient IsSonarMatching and SwitchChannels invalid/empty inputs", T2_FA05_04),
                new TestCaseEntry("T2-FA05-05", "Unicode and accented characters in JSON config round-trip", T2_FA05_05),

                // FA-06 Boundaries (5)
                new TestCaseEntry("T2-FA06-01", "NotifyIcon.Text 63-character boundary (62, 63, 64, 120 chars)", T2_FA06_01),
                new TestCaseEntry("T2-FA06-02", "Empty, whitespace, watermark, and case-duplicate keyword rejection", T2_FA06_02),
                new TestCaseEntry("T2-FA06-03", "Priority reorder bounds (Up at 0, Down at last, SelectedIndex = -1)", T2_FA06_03),
                new TestCaseEntry("T2-FA06-04", "Empty detected devices list in SettingsForm", T2_FA06_04),
                new TestCaseEntry("T2-FA06-05", "Ampersand (&) inside dynamic device names (UseMnemonic=false / NoPrefix)", T2_FA06_05)
            };
        }

        private static void T2_FA01_01(TestContext ctx)
        {
            string tempWork = ctx.CreateTempDirectory("SonarWorkDir_");
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = string.Format("/c \"pushd \"{0}\" && build.bat && popd\"", ctx.RepoRoot),
                    WorkingDirectory = tempWork,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (Process p = Process.Start(psi))
                {
                    string stdout = p.StandardOutput.ReadToEnd();
                    string stderr = p.StandardError.ReadToEnd();
                    Assert.True(p.WaitForExit(30000), "build.bat timed out.");
                    Assert.Equal(0, p.ExitCode, "Non-repo build failed: " + stdout + " " + stderr);
                }

                Assert.True(File.Exists(Path.Combine(ctx.RepoRoot, "bin", "SonarAutoSwitch.exe")),
                    "bin\\SonarAutoSwitch.exe missing after pushd build.");
            }
            finally
            {
                ctx.SafeDeleteDirectory(tempWork);
            }
        }

        private static void T2_FA01_02(TestContext ctx)
        {
            Assert.NotNull(ctx.CscPath, "csc.exe missing.");
            string tempDir = ctx.CreateTempDirectory("SonarWarn4_");
            try
            {
                string outExe = Path.Combine(tempDir, "Warn4Check.exe");
                string srcGlob = Path.Combine(ctx.RepoRoot, "src", "*.cs");
                string args = string.Format(
                    "/nologo /warn:4 /target:winexe /out:\"{0}\" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:Microsoft.CSharp.dll \"{1}\"",
                    outExe, srcGlob);

                var psi = new ProcessStartInfo
                {
                    FileName = ctx.CscPath,
                    Arguments = args,
                    WorkingDirectory = ctx.RepoRoot,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (Process p = Process.Start(psi))
                {
                    string stdout = p.StandardOutput.ReadToEnd();
                    string stderr = p.StandardError.ReadToEnd();
                    Assert.True(p.WaitForExit(30000), "csc /warn:4 timed out.");
                    Assert.Equal(0, p.ExitCode, "csc /warn:4 failed: " + stdout + " " + stderr);
                }
            }
            finally
            {
                ctx.SafeDeleteDirectory(tempDir);
            }
        }

        private static void T2_FA01_03(TestContext ctx)
        {
            // Verify silent argument parsing contract cleanly without launching a duplicate process
            MethodInfo mSilent = typeof(Program).GetMethod("IsSilentArgument", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (mSilent != null)
            {
                Assert.True((bool)mSilent.Invoke(null, new object[] { new string[] { "--silent" } }), "--silent must trigger silent mode.");
                Assert.True((bool)mSilent.Invoke(null, new object[] { new string[] { "-SILENT" } }), "-SILENT must trigger silent mode.");
                Assert.True((bool)mSilent.Invoke(null, new object[] { new string[] { "/silent" } }), "/silent must trigger silent mode.");
                Assert.False((bool)mSilent.Invoke(null, new object[] { new string[0] }), "Empty args must not trigger silent mode.");
                Assert.False((bool)mSilent.Invoke(null, new object[] { new string[] { "" } }), "Blank arg must not trigger silent mode.");
            }
            else
            {
                // Baseline Program.Main uses args.Length > 0 && args[0].ToLowerInvariant().Contains("silent")
                string progPath = Path.Combine(ctx.RepoRoot, "src", "Program.cs");
                string code = File.ReadAllText(progPath);
                Assert.Contains(code.ToLowerInvariant(), "silent", "Program.cs must handle --silent flag.");
            }
        }

        private static void T2_FA01_04(TestContext ctx)
        {
            Assert.Equal("Local\\SonarAutoSwitch_ShowSettings_Event", Program.EventName,
                "Program.EventName constant changed unexpectedly.");
        }

        private static void T2_FA01_05(TestContext ctx)
        {
            string exePath = Path.Combine(ctx.RepoRoot, "bin", "SonarAutoSwitch.exe");
            Assert.True(File.Exists(exePath), "bin\\SonarAutoSwitch.exe missing.");
            string[] refs;
            string runtimeVer;
            bool hasSta;
            TestSeam.InspectBuiltAssembly(exePath, out refs, out runtimeVer, out hasSta);
            Assert.Equal("v4.0.30319", runtimeVer, "Expected .NET Framework 4.x CLR ImageRuntimeVersion.");
        }

        private static void T2_FA02_01(TestContext ctx)
        {
            var dNull = new AudioDeviceInfo { Name = null, Description = null, InstanceId = null, EnumeratorName = null };
            Assert.NotNull(dNull.DisplayName, "DisplayName must not throw or return null.");
            Assert.False(dNull.DisplayName.EndsWith(" ()", StringComparison.Ordinal), "DisplayName must not end with ' ()'.");

            var dEmptyDesc = new AudioDeviceInfo { Name = "USB Audio", Description = "" };
            Assert.Equal("USB Audio", dEmptyDesc.DisplayName, "Empty Description should yield Name only.");

            var dSame = new AudioDeviceInfo { Name = "HDMI", Description = "HDMI" };
            Assert.Equal("HDMI", dSame.DisplayName, "Identical Name and Description should not repeat 'HDMI (HDMI)'.");
        }

        private static void T2_FA02_02(TestContext ctx)
        {
            int[] excludedStates = new int[] { 0x0, 0x3, 0x5, 0x9, 0x10000001, 0x22000004, 0x32000004 };
            var devices = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{00000001-0000-0000-0000-000000000001}", 0x1, "Headphones", "Valid Active", "USB", @"USB\1"),
                TestDataFactory.Dev("{00000002-0000-0000-0000-000000000002}", 0x8, "Headphones", "Valid Unplugged", "USB", @"USB\2")
            };

            for (int i = 0; i < excludedStates.Length; i++)
            {
                devices.Add(TestDataFactory.Dev(
                    "{0000001" + i + "-0000-0000-0000-00000000001" + i + "}",
                    excludedStates[i],
                    "BadDev" + i,
                    "Vendor" + i,
                    "HDAUDIO",
                    @"HD\BAD" + i));
            }

            List<AudioDeviceInfo> res = AudioHelper.FilterAndDeduplicateDevices(devices, true);
            Assert.Equal(2, res.Count, "Only pure 0x1 and pure 0x8 devices should pass.");
            Assert.True(res[0].IsActive, "First must be 0x1.");
            Assert.True(res[1].IsUnplugged, "Second must be 0x8.");
        }

        private static void T2_FA02_03(TestContext ctx)
        {
            var s1 = TestDataFactory.Dev("{1}", 0x1, "STEELSERIES SONAR - CHAT", "SteelSeries Sonar Virtual Audio Device", "ROOT", @"ROOT\1");
            var s2 = TestDataFactory.Dev("{2}", 0x1, "Custom", "steelseries sonar virtual audio device", "ROOT", @"ROOT\2");
            var h1 = TestDataFactory.Dev("{3}", 0x1, "Headset", "AirPods Pro HandsFree", "USB", @"USB\1");
            var h2 = TestDataFactory.Dev("{4}", 0x1, "Speakers", "BT-123 HF AUDIO", "BTHHFENUM", @"BTHHFENUM\1");
            var h3 = TestDataFactory.Dev("{5}", 0x1, "Speakers", "My Hands-Free Kit", "USB", @"USB\2");
            var valid = TestDataFactory.Dev("{6}", 0x1, "Headphones", "High Fidelity Audio", "USB", @"USB\3");

            Assert.True(AudioHelper.IsSonarVirtualDevice(s1), "Uppercase Sonar must be excluded.");
            Assert.True(AudioHelper.IsSonarVirtualDevice(s2), "Lowercase Sonar description must be excluded.");
            Assert.True(AudioHelper.IsHandsFreeDevice(h1), "HandsFree variant must be excluded.");
            Assert.True(AudioHelper.IsHandsFreeDevice(h2), "HF AUDIO variant must be excluded.");
            Assert.True(AudioHelper.IsHandsFreeDevice(h3), "Hands-Free variant must be excluded.");
            Assert.False(AudioHelper.IsSonarVirtualDevice(valid), "High Fidelity Audio must not match Sonar.");
            Assert.False(AudioHelper.IsHandsFreeDevice(valid), "High Fidelity Audio must not falsely match HF Audio.");
        }

        private static void T2_FA02_04(TestContext ctx)
        {
            Assert.False(AudioHelper.IsSonarVirtualDevice(null), "IsSonarVirtualDevice(null) must return false.");
            Assert.False(AudioHelper.IsHandsFreeDevice(null), "IsHandsFreeDevice(null) must return false.");
        }

        private static void T2_FA02_05(TestContext ctx)
        {
            var raw = new List<AudioDeviceInfo>(500);
            for (int i = 0; i < 500; i++)
            {
                int state = (i % 5 == 0) ? 0x1 : (i % 5 == 1 ? 0x8 : (i % 5 == 2 ? 0x4 : 0x20000004));
                string name = (i % 10 == 0) ? "SteelSeries Sonar - Virtual" : ((i % 7 == 0) ? "Headset" : "Headphones");
                string desc = (i % 7 == 0) ? ("BT-" + (i % 20) + " Hands-Free") : ("Adapter-" + (i % 25));
                raw.Add(TestDataFactory.Dev(
                    string.Format("{{00000000-0000-0000-0000-{0:D12}}}", i),
                    state,
                    name,
                    desc,
                    "USB",
                    @"USB\VID_1234\" + (i % 25)));
            }

            var sw = Stopwatch.StartNew();
            List<AudioDeviceInfo> deduped = AudioHelper.FilterAndDeduplicateDevices(raw, true);
            sw.Stop();

            Assert.GreaterThan(deduped.Count, 0, "Expected surviving devices from 500 synthetic entries.");
            Assert.LessOrEqual(sw.ElapsedMilliseconds, 100, "500-device FilterAndDeduplicateDevices exceeded 100ms.");
        }

        private static void T2_FA03_01(TestContext ctx)
        {
            List<AudioDeviceInfo> fromEmpty = AudioHelper.FilterAndDeduplicateDevices(new List<AudioDeviceInfo>(), true);
            List<AudioDeviceInfo> fromNull = AudioHelper.FilterAndDeduplicateDevices(null, false);
            Assert.NotNull(fromEmpty, "Empty input must return non-null list.");
            Assert.NotNull(fromNull, "Null input must return non-null list.");
            Assert.Equal(0, fromEmpty.Count, "Empty input must yield 0 devices.");
            Assert.Equal(0, fromNull.Count, "Null input must yield 0 devices.");
        }

        private static void T2_FA03_02(TestContext ctx)
        {
            var raw = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{1}", 0x1, "SteelSeries Sonar - Game", "SteelSeries Sonar Virtual Audio Device", "ROOT", @"ROOT\1"),
                TestDataFactory.Dev("{2}", 0x1, "Headset", "TOZO-T6 Hands-Free", "BTHHFENUM", @"BTHHFENUM\1"),
                TestDataFactory.Dev("{3}", 0x4, "Headphones", "TOZO-T6", "BTHENUM", @"BTHENUM\1"),
                TestDataFactory.Dev("{4}", 0x2, "Speakers", "Realtek(R) Audio", "HDAUDIO", @"HDAUDIO\1"),
                TestDataFactory.Dev("{5}", 0x20000004, "Digital Audio (HDMI)", "High Definition Audio Device", "HDAUDIO", @"HDAUDIO\2"),
                TestDataFactory.Dev("{6}", 0x10000001, "SteelSeries Sonar - Aux", "SteelSeries Sonar Virtual Audio Device", "ROOT", @"ROOT\2")
            };

            List<AudioDeviceInfo> res = AudioHelper.FilterAndDeduplicateDevices(raw, true);
            Assert.Equal(0, res.Count, "All noise/ghost/masked items must be filtered to 0.");
        }

        private static void T2_FA03_03(TestContext ctx)
        {
            var raw = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{7712d40c-fc43-4d10-ba3b-4d49425a2020}", 0x4, "BenQ RL2455", "NVIDIA High Definition Audio", "HDAUDIO", @"HDAUDIO\1"),
                TestDataFactory.Dev("{8812d40c-fc43-4d10-ba3b-4d49425a2020}", 0x8, "BenQ RL2455", "NVIDIA High Definition Audio", "HDAUDIO", @"HDAUDIO\1"),
                TestDataFactory.Dev("{5913e21c-bb2e-411d-9464-89159d9e48d2}", 0x1, "BenQ RL2455", "NVIDIA High Definition Audio", "HDAUDIO", @"HDAUDIO\1")
            };

            List<AudioDeviceInfo> res = AudioHelper.FilterAndDeduplicateDevices(raw, true);
            Assert.Equal(1, res.Count, "Three-way duplicate must collapse to 1.");
            Assert.True(res[0].IsActive, "Active instance must win.");
            Assert.Contains(res[0].Id, "5913e21c", "Active GUID must survive.");
        }

        private static void T2_FA03_04(TestContext ctx)
        {
            var raw = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{11111111-1111-1111-1111-111111111111}", 0x1, "BenQ RL2455", "NVIDIA High Definition Audio", "HDAUDIO", @"HDAUDIO\UID1"),
                TestDataFactory.Dev("{22222222-2222-2222-2222-222222222222}", 0x1, "BenQ RL2455", "NVIDIA High Definition Audio", "HDAUDIO", @"HDAUDIO\UID2"),
                TestDataFactory.Dev("{33333333-3333-3333-3333-333333333333}", 0x1, "BenQ RL2455", "NVIDIA High Definition Audio", "HDAUDIO", @"HDAUDIO\UID3")
            };

            List<AudioDeviceInfo> res = AudioHelper.FilterAndDeduplicateDevices(raw, false);
            Assert.Equal(3, res.Count, "Three distinct active identical monitors must all survive.");

            var labels = new HashSet<string>(StringComparer.Ordinal);
            var selectors = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < res.Count; i++)
            {
                Assert.True(labels.Add(res[i].SelectableLabel), "Duplicate SelectableLabel: " + res[i].SelectableLabel);
                Assert.True(selectors.Add(res[i].SelectorValue), "Duplicate SelectorValue: " + res[i].SelectorValue);

                AudioDeviceInfo matched = AudioHelper.FindMatchingDevice(res, res[i].SelectorValue);
                Assert.NotNull(matched, "SelectorValue failed round-trip: " + res[i].SelectorValue);
                Assert.Equal(res[i].Id, matched.Id, "SelectorValue resolved to wrong monitor.");
            }
        }

        private static void T2_FA03_05(TestContext ctx)
        {
            var raw = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{11111111-aaaa-1111-1111-111111111111}", 0x8, "Headphones", "soundcore Q30", "USB", @"USB\1"),
                TestDataFactory.Dev("{22222222-aaaa-2222-2222-222222222222}", 0x1, "Headphones", "soundcore  Q30", "USB", @"USB\2")
            };

            List<AudioDeviceInfo> res = AudioHelper.FilterAndDeduplicateDevices(raw, true);
            Assert.Equal(1, res.Count, "Double-spaced and single-spaced identical DisplayName should collapse preferring Active.");
            Assert.True(res[0].IsActive, "Active entry must survive.");
        }

        private static void T2_FA03_06(TestContext ctx)
        {
            string longDesc = "USB-C Reference Audiophile DAC Amplifier Model X-9000 Pro Studio Edition MK-IV (High Resolution 384kHz Balanced Output)";
            var raw = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{99999999-0000-0000-0000-000000000001}", 0x1, "Headphones", longDesc, "USB", @"USB\DAC")
            };

            List<AudioDeviceInfo> res = AudioHelper.FilterAndDeduplicateDevices(raw, false);
            Assert.Equal(1, res.Count, "Ultra-long device must survive.");
            Assert.False(string.IsNullOrEmpty(res[0].SelectableLabel), "SelectableLabel must not be empty.");
            Assert.False(string.IsNullOrEmpty(res[0].SelectorValue), "SelectorValue must not be empty.");
        }

        private static void T2_FA04_01(TestContext ctx)
        {
            var active = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{1111}", 0x1, "Headphones", "TOZO-T6", "BTHENUM", @"BTHENUM\1")
            };

            Assert.Null(AudioHelper.FindMatchingDevice(active, null), "Null keyword must return null.");
            Assert.Null(AudioHelper.FindMatchingDevice(active, ""), "Empty keyword must return null.");
            Assert.Null(AudioHelper.FindMatchingDevice(active, "   "), "Whitespace keyword must return null.");
            Assert.Null(AudioHelper.FindMatchingDevice(active, "\t\r\n"), "Control whitespace keyword must return null.");
        }

        private static void T2_FA04_02(TestContext ctx)
        {
            var active = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{da85146d-125b-49fc-a25e-37a3ada8f738}", 0x1, "Headphones", "soundcore  Q30", "BTHENUM", @"BTHENUM\1")
            };

            AudioDeviceInfo m1 = AudioHelper.FindMatchingDevice(active, "soundcore Q30");
            AudioDeviceInfo m2 = AudioHelper.FindMatchingDevice(active, "Headphones (soundcore Q30)");
            Assert.NotNull(m1, "Single-space 'soundcore Q30' must match double-space driver description.");
            Assert.NotNull(m2, "Single-space 'Headphones (soundcore Q30)' must match double-space DisplayName.");
            Assert.Equal(m1.Id, m2.Id, "Both normalized keywords should resolve to the same endpoint.");
        }

        private static void T2_FA04_03(TestContext ctx)
        {
            var d1 = TestDataFactory.Dev("{11111111-1111-1111-1111-111111111111}", 0x1, "BenQ RL2455", "NVIDIA High Definition Audio", "HDAUDIO", @"HD\1");
            var d2 = TestDataFactory.Dev("{22222222-2222-2222-2222-222222222222}", 0x1, "BenQ RL2455", "NVIDIA High Definition Audio", "HDAUDIO", @"HD\2");

            var deduped = AudioHelper.FilterAndDeduplicateDevices(new[] { d1, d2 }, false);
            AudioDeviceInfo matchSel = AudioHelper.FindMatchingDevice(deduped, deduped[1].SelectorValue);
            AudioDeviceInfo matchBrk = AudioHelper.FindMatchingDevice(deduped, "BenQ RL2455 [{22222222-2222-2222-2222-222222222222}]");

            Assert.NotNull(matchSel, "SelectorValue for 2nd monitor must match.");
            Assert.Equal(d2.Id, matchSel.Id, "SelectorValue must match 2nd monitor specifically.");
            Assert.NotNull(matchBrk, "Bracketed GUID label must match 2nd monitor.");
            Assert.Equal(d2.Id, matchBrk.Id, "Bracketed GUID must match 2nd monitor specifically.");
        }

        private static void T2_FA04_04(TestContext ctx)
        {
            var hf = TestDataFactory.Dev("{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}", 0x1, "Headset", "TOZO-T6 Hands-Free", "BTHHFENUM", @"BTHHFENUM\1");
            Assert.Null(AudioHelper.FindMatchingDevice(new[] { hf }, hf.Id),
                "Hands-Free device must NEVER match even by exact GUID Id.");
        }

        private static void T2_FA04_05(TestContext ctx)
        {
            var sonar = TestDataFactory.Dev("{9dc8b219-e660-48e5-b322-2e95bf8fdb7b}", 0x1, "SteelSeries Sonar - Gaming", "SteelSeries Sonar Virtual Audio Device", "ROOT", @"ROOT\MEDIA\0000");
            Assert.Null(AudioHelper.FindMatchingDevice(new[] { sonar }, "SteelSeries Sonar - Gaming"),
                "Sonar virtual device must NEVER match even by exact Name.");
            Assert.Null(AudioHelper.FindMatchingDevice(new[] { sonar }, sonar.DisplayName),
                "Sonar virtual device must NEVER match even by exact DisplayName.");
        }

        private static void T2_FA04_06(TestContext ctx)
        {
            var tozo = TestDataFactory.Dev("{11111111-0000-0000-0000-000000000001}", 0x1, "Headphones", "TOZO-T6", "BTHENUM", @"BTHENUM\1");
            var q30 = TestDataFactory.Dev("{22222222-0000-0000-0000-000000000002}", 0x1, "Headphones", "soundcore  Q30", "BTHENUM", @"BTHENUM\2");
            var list = new[] { tozo, q30 };

            AudioDeviceInfo generic = AudioHelper.FindMatchingDevice(list, "Headphones");
            Assert.NotNull(generic, "Generic legacy 'Headphones' should still match a valid active physical device.");
            Assert.False(AudioHelper.IsSonarVirtualDevice(generic) || AudioHelper.IsHandsFreeDevice(generic), "Fallback must never pick noise device.");

            AudioDeviceInfo specific = AudioHelper.FindMatchingDevice(list, "Headphones (soundcore  Q30)");
            Assert.NotNull(specific, "Specific DisplayName must match.");
            Assert.Equal(q30.Id, specific.Id, "Specific DisplayName must deterministically choose soundcore Q30.");
        }

        private static void T2_FA05_01(TestContext ctx)
        {
            string[] badJsons = new string[]
            {
                "",
                "   ",
                "{broken json",
                "{\"priorityDevices\": [\"unclosed",
                "null",
                "{\"showNotifications\": \"not_a_bool\", \"priorityDevices\": 123}"
            };

            for (int i = 0; i < badJsons.Length; i++)
            {
                AppConfig cfg = AppConfig.LoadFromJson(badJsons[i]);
                Assert.NotNull(cfg, "LoadFromJson returned null for bad JSON index " + i);
                Assert.NotNull(cfg.PriorityDevices, "PriorityDevices must not be null on recovery.");
                Assert.NotNull(cfg.Channels, "Channels must not be null on recovery.");
            }
        }

        private static void T2_FA05_02(TestContext ctx)
        {
            var cfg = new AppConfig
            {
                PriorityDevices = new List<string> { "Dev [1] : \"A,B\"", "Path\\C:\\Audio" },
                DefaultDevice = "Speakers {Main}, [USB]"
            };

            AppConfig parsed = AppConfig.LoadFromJson(cfg.ToJson());
            Assert.Equal(2, parsed.PriorityDevices.Count, "PriorityDevices count broken by brackets/quotes.");
            Assert.Equal("Dev [1] : \"A,B\"", parsed.PriorityDevices[0], "Brackets/quotes/comma corrupted in PriorityDevices[0].");
            Assert.Equal("Path\\C:\\Audio", parsed.PriorityDevices[1], "Backslashes corrupted in PriorityDevices[1].");
            Assert.Equal("Speakers {Main}, [USB]", parsed.DefaultDevice, "Braces/brackets corrupted in DefaultDevice.");
        }

        private static void T2_FA05_03(TestContext ctx)
        {
            AppConfig missingChannels = AppConfig.LoadFromJson("{}");
            Assert.Equal(4, missingChannels.Channels.Count, "Missing channels should default to 4 channels.");

            AppConfig emptyChannels = AppConfig.LoadFromJson("{\"channels\": []}");
            Assert.NotNull(emptyChannels.Channels, "Explicit empty channels must not be null.");
            Assert.Equal(0, emptyChannels.Channels.Count, "Explicit channels: [] should parse as 0 channels.");
        }

        private static void T2_FA05_04(TestContext ctx)
        {
            Assert.False(SonarClient.IsSonarMatching(-1, "id", new List<string>()), "IsSonarMatching(-1) must return false.");
            Assert.False(SonarClient.IsSonarMatching(0, null, null), "IsSonarMatching(0, null, null) must return false.");
            Assert.False(SonarClient.SwitchChannels(-1, "id", "name", new List<string>(), false), "SwitchChannels(-1) must return false.");
            Assert.False(SonarClient.IsSonarMatchingJson("", "id", new List<string> { "game" }), "Empty JSON must return false.");
        }

        private static void T2_FA05_05(TestContext ctx)
        {
            var cfg = new AppConfig
            {
                PriorityDevices = new List<string> { "Caf\u00e9 Speakers (USB)", "Audio-Technica ATH-M50xBT2 \u2014 Studio" },
                DefaultDevice = "Headphones (Audio-Technica ATH-M50xBT2)"
            };

            AppConfig parsed = AppConfig.LoadFromJson(cfg.ToJson());
            Assert.Equal("Caf\u00e9 Speakers (USB)", parsed.PriorityDevices[0], "Accented Unicode failed JSON round-trip.");
            Assert.Equal("Audio-Technica ATH-M50xBT2 \u2014 Studio", parsed.PriorityDevices[1], "Em-dash Unicode failed JSON round-trip.");
            Assert.Equal("Headphones (Audio-Technica ATH-M50xBT2)", parsed.DefaultDevice, "DefaultDevice mismatch.");
        }

        private static void T2_FA06_01(TestContext ctx)
        {
            string[] names = new string[]
            {
                new string('A', 40),
                new string('B', 45),
                new string('C', 64),
                new string('D', 120)
            };

            using (var ni = new NotifyIcon())
            {
                for (int i = 0; i < names.Length; i++)
                {
                    string formatted = TestSeam.FormatTrayTooltipForTesting(true, 49853, names[i]);
                    Assert.NotNull(formatted, "SonarAppContext.FormatTrayTooltip(...) test seam missing.");
                    Assert.LessOrEqual(formatted.Length, 63, "Tooltip length exceeded 63 chars: " + formatted.Length);
                    Assert.GreaterThan(formatted.Length, 0, "Tooltip cannot be empty.");
                    ni.Text = formatted; // Real WinForms NotifyIcon throws ArgumentException if > 63 chars
                    Assert.Equal(formatted, ni.Text, "NotifyIcon.Text assignment mismatch.");
                }
            }
        }

        private static void T2_FA06_02(TestContext ctx)
        {
            var cfg = new AppConfig { PriorityDevices = new List<string> { "TOZO-T6" }, DefaultDevice = "" };
            using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
            {
                TestSeam.RequireM2FormSeams(form);
                TestSeam.SetSonarStatusForTesting(form, false, -1, null);
                form.Show();
                Application.DoEvents();

                var list = TestSeam.FindControl<ListBox>(form, "listPriorities", "_listPriorities");
                var txt = TestSeam.FindControl<TextBox>(form, "txtCustomKeyword", "_txtCustomKeyword");
                var btnAddKw = TestSeam.FindControl<Button>(form, "btnAddKeyword", null);

                // Clicking Add on untouched initial state (cue banner / placeholder) must not add an item
                TestSeam.ClickButton(btnAddKw);
                Assert.Equal(1, list.Items.Count, "Untouched initial keyword field / cue banner should not add an item.");

                txt.Text = "";
                TestSeam.ClickButton(btnAddKw);
                Assert.Equal(1, list.Items.Count, "Empty keyword should be rejected.");

                txt.Text = "   \t  ";
                TestSeam.ClickButton(btnAddKw);
                Assert.Equal(1, list.Items.Count, "Whitespace keyword should be rejected.");

                txt.Text = "tozo-t6";
                TestSeam.ClickButton(btnAddKw);
                Assert.Equal(1, list.Items.Count, "Case-insensitive duplicate keyword should be rejected.");

                txt.Text = "  Sony  ";
                TestSeam.ClickButton(btnAddKw);
                Assert.Equal(2, list.Items.Count, "Trimmed valid keyword should be added.");
                Assert.Equal("Sony", list.Items[1].ToString(), "Added keyword should be trimmed.");
                Assert.Equal("", txt.Text, "Keyword textbox should clear after adding valid keyword.");
            }
        }

        private static void T2_FA06_03(TestContext ctx)
        {
            var cfg = new AppConfig { PriorityDevices = new List<string> { "First", "Second" }, DefaultDevice = "" };
            using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
            {
                TestSeam.RequireM2FormSeams(form);
                var list = TestSeam.FindControl<ListBox>(form, "listPriorities", "_listPriorities");
                Button btnUp = TestSeam.FindButtonContaining(form, "Up");
                Button btnDown = TestSeam.FindButtonContaining(form, "Down");
                Button btnDelete = TestSeam.FindButtonContaining(form, "Delete");
                if (btnDelete == null) btnDelete = TestSeam.FindButtonContaining(form, "Remove");

                list.SelectedIndex = 0;
                TestSeam.ClickButton(btnUp);
                Assert.Equal("First", list.Items[0].ToString(), "Up at index 0 should keep order.");

                list.SelectedIndex = 1;
                TestSeam.ClickButton(btnDown);
                Assert.Equal("Second", list.Items[1].ToString(), "Down at last index should keep order.");

                list.SelectedIndex = -1;
                TestSeam.ClickButton(btnUp);
                TestSeam.ClickButton(btnDown);
                TestSeam.ClickButton(btnDelete);
                Assert.Equal(2, list.Items.Count, "No-selection actions must be safe no-ops.");
            }
        }

        private static void T2_FA06_04(TestContext ctx)
        {
            var cfg = new AppConfig { PriorityDevices = new List<string>(), DefaultDevice = "" };
            using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
            {
                TestSeam.RequireM2FormSeams(form);
                TestSeam.SetDevicesForTesting(form, new List<AudioDeviceInfo>());
                TestSeam.SetSonarStatusForTesting(form, false, -1, null);

                var combo = TestSeam.FindControl<ComboBox>(form, "comboActiveDevices", "_comboActiveDevices");
                var btnAdd = TestSeam.FindControl<Button>(form, "btnAddDetected", null);
                var list = TestSeam.FindControl<ListBox>(form, "listPriorities", "_listPriorities");

                TestSeam.ClickButton(btnAdd);
                Assert.Equal(0, list.Items.Count, "Clicking Add Detected on empty device list must be a safe no-op.");

                using (Bitmap bmp = TestSeam.RenderFormToBitmap(form))
                {
                    UiAuditHelper.AuditSettingsForm(form, bmp, false, "T2-FA06-04");
                }
            }
        }

        private static void T2_FA06_05(TestContext ctx)
        {
            var devices = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{eeeeeeee-1111-1111-1111-111111111111}", 0x1, "Speakers", "Bang & Olufsen Audio", "HDAUDIO", @"HD\BO1")
            };
            var deduped = AudioHelper.FilterAndDeduplicateDevices(devices, true);
            var cfg = new AppConfig
            {
                PriorityDevices = new List<string> { "Speakers (Bang & Olufsen Audio)" },
                DefaultDevice = "Speakers (Bang & Olufsen Audio)"
            };

            using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
            {
                TestSeam.RequireM2FormSeams(form);
                TestSeam.SetDevicesForTesting(form, deduped);
                TestSeam.SetSonarStatusForTesting(form, true, 49853, "Speakers (Bang & Olufsen Audio)");

                using (Bitmap bmp = TestSeam.RenderFormToBitmap(form))
                {
                    UiAuditHelper.AuditSettingsForm(form, bmp, false, "T2-FA06-05");
                }
            }

            using (ContextMenuStrip menu = TestSeam.CreateTrayMenuForTesting(true, 49853, "Speakers (Bang & Olufsen Audio)"))
            {
                Assert.NotNull(menu, "SonarAppContext.CreateTrayMenu() test seam missing.");
                using (Bitmap bmp = TestSeam.RenderMenuToBitmap(menu))
                {
                    UiAuditHelper.AuditTrayMenu(menu, bmp, "T2-FA06-05-Tray");
                }
            }
        }

    }
}
