using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace SonarAutoSwitch.Tests
{
    public static class Tier1_BuildAndSmokeTests
    {
        public static List<TestCaseEntry> GetTests()
        {
            return new List<TestCaseEntry>
            {
                // FA-01: Build & Zero-Dependency Runtime
                new TestCaseEntry("T1-FA01-01", "build.bat clean exit and output binary", T1_FA01_01),
                new TestCaseEntry("T1-FA01-02", "Zero external assembly dependencies via ReflectionOnlyLoadFrom", T1_FA01_02),
                new TestCaseEntry("T1-FA01-03", "Strict C# 5 compiler compliance into temp directory", T1_FA01_03),
                new TestCaseEntry("T1-FA01-04", "Entry point STAThread attribute and embedded PE icon check", T1_FA01_04),
                new TestCaseEntry("T1-FA01-05", "Clean bin directory post-build", T1_FA01_05),
                new TestCaseEntry("T1-FA01-06", "Test runner CLI contract and tier dispatch", T1_FA01_06),

                // FA-02: MMDevices Enumeration & Noise Exclusion
                new TestCaseEntry("T1-FA02-01", "DeviceState bitmask flag parsing", T1_FA02_01),
                new TestCaseEntry("T1-FA02-02", "DisplayName formatting Name (Description)", T1_FA02_02),
                new TestCaseEntry("T1-FA02-03", "SteelSeries Sonar virtual exclusion by Name and Description", T1_FA02_03),
                new TestCaseEntry("T1-FA02-04", "SteelSeries Sonar virtual exclusion by VEN_SSGG InstanceId", T1_FA02_04),
                new TestCaseEntry("T1-FA02-05", "Hands-Free telephony exclusion (Hands-Free, HandsFree, HF Audio)", T1_FA02_05),
                new TestCaseEntry("T1-FA02-06", "Live registry read smoke check (read-only)", T1_FA02_06),

                // FA-03: Filtering, Deduplication & Disambiguation
                new TestCaseEntry("T1-FA03-01", "Active-only mode excludes Unplugged, NotPresent, Disabled, Masked", T1_FA03_01),
                new TestCaseEntry("T1-FA03-02", "Include-unplugged mode retains paired devices and drops ghosts", T1_FA03_02),
                new TestCaseEntry("T1-FA03-03", "Duplicate physical device collapse prefers Active over Unplugged", T1_FA03_03),
                new TestCaseEntry("T1-FA03-04", "Bluetooth MAC deduplication across stale and valid endpoints", T1_FA03_04),
                new TestCaseEntry("T1-FA03-05", "Distinct active devices with same DisplayName are disambiguated", T1_FA03_05),
                new TestCaseEntry("T1-FA03-06", "SelectableLabel tags Active vs Offline/Unplugged deterministically", T1_FA03_06),

                // FA-04: Selector Matching & Legacy Compatibility
                new TestCaseEntry("T1-FA04-01", "Legacy partial keyword TOZO matches stereo endpoint", T1_FA04_01),
                new TestCaseEntry("T1-FA04-02", "Legacy full DisplayName Headphones (soundcore  Q30) matches", T1_FA04_02),
                new TestCaseEntry("T1-FA04-03", "Exact Id / GUID match precedence across identical monitors", T1_FA04_03),
                new TestCaseEntry("T1-FA04-04", "Exact DisplayName precedence over partial substring", T1_FA04_04),
                new TestCaseEntry("T1-FA04-05", "Case-insensitive exact Description match", T1_FA04_05),
                new TestCaseEntry("T1-FA04-06", "SelectorValue round-trip guarantee", T1_FA04_06),

                // FA-05: Config Persistence & SonarClient Resilience
                new TestCaseEntry("T1-FA05-01", "Standard AppConfig JSON round-trip", T1_FA05_01),
                new TestCaseEntry("T1-FA05-02", "Explicit empty priorityDevices: [] preserved without TOZO fallback", T1_FA05_02),
                new TestCaseEntry("T1-FA05-03", "Missing priorityDevices key defaults to [TOZO]", T1_FA05_03),
                new TestCaseEntry("T1-FA05-04", "JSON escaping and unescaping round-trip", T1_FA05_04),
                new TestCaseEntry("T1-FA05-05", "SonarClient closed port resilience without exceptions", T1_FA05_05),
                new TestCaseEntry("T1-FA05-06", "SonarClient GetSonarPort and status snapshot thread-safety", T1_FA05_06),

                // FA-06: UI Data Integrity, Chrome, Tray & Visual Quality
                new TestCaseEntry("T1-FA06-01", "AddSelectedDetected preserves unambiguous selector (no paren strip)", T1_FA06_01),
                new TestCaseEntry("T1-FA06-02", "Priority list add custom keyword, Up/Down reorder, and Delete", T1_FA06_02),
                new TestCaseEntry("T1-FA06-03", "Clean English public-release copy (zero Arabic/emojis, UseMnemonic=false)", T1_FA06_03),
                new TestCaseEntry("T1-FA06-04", "Offscreen SettingsForm layout and geometry audit", T1_FA06_04),
                new TestCaseEntry("T1-FA06-05", "Owner-drawn dark ComboBox and ListBox verification", T1_FA06_05),
                new TestCaseEntry("T1-FA06-06", "Dark ContextMenuStrip tray menu rendering and PNG capture", T1_FA06_06)
            };
        }

        private static void T1_FA01_01(TestContext ctx)
        {
            string buildBat = Path.Combine(ctx.RepoRoot, "build.bat");
            Assert.True(File.Exists(buildBat), "build.bat missing at " + buildBat);

            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c build.bat",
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
                Assert.True(p.WaitForExit(30000), "build.bat timed out.");
                Assert.Equal(0, p.ExitCode, "build.bat failed. stderr: " + stderr + " stdout: " + stdout);
                Assert.Contains(stdout, "[SUCCESS]", "build.bat output missing [SUCCESS]");
            }

            string exePath = Path.Combine(ctx.RepoRoot, "bin", "SonarAutoSwitch.exe");
            Assert.True(File.Exists(exePath), "bin\\SonarAutoSwitch.exe missing after build.bat");
            var info = new FileInfo(exePath);
            Assert.GreaterThan(info.Length, 10240, "bin\\SonarAutoSwitch.exe unexpectedly small.");
        }

        private static void T1_FA01_02(TestContext ctx)
        {
            string exePath = Path.Combine(ctx.RepoRoot, "bin", "SonarAutoSwitch.exe");
            Assert.True(File.Exists(exePath), "bin\\SonarAutoSwitch.exe missing.");

            string[] refs;
            string runtimeVer;
            bool hasSta;
            TestSeam.InspectBuiltAssembly(exePath, out refs, out runtimeVer, out hasSta);
            var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "mscorlib",
                "System",
                "System.Core",
                "System.Drawing",
                "System.Windows.Forms",
                "Microsoft.CSharp"
            };

            Assert.GreaterThan(refs.Length, 0, "Expected referenced assemblies.");
            for (int i = 0; i < refs.Length; i++)
            {
                Assert.True(allowed.Contains(refs[i]),
                    "Disallowed external assembly reference detected: " + refs[i]);
            }
        }

        private static void T1_FA01_03(TestContext ctx)
        {
            Assert.NotNull(ctx.CscPath, "csc.exe not found on host.");
            string tempDir = ctx.CreateTempDirectory("SonarCscT1_");
            try
            {
                string outExe = Path.Combine(tempDir, "SonarCheck.exe");
                string srcGlob = Path.Combine(ctx.RepoRoot, "src", "*.cs");
                string args = string.Format(
                    "/nologo /target:winexe /out:\"{0}\" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:Microsoft.CSharp.dll \"{1}\"",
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
                    Assert.True(p.WaitForExit(30000), "csc.exe timed out.");
                    Assert.Equal(0, p.ExitCode, "C# 5 compilation failed: " + stdout + " " + stderr);
                }

                Assert.True(File.Exists(outExe), "Temp C# 5 compiled binary not produced.");
            }
            finally
            {
                ctx.SafeDeleteDirectory(tempDir);
            }
        }

        private static void T1_FA01_04(TestContext ctx)
        {
            string exePath = Path.Combine(ctx.RepoRoot, "bin", "SonarAutoSwitch.exe");
            Assert.True(File.Exists(exePath), "bin\\SonarAutoSwitch.exe missing.");

            string[] refs;
            string runtimeVer;
            bool hasSta;
            TestSeam.InspectBuiltAssembly(exePath, out refs, out runtimeVer, out hasSta);
            Assert.True(hasSta, "EntryPoint must carry [STAThread].");

            using (Icon extracted = Icon.ExtractAssociatedIcon(exePath))
            {
                Assert.NotNull(extracted, "bin\\SonarAutoSwitch.exe should contain an embedded application icon.");
            }
        }

        private static void T1_FA01_05(TestContext ctx)
        {
            string binDir = Path.Combine(ctx.RepoRoot, "bin");
            Assert.True(Directory.Exists(binDir), "bin directory missing.");
            string[] files = Directory.GetFiles(binDir);
            Assert.Equal(1, files.Length, "bin\\ must contain only SonarAutoSwitch.exe.");
            Assert.Equal("SonarAutoSwitch.exe", Path.GetFileName(files[0]), "Unexpected file in bin\\.");
        }

        private static void T1_FA01_06(TestContext ctx)
        {
            string batPath = Path.Combine(ctx.RepoRoot, "tests", "run_tests.bat");
            Assert.True(File.Exists(batPath), "tests\\run_tests.bat must exist.");

            Assert.Equal("all", TestRunner.ParseTierArg(null), "Null tier arg should default to all.");
            Assert.Equal("all", TestRunner.ParseTierArg("ALL"), "ALL tier arg should parse.");
            Assert.Equal("1", TestRunner.ParseTierArg("1"), "1 tier arg should parse.");
            Assert.Equal("1", TestRunner.ParseTierArg("tier1"), "tier1 arg should parse.");
            Assert.Equal("2", TestRunner.ParseTierArg("tier2"), "tier2 arg should parse.");
            Assert.Equal("3", TestRunner.ParseTierArg("3"), "3 tier arg should parse.");
            Assert.Equal("4", TestRunner.ParseTierArg("TIER4"), "TIER4 arg should parse.");
            Assert.Null(TestRunner.ParseTierArg("tier99"), "Unknown tier arg should return null.");

            string defaultShots = TestRunner.ResolveScreenshotDir(null);
            Assert.Contains(defaultShots, "SonarAutoSwitch_Screenshots", "Default screenshot path mismatch.");
            Assert.Equal(@"C:\Custom\Shots", TestRunner.ResolveScreenshotDir("C:\\Custom\\Shots"), "Explicit screenshot path should be preserved.");
        }

        private static void T1_FA02_01(TestContext ctx)
        {
            var dActive = new AudioDeviceInfo { DeviceState = 0x1 };
            Assert.True(dActive.IsActive, "0x1 should be IsActive.");
            Assert.False(dActive.IsDisabled, "0x1 not disabled.");
            Assert.False(dActive.IsNotPresent, "0x1 not NotPresent.");
            Assert.False(dActive.IsUnplugged, "0x1 not Unplugged.");
            Assert.False(dActive.IsMasked, "0x1 not Masked.");

            var dDisabled = new AudioDeviceInfo { DeviceState = 0x2 };
            Assert.True(dDisabled.IsDisabled, "0x2 should be IsDisabled.");
            Assert.False(dDisabled.IsActive, "0x2 not active.");

            var dNotPresent = new AudioDeviceInfo { DeviceState = 0x4 };
            Assert.True(dNotPresent.IsNotPresent, "0x4 should be IsNotPresent.");

            var dUnplugged = new AudioDeviceInfo { DeviceState = 0x8 };
            Assert.True(dUnplugged.IsUnplugged, "0x8 should be IsUnplugged.");

            var dMasked = new AudioDeviceInfo { DeviceState = 0x10000001 };
            Assert.True(dMasked.IsMasked, "0x10000001 should be IsMasked.");
            Assert.False(dMasked.IsActive, "0x10000001 must not report IsActive=true.");
        }

        private static void T1_FA02_02(TestContext ctx)
        {
            var dev = new AudioDeviceInfo { Name = "Headphones", Description = "TOZO-T6" };
            Assert.Equal("Headphones (TOZO-T6)", dev.DisplayName, "DisplayName should format as Name (Description).");
        }

        private static void T1_FA02_03(TestContext ctx)
        {
            string[] channels = new string[] { "Chat", "Media", "Stream", "Microphone", "Gaming", "Aux" };
            var list = new List<AudioDeviceInfo>();
            for (int i = 0; i < channels.Length; i++)
            {
                var d = TestDataFactory.Dev(
                    "{11111111-1111-1111-1111-11111111111" + i + "}",
                    0x1,
                    "SteelSeries Sonar - " + channels[i],
                    "SteelSeries Sonar Virtual Audio Device",
                    "ROOT",
                    @"{1}.ROOT\MEDIA\0000");
                Assert.True(AudioHelper.IsSonarVirtualDevice(d), "Sonar channel " + channels[i] + " must be detected.");
                list.Add(d);
            }

            List<AudioDeviceInfo> filtered = AudioHelper.FilterAndDeduplicateDevices(list, true);
            Assert.Equal(0, filtered.Count, "All 6 Sonar virtual endpoints must be excluded.");
        }

        private static void T1_FA02_04(TestContext ctx)
        {
            var d = TestDataFactory.Dev(
                "{22222222-2222-2222-2222-222222222222}",
                0x1,
                "Speakers",
                "Virtual Audio",
                "SWD",
                @"SWD\MMDEVAPI\{0.0.0.00000000}.VEN_SSGG&DEV_0001");
            Assert.True(AudioHelper.IsSonarVirtualDevice(d), "VEN_SSGG InstanceId must trigger IsSonarVirtualDevice.");
            Assert.Equal(0, AudioHelper.FilterAndDeduplicateDevices(new[] { d }, true).Count, "VEN_SSGG device must be filtered out.");
            Assert.Null(AudioHelper.FindMatchingDevice(new[] { d }, "Speakers"), "VEN_SSGG device must never match.");
        }

        private static void T1_FA02_05(TestContext ctx)
        {
            var list = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{00000001-0000-0000-0000-000000000001}", 0x1, "Headset", "TOZO-T6 Hands-Free", "BTHHFENUM", @"{1}.BTHHFENUM\BTHHFPAUDIO\1"),
                TestDataFactory.Dev("{00000002-0000-0000-0000-000000000002}", 0x1, "Headset", "soundcore  Q30 Hands-Free", "BTHHFENUM", @"{1}.BTHHFENUM\BTHHFPAUDIO\2"),
                TestDataFactory.Dev("{00000003-0000-0000-0000-000000000003}", 0x1, "Speakers", "2saleh1 Hands-Free HF Audio", "BTHHFENUM", @"{1}.BTHHFENUM\BTHHFPAUDIO\3"),
                TestDataFactory.Dev("{00000004-0000-0000-0000-000000000004}", 0x1, "Speakers", "HandsFree Device", "USB", @"{1}.USB\VID_0001")
            };

            for (int i = 0; i < list.Count; i++)
            {
                Assert.True(AudioHelper.IsHandsFreeDevice(list[i]), "Expected Hands-Free detection for: " + list[i].DisplayName);
            }

            Assert.Equal(0, AudioHelper.FilterAndDeduplicateDevices(list, true).Count, "Hands-Free endpoints must be excluded.");
            Assert.Null(AudioHelper.FindMatchingDevice(list, "TOZO"), "Hands-Free endpoint must never match keyword TOZO.");
        }

        private static void T1_FA02_06(TestContext ctx)
        {
            List<AudioDeviceInfo> all = AudioHelper.GetAllRenderDevices();
            List<AudioDeviceInfo> active = AudioHelper.GetActiveRenderDevices();
            List<AudioDeviceInfo> selectable = AudioHelper.GetSelectableRenderDevices(false);

            Assert.NotNull(all, "GetAllRenderDevices returned null.");
            Assert.NotNull(active, "GetActiveRenderDevices returned null.");
            Assert.NotNull(selectable, "GetSelectableRenderDevices returned null.");

            for (int i = 0; i < active.Count; i++)
            {
                AudioDeviceInfo d = active[i];
                Assert.True(d.IsActive, "GetActiveRenderDevices returned non-active device: " + d.DisplayName);
                Assert.False(AudioHelper.IsSonarVirtualDevice(d), "Sonar device leaked in GetActiveRenderDevices: " + d.DisplayName);
                Assert.False(AudioHelper.IsHandsFreeDevice(d), "Hands-Free device leaked in GetActiveRenderDevices: " + d.DisplayName);
            }

            for (int i = 0; i < selectable.Count; i++)
            {
                AudioDeviceInfo d = selectable[i];
                Assert.True(d.IsActive, "GetSelectableRenderDevices(false) returned non-active: " + d.DisplayName);
                Assert.False(AudioHelper.IsSonarVirtualDevice(d), "Sonar leaked in GetSelectableRenderDevices.");
                Assert.False(AudioHelper.IsHandsFreeDevice(d), "Hands-Free leaked in GetSelectableRenderDevices.");
                Assert.False(d.IsNotPresent || d.IsDisabled || d.IsMasked, "Ghost/masked leaked in GetSelectableRenderDevices.");
            }
        }

        private static void T1_FA03_01(TestContext ctx)
        {
            var inputs = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{a0000001-0000-0000-0000-000000000001}", 0x1, "Headset Earphone", "HyperX Virtual Surround Sound", "USB", "USB\\1"),
                TestDataFactory.Dev("{a0000002-0000-0000-0000-000000000002}", 0x8, "Headphones", "TOZO-T6", "BTHENUM", "BTHENUM\\2"),
                TestDataFactory.Dev("{a0000003-0000-0000-0000-000000000003}", 0x4, "Speakers", "Echo-287", "BTHENUM", "BTHENUM\\3"),
                TestDataFactory.Dev("{a0000004-0000-0000-0000-000000000004}", 0x2, "Speakers", "Realtek(R) Audio", "HDAUDIO", "HDAUDIO\\4"),
                TestDataFactory.Dev("{a0000005-0000-0000-0000-000000000005}", 0x20000004, "Digital Audio (HDMI)", "High Definition Audio Device", "HDAUDIO", "HDAUDIO\\5")
            };

            List<AudioDeviceInfo> res = AudioHelper.FilterAndDeduplicateDevices(inputs, false);
            Assert.Equal(1, res.Count, "Active-only mode must return exactly 1 active physical device.");
            Assert.True(res[0].IsActive, "Surviving device must be Active.");
            Assert.Contains(res[0].Id, "a0000001", "Surviving device must be HyperX.");
        }

        private static void T1_FA03_02(TestContext ctx)
        {
            var inputs = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{b0000001-0000-0000-0000-000000000001}", 0x1, "Headset Earphone", "HyperX Virtual Surround Sound", "USB", "USB\\1"),
                TestDataFactory.Dev("{b0000002-0000-0000-0000-000000000002}", 0x8, "Headphones", "TOZO-T6", "BTHENUM", "BTHENUM\\2"),
                TestDataFactory.Dev("{b0000003-0000-0000-0000-000000000003}", 0x4, "Speakers", "Echo-287", "BTHENUM", "BTHENUM\\3"),
                TestDataFactory.Dev("{b0000004-0000-0000-0000-000000000004}", 0x2, "Speakers", "Realtek(R) Audio", "HDAUDIO", "HDAUDIO\\4"),
                TestDataFactory.Dev("{b0000005-0000-0000-0000-000000000005}", 0x20000004, "Digital Audio (HDMI)", "High Definition Audio Device", "HDAUDIO", "HDAUDIO\\5")
            };

            List<AudioDeviceInfo> res = AudioHelper.FilterAndDeduplicateDevices(inputs, true);
            Assert.Equal(2, res.Count, "Include-unplugged mode must retain Active + Unplugged only.");
            Assert.True(res[0].IsActive, "First entry should be Active.");
            Assert.True(res[1].IsUnplugged, "Second entry should be Unplugged.");
        }

        private static void T1_FA03_03(TestContext ctx)
        {
            var inputs = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{d95af21f-28f5-45f9-93fb-708fa4919e57}", 0x8, "KG241Q S", "NVIDIA High Definition Audio", "HDAUDIO", @"{1}.HDAUDIO\FUNC_01&VEN_10DE&DEV_009F\1"),
                TestDataFactory.Dev("{c80657aa-2f74-4cf9-af90-59a07f398d81}", 0x1, "KG241Q S", "NVIDIA High Definition Audio", "HDAUDIO", @"{1}.HDAUDIO\FUNC_01&VEN_10DE&DEV_009F\1")
            };

            List<AudioDeviceInfo> res = AudioHelper.FilterAndDeduplicateDevices(inputs, true);
            Assert.Equal(1, res.Count, "Duplicate KG241Q S should collapse to 1 entry.");
            Assert.True(res[0].IsActive, "Active instance must win over Unplugged.");
            Assert.Contains(res[0].Id, "c80657aa", "Active GUID must survive.");
        }

        private static void T1_FA03_04(TestContext ctx)
        {
            string macInstLocal = @"BTHENUM\{0000110b-0000-1000-8000-00805f9b34fb}_LOCALMFG&005D\7&1234&0&AABBCCDDEEFF_C00000000";
            string macInstVid = @"BTHENUM\{0000110b-0000-1000-8000-00805f9b34fb}_VID&00010094_PID&0123\7&1234&0&AABBCCDDEEFF_C00000000";

            var inputs = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{11111111-1111-1111-1111-111111111111}", 0x4, "Headphones", "TOZO-T6", "BTHENUM", macInstLocal),
                TestDataFactory.Dev("{22222222-2222-2222-2222-222222222222}", 0x8, "Headphones", "TOZO-T6", "BTHENUM", macInstVid),
                TestDataFactory.Dev("{33333333-3333-3333-3333-333333333333}", 0x8, "Headphones", "TOZO-T6", "BTHENUM", macInstLocal)
            };

            List<AudioDeviceInfo> res = AudioHelper.FilterAndDeduplicateDevices(inputs, true);
            Assert.Equal(1, res.Count, "BT endpoints sharing MAC must collapse to 1.");
            Assert.True(res[0].IsUnplugged, "Unplugged valid BT endpoint must survive over NotPresent.");
        }

        private static void T1_FA03_05(TestContext ctx)
        {
            var inputs = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{11111111-aaaa-bbbb-cccc-111111111111}", 0x1, "BenQ RL2455", "NVIDIA High Definition Audio", "HDAUDIO", @"HDAUDIO\FUNC_01\1"),
                TestDataFactory.Dev("{22222222-aaaa-bbbb-cccc-222222222222}", 0x1, "BenQ RL2455", "NVIDIA High Definition Audio", "HDAUDIO", @"HDAUDIO\FUNC_01\2")
            };

            List<AudioDeviceInfo> res = AudioHelper.FilterAndDeduplicateDevices(inputs, false);
            Assert.Equal(2, res.Count, "Two distinct active monitors must both remain.");
            Assert.NotEqual(res[0].SelectableLabel, res[1].SelectableLabel, "Disambiguated labels must differ.");
            Assert.NotEqual(res[0].SelectorValue, res[1].SelectorValue, "Disambiguated SelectorValues must differ.");
            Assert.NotEqual("Headphones", res[0].SelectorValue, "SelectorValue must not be bare generic name.");
        }

        private static void T1_FA03_06(TestContext ctx)
        {
            var inputs = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{c0000001-0000-0000-0000-000000000001}", 0x8, "Headphones", "TOZO-T6", "BTHENUM", @"BTHENUM\1"),
                TestDataFactory.Dev("{c0000002-0000-0000-0000-000000000002}", 0x1, "Headset Earphone", "HyperX Virtual Surround Sound", "USB", @"USB\1")
            };

            List<AudioDeviceInfo> res = AudioHelper.FilterAndDeduplicateDevices(inputs, true);
            Assert.Equal(2, res.Count, "Both devices should remain.");
            Assert.True(res[0].IsActive, "Active device should sort before Unplugged.");
            Assert.True(res[1].IsUnplugged, "Second device should be Unplugged.");
            Assert.NotEqual(res[0].SelectableLabel, res[1].SelectableLabel, "Labels must differ.");
            bool hasOfflineTag = res[1].SelectableLabel.IndexOf("Offline", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 res[1].SelectableLabel.IndexOf("Unplugged", StringComparison.OrdinalIgnoreCase) >= 0;
            Assert.True(hasOfflineTag, "Unplugged device SelectableLabel must clearly mark Offline/Unplugged: " + res[1].SelectableLabel);
        }

        private static void T1_FA04_01(TestContext ctx)
        {
            var active = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{d0000001-0000-0000-0000-000000000001}", 0x1, "Headset", "TOZO-T6 Hands-Free", "BTHHFENUM", @"BTHHFENUM\1"),
                TestDataFactory.Dev("{d0000002-0000-0000-0000-000000000002}", 0x1, "Headset Earphone", "HyperX Virtual Surround Sound", "USB", @"USB\1"),
                TestDataFactory.Dev("{d0000003-0000-0000-0000-000000000003}", 0x1, "Headphones", "TOZO-T6", "BTHENUM", @"BTHENUM\1")
            };

            AudioDeviceInfo match = AudioHelper.FindMatchingDevice(active, "TOZO");
            Assert.NotNull(match, "TOZO keyword must match active TOZO-T6.");
            Assert.Contains(match.Id, "d0000003", "Must match stereo TOZO-T6, never Hands-Free.");
        }

        private static void T1_FA04_02(TestContext ctx)
        {
            var active = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{d0000010-0000-0000-0000-000000000010}", 0x1, "Headphones", "soundcore  Q30", "BTHENUM", @"BTHENUM\1")
            };

            AudioDeviceInfo match = AudioHelper.FindMatchingDevice(active, "Headphones (soundcore  Q30)");
            Assert.NotNull(match, "Full DisplayName Headphones (soundcore  Q30) must match.");
            Assert.Contains(match.Id, "d0000010", "Matched wrong device.");
        }

        private static void T1_FA04_03(TestContext ctx)
        {
            var active = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{11111111-1111-1111-1111-111111111111}", 0x1, "BenQ RL2455", "NVIDIA High Definition Audio", "HDAUDIO", @"HD\1"),
                TestDataFactory.Dev("{22222222-2222-2222-2222-222222222222}", 0x1, "BenQ RL2455", "NVIDIA High Definition Audio", "HDAUDIO", @"HD\2")
            };

            AudioDeviceInfo match = AudioHelper.FindMatchingDevice(active, "{0.0.0.00000000}.{22222222-2222-2222-2222-222222222222}");
            Assert.NotNull(match, "Exact Id match must succeed.");
            Assert.Contains(match.Id, "22222222", "Must match the exact second device by GUID/Id.");
        }

        private static void T1_FA04_04(TestContext ctx)
        {
            var devA = TestDataFactory.Dev("{e0000001-0000-0000-0000-000000000001}", 0x1, "Speakers", "Realtek(R) Audio", "HDAUDIO", @"HD\1");
            var devB = TestDataFactory.Dev("{e0000002-0000-0000-0000-000000000002}", 0x1, "Realtek HD Audio 2nd output", "Realtek(R) Audio", "HDAUDIO", @"HD\2");

            AudioDeviceInfo match = AudioHelper.FindMatchingDevice(new[] { devB, devA }, "Speakers (Realtek(R) Audio)");
            Assert.NotNull(match, "Exact DisplayName match must succeed.");
            Assert.Equal(devA.Id, match.Id, "Exact DisplayName must take precedence over shared Description.");
        }

        private static void T1_FA04_05(TestContext ctx)
        {
            var dev = TestDataFactory.Dev("{e0000010-0000-0000-0000-000000000010}", 0x1, "Headset Earphone", "HyperX Virtual Surround Sound", "USB", @"USB\1");
            AudioDeviceInfo match = AudioHelper.FindMatchingDevice(new[] { dev }, "hyperx virtual surround sound");
            Assert.NotNull(match, "Case-insensitive Description match must succeed.");
            Assert.Equal(dev.Id, match.Id, "Matched wrong device.");
        }

        private static void T1_FA04_06(TestContext ctx)
        {
            var raw = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{f0000001-0000-0000-0000-000000000001}", 0x1, "Headphones", "TOZO-T6", "BTHENUM", @"BTHENUM\1"),
                TestDataFactory.Dev("{f0000002-0000-0000-0000-000000000002}", 0x1, "Headphones", "soundcore  Q30", "BTHENUM", @"BTHENUM\2"),
                TestDataFactory.Dev("{f0000003-0000-0000-0000-000000000003}", 0x1, "Headset Earphone", "HyperX Virtual Surround Sound", "USB", @"USB\3"),
                TestDataFactory.Dev("{f0000004-0000-0000-0000-000000000004}", 0x1, "BenQ RL2455", "NVIDIA High Definition Audio", "HDAUDIO", @"HD\4")
            };

            List<AudioDeviceInfo> filtered = AudioHelper.FilterAndDeduplicateDevices(raw, false);
            Assert.Equal(4, filtered.Count, "Expected 4 active devices.");
            for (int i = 0; i < filtered.Count; i++)
            {
                AudioDeviceInfo resolved = AudioHelper.FindMatchingDevice(filtered, filtered[i].SelectorValue);
                Assert.NotNull(resolved, "SelectorValue failed to resolve: " + filtered[i].SelectorValue);
                Assert.Equal(filtered[i].Id, resolved.Id, "SelectorValue resolved to wrong device: " + filtered[i].SelectorValue);
            }
        }

        private static void T1_FA05_01(TestContext ctx)
        {
            var cfg = new AppConfig
            {
                PriorityDevices = new List<string> { "TOZO-T6", "soundcore  Q30" },
                DefaultDevice = "HyperX",
                ShowNotifications = true,
                AutoStartWithWindows = false,
                Channels = new List<string> { "game", "media" },
                IncludeMonitoring = false
            };

            AppConfig roundTrip = AppConfig.LoadFromJson(cfg.ToJson());
            Assert.Equal(2, roundTrip.PriorityDevices.Count, "PriorityDevices count mismatch.");
            Assert.Equal("TOZO-T6", roundTrip.PriorityDevices[0], "PriorityDevices[0] mismatch.");
            Assert.Equal("soundcore  Q30", roundTrip.PriorityDevices[1], "PriorityDevices[1] mismatch.");
            Assert.Equal("HyperX", roundTrip.DefaultDevice, "DefaultDevice mismatch.");
            Assert.True(roundTrip.ShowNotifications, "ShowNotifications mismatch.");
            Assert.False(roundTrip.AutoStartWithWindows, "AutoStartWithWindows mismatch.");
            Assert.Equal(2, roundTrip.Channels.Count, "Channels count mismatch.");
            Assert.Equal("game", roundTrip.Channels[0], "Channels[0] mismatch.");
            Assert.Equal("media", roundTrip.Channels[1], "Channels[1] mismatch.");
            Assert.False(roundTrip.IncludeMonitoring, "IncludeMonitoring mismatch.");
        }

        private static void T1_FA05_02(TestContext ctx)
        {
            string json = "{\"priorityDevices\": [], \"defaultDevice\": \"HyperX\", \"showNotifications\": false, \"autoStartWithWindows\": true, \"channels\": [\"game\"], \"includeMonitoring\": true}";
            AppConfig cfg = AppConfig.LoadFromJson(json);
            Assert.NotNull(cfg.PriorityDevices, "PriorityDevices must not be null.");
            Assert.Equal(0, cfg.PriorityDevices.Count, "Explicit empty priorityDevices: [] must stay empty.");
            Assert.Equal("HyperX", cfg.DefaultDevice, "DefaultDevice mismatch.");
        }

        private static void T1_FA05_03(TestContext ctx)
        {
            string json = "{\"defaultDevice\": \"HyperX\"}";
            AppConfig cfg = AppConfig.LoadFromJson(json);
            Assert.Equal(1, cfg.PriorityDevices.Count, "Missing priorityDevices key should default to 1 item.");
            Assert.Equal("TOZO", cfg.PriorityDevices[0], "Default priorityDevices[0] should be TOZO.");
        }

        private static void T1_FA05_04(TestContext ctx)
        {
            var cfg = new AppConfig
            {
                PriorityDevices = new List<string> { "Headphones \"Pro\" \\ Studio" },
                DefaultDevice = "Line1\nLine2\tTab\rEnd"
            };

            string json = cfg.ToJson();
            Assert.Contains(json, "\\\"", "Escaped quote missing in JSON.");
            Assert.Contains(json, "\\\\", "Escaped backslash missing in JSON.");

            AppConfig parsed = AppConfig.LoadFromJson(json);
            Assert.Equal(1, parsed.PriorityDevices.Count, "Priority count mismatch after unescape.");
            Assert.Equal("Headphones \"Pro\" \\ Studio", parsed.PriorityDevices[0], "Escaped priority string failed round-trip.");
            Assert.Equal("Line1\nLine2\tTab\rEnd", parsed.DefaultDevice, "Escaped default string failed round-trip.");
        }

        private static void T1_FA05_05(TestContext ctx)
        {
            // Bind and immediately close an ephemeral TCP port so we guarantee nothing is listening
            int closedPort;
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            closedPort = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();

            string prevEnv = Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR");
            string tempDir = null;
            try
            {
                tempDir = ctx.CreateTempDirectory("SonarCfgT1_");
                Environment.SetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR", tempDir);

                var sw = Stopwatch.StartNew();
                bool match = SonarClient.IsSonarMatching(closedPort, "{0.0.0.00000000}.{fake}", new List<string> { "game" });
                bool switched = SonarClient.SwitchChannels(closedPort, "{0.0.0.00000000}.{fake}", "Fake", new List<string> { "game" }, false);
                sw.Stop();

                Assert.False(match, "IsSonarMatching on closed port must return false.");
                Assert.False(switched, "SwitchChannels on closed port must return false.");
                Assert.LessOrEqual(sw.ElapsedMilliseconds, 5000, "Closed port calls exceeded 5000 ms timeout.");
            }
            finally
            {
                Environment.SetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR", prevEnv);
                ctx.SafeDeleteDirectory(tempDir);
            }
        }

        private static void T1_FA05_06(TestContext ctx)
        {
            string prevEnv = Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR");
            string tempDir = null;
            try
            {
                tempDir = ctx.CreateTempDirectory("SonarCfgT1_");
                Environment.SetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR", tempDir);

                int done = 0;
                Exception captured = null;
                var allDone = new ManualResetEvent(false);

                for (int i = 0; i < 4; i++)
                {
                    ThreadPool.QueueUserWorkItem(delegate(object state)
                    {
                        try
                        {
                            int port = SonarClient.GetSonarPort();
                            Assert.True(port == -1 || (port >= 1 && port <= 65535), "Invalid port returned: " + port);
                            var snap = SonarClient.GetActiveSonarStatus();
                            Assert.NotNull(snap, "SonarStatusSnapshot must not be null.");
                        }
                        catch (Exception ex)
                        {
                            captured = ex;
                        }
                        finally
                        {
                            if (Interlocked.Increment(ref done) == 4)
                            {
                                allDone.Set();
                            }
                        }
                    });
                }

                Assert.True(allDone.WaitOne(10000), "Concurrent SonarClient checks timed out.");
                Assert.Null(captured, captured != null ? ("Concurrent SonarClient threw: " + captured.Message) : "");
            }
            finally
            {
                Environment.SetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR", prevEnv);
                ctx.SafeDeleteDirectory(tempDir);
            }
        }

        private static void T1_FA06_01(TestContext ctx)
        {
            var devices = new List<AudioDeviceInfo>
            {
                TestDataFactory.Dev("{11110001-0000-0000-0000-000000000001}", 0x1, "Headphones", "TOZO-T6", "BTHENUM", @"BTHENUM\1"),
                TestDataFactory.Dev("{11110002-0000-0000-0000-000000000002}", 0x1, "Headphones", "soundcore  Q30", "BTHENUM", @"BTHENUM\2")
            };
            var deduped = AudioHelper.FilterAndDeduplicateDevices(devices, true);

            var cfg = new AppConfig { PriorityDevices = new List<string>(), DefaultDevice = "" };
            using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
            {
                TestSeam.RequireM2FormSeams(form);
                Assert.True(TestSeam.SetDevicesForTesting(form, deduped), "SetDevicesForTesting failed.");
                TestSeam.SetSonarStatusForTesting(form, true, 49853, "Headphones (TOZO-T6)");

                var combo = TestSeam.FindControl<ComboBox>(form, "comboActiveDevices", "_comboActiveDevices");
                var list = TestSeam.FindControl<ListBox>(form, "listPriorities", "_listPriorities");
                var btnAdd = TestSeam.FindControl<Button>(form, "btnAddDetected", null);
                Assert.NotNull(combo, "comboActiveDevices missing.");
                Assert.NotNull(list, "listPriorities missing.");
                Assert.NotNull(btnAdd, "btnAddDetected missing.");

                int tozoIdx = -1;
                for (int i = 0; i < combo.Items.Count; i++)
                {
                    if (combo.Items[i].ToString().IndexOf("TOZO-T6", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        tozoIdx = i;
                        break;
                    }
                }
                Assert.True(tozoIdx >= 0, "TOZO-T6 missing from comboActiveDevices.");
                combo.SelectedIndex = tozoIdx;
                TestSeam.ClickButton(btnAdd);

                Assert.Equal(1, list.Items.Count, "Priority item was not added.");
                string added = list.Items[0].ToString();
                Assert.NotEqual("Headphones", added, "Bug regression: selector stripped to generic 'Headphones'!");
                AudioDeviceInfo resolved = AudioHelper.FindMatchingDevice(devices, added);
                Assert.NotNull(resolved, "Added selector failed to match active devices: " + added);
                Assert.Contains(resolved.Id, "11110001", "Added selector matched wrong device instead of TOZO-T6.");
            }
        }

        private static void T1_FA06_02(TestContext ctx)
        {
            var cfg = new AppConfig { PriorityDevices = new List<string> { "Alpha", "Beta" }, DefaultDevice = "HyperX" };
            using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
            {
                TestSeam.RequireM2FormSeams(form);
                var list = TestSeam.FindControl<ListBox>(form, "listPriorities", "_listPriorities");
                var txt = TestSeam.FindControl<TextBox>(form, "txtCustomKeyword", "_txtCustomKeyword");
                var btnAddKw = TestSeam.FindControl<Button>(form, "btnAddKeyword", null);
                Button btnUp = TestSeam.FindButtonContaining(form, "Up");
                Button btnDown = TestSeam.FindButtonContaining(form, "Down");
                Button btnDelete = TestSeam.FindButtonContaining(form, "Delete");
                if (btnDelete == null) btnDelete = TestSeam.FindButtonContaining(form, "Remove");

                Assert.NotNull(list, "listPriorities missing.");
                Assert.NotNull(txt, "txtCustomKeyword missing.");
                Assert.NotNull(btnAddKw, "btnAddKeyword missing.");
                Assert.NotNull(btnUp, "Up button missing.");
                Assert.NotNull(btnDown, "Down button missing.");
                Assert.NotNull(btnDelete, "Delete button missing.");

                txt.Text = "Sony WH-1000XM5";
                TestSeam.ClickButton(btnAddKw);
                Assert.Equal(3, list.Items.Count, "Custom keyword not added.");
                Assert.Equal("Sony WH-1000XM5", list.Items[2].ToString(), "Added keyword mismatch.");

                list.SelectedIndex = 2;
                TestSeam.ClickButton(btnUp);
                Assert.Equal("Sony WH-1000XM5", list.Items[1].ToString(), "Move Up failed.");

                TestSeam.ClickButton(btnDown);
                Assert.Equal("Sony WH-1000XM5", list.Items[2].ToString(), "Move Down failed.");

                list.SelectedIndex = 2;
                TestSeam.ClickButton(btnDelete);
                Assert.Equal(2, list.Items.Count, "Delete failed.");
            }
        }

        private static void T1_FA06_03(TestContext ctx)
        {
            var cfg = new AppConfig { PriorityDevices = new List<string> { "TOZO-T6" }, DefaultDevice = "HyperX" };
            using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
            {
                TestSeam.RequireM2FormSeams(form);
                using (Bitmap bmp = TestSeam.RenderFormToBitmap(form))
                {
                    var errors = new List<string>();
                    CheckAllTextsRecursive(form, errors);
                    Assert.Equal(0, errors.Count, "SettingsForm copy/mnemonic violations: " + string.Join(" | ", errors.ToArray()));
                }
            }

            using (ContextMenuStrip menu = TestSeam.CreateTrayMenuForTesting(true, 49853, "Headphones (TOZO-T6)"))
            {
                Assert.NotNull(menu, "SonarAppContext.CreateTrayMenu() test seam missing.");
                var errors = new List<string>();
                for (int i = 0; i < menu.Items.Count; i++)
                {
                    if (menu.Items[i] is ToolStripSeparator) continue;
                    UiAuditHelper.CheckCleanEnglishText(menu.Items[i].Text ?? "", "TrayItem[" + i + "]", errors);
                }
                Assert.Equal(0, errors.Count, "Tray menu copy violations: " + string.Join(" | ", errors.ToArray()));
            }
        }

        private static void T1_FA06_04(TestContext ctx)
        {
            var devices = AudioHelper.FilterAndDeduplicateDevices(TestDataFactory.Build41EntryWindowsSnapshot(), true);
            var cfg = new AppConfig
            {
                PriorityDevices = new List<string> { "Headphones (TOZO-T6)", "Headphones (soundcore  Q30)" },
                DefaultDevice = "Headset Earphone (HyperX Virtual Surround Sound)"
            };

            using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
            {
                TestSeam.RequireM2FormSeams(form);
                TestSeam.SetDevicesForTesting(form, devices);
                TestSeam.SetSonarStatusForTesting(form, true, 49853, "Headset Earphone (HyperX Virtual Surround Sound)");

                using (Bitmap bmp = TestSeam.RenderFormToBitmap(form))
                {
                    UiAuditHelper.AuditSettingsForm(form, bmp, false, "T1-FA06-04");
                }
            }
        }

        private static void T1_FA06_05(TestContext ctx)
        {
            var devices = AudioHelper.FilterAndDeduplicateDevices(TestDataFactory.Build41EntryWindowsSnapshot(), true);
            var cfg = new AppConfig { PriorityDevices = new List<string> { "Headphones (TOZO-T6)" }, DefaultDevice = "Headset Earphone (HyperX Virtual Surround Sound)" };

            using (SettingsForm form = TestSeam.CreateOffscreenSettingsForm(cfg))
            {
                TestSeam.RequireM2FormSeams(form);
                TestSeam.SetDevicesForTesting(form, devices);
                TestSeam.SetSonarStatusForTesting(form, true, 49853, "HyperX");

                var cbActive = TestSeam.FindControl<ComboBox>(form, "comboActiveDevices", "_comboActiveDevices");
                var cbDefault = TestSeam.FindControl<ComboBox>(form, "comboDefaultDevice", "_comboDefaultDevice");
                var lb = TestSeam.FindControl<ListBox>(form, "listPriorities", "_listPriorities");
                Assert.NotNull(cbActive, "comboActiveDevices missing.");
                Assert.NotNull(cbDefault, "comboDefaultDevice missing.");
                Assert.NotNull(lb, "listPriorities missing.");

                Assert.NotEqual(DrawMode.Normal, cbActive.DrawMode, "comboActiveDevices must be owner-drawn dark (not DrawMode.Normal).");
                Assert.NotEqual(DrawMode.Normal, cbDefault.DrawMode, "comboDefaultDevice must be owner-drawn dark (not DrawMode.Normal).");

                using (Bitmap bmp = TestSeam.RenderFormToBitmap(form))
                {
                    UiAuditHelper.AuditSettingsForm(form, bmp, false, "T1-FA06-05");
                }
            }
        }

        private static void T1_FA06_06(TestContext ctx)
        {
            using (ContextMenuStrip menu = TestSeam.CreateTrayMenuForTesting(true, 49853, "Headphones (TOZO-T6)"))
            {
                Assert.NotNull(menu, "SonarAppContext.CreateTrayMenu() test seam missing.");
                using (Bitmap bmp = TestSeam.RenderMenuToBitmap(menu))
                {
                    UiAuditHelper.AuditTrayMenu(menu, bmp, "T1-FA06-06");

                    string combined = "";
                    for (int i = 0; i < menu.Items.Count; i++)
                    {
                        combined += (menu.Items[i].Text ?? "") + "\n";
                    }
                    Assert.True(combined.IndexOf("Settings", StringComparison.OrdinalIgnoreCase) >= 0, "Tray menu missing Settings item.");
                    Assert.True(combined.IndexOf("Switch", StringComparison.OrdinalIgnoreCase) >= 0, "Tray menu missing Switch item.");
                    Assert.True(combined.IndexOf("Log", StringComparison.OrdinalIgnoreCase) >= 0, "Tray menu missing Logs item.");
                    Assert.True(combined.IndexOf("Exit", StringComparison.OrdinalIgnoreCase) >= 0, "Tray menu missing Exit item.");

                    string tempPng = Path.Combine(ctx.ScreenshotDir, "_smoke_tray_check.png");
                    bmp.Save(tempPng, System.Drawing.Imaging.ImageFormat.Png);
                    try
                    {
                        UiAuditHelper.AuditPngFile(tempPng, 1500, 150, 80);
                    }
                    finally
                    {
                        try { if (File.Exists(tempPng)) File.Delete(tempPng); } catch { }
                    }
                }
            }
        }

        private static void CheckAllTextsRecursive(Control root, List<string> errors)
        {
            foreach (Control c in root.Controls)
            {
                string txt = c.Text ?? "";
                UiAuditHelper.CheckCleanEnglishText(txt, !string.IsNullOrEmpty(c.Name) ? c.Name : c.GetType().Name, errors);
                if (txt.Contains("&"))
                {
                    if (c is Label && ((Label)c).UseMnemonic)
                    {
                        errors.Add("Label '" + txt + "' missing UseMnemonic=false.");
                    }
                    if (c is ButtonBase && ((ButtonBase)c).UseMnemonic)
                    {
                        errors.Add("ButtonBase '" + txt + "' missing UseMnemonic=false.");
                    }
                }
                if (c.HasChildren)
                {
                    CheckAllTextsRecursive(c, errors);
                }
            }
        }
    }
}
