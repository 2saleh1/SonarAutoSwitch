using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace SonarAutoSwitch.Tests
{
    public class TestFailureException : Exception
    {
        public TestFailureException(string message) : base(message) { }
    }

    public sealed class TestCaseEntry
    {
        public string Id { get; private set; }
        public string Name { get; private set; }
        public Action<TestContext> Body { get; private set; }

        public TestCaseEntry(string id, string name, Action<TestContext> body)
        {
            Id = id;
            Name = name;
            Body = body;
        }
    }

    public sealed class TestContext
    {
        public string RepoRoot { get; private set; }
        public string ScreenshotDir { get; private set; }
        public string CscPath { get; private set; }

        public TestContext(string repoRoot, string screenshotDir, string cscPath)
        {
            RepoRoot = repoRoot;
            ScreenshotDir = screenshotDir;
            CscPath = cscPath;
        }

        public string CreateTempDirectory(string prefix)
        {
            string dir = Path.Combine(
                Path.GetTempPath(),
                (prefix ?? "SonarTest_") + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            return dir;
        }

        public void SafeDeleteDirectory(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }
            }
            catch { }
        }
    }

    public static class Assert
    {
        public static void Fail(string message)
        {
            throw new TestFailureException(message ?? "Assertion failed.");
        }

        public static void True(bool condition, string message)
        {
            if (!condition)
            {
                throw new TestFailureException(message ?? "Expected true, got false.");
            }
        }

        public static void False(bool condition, string message)
        {
            if (condition)
            {
                throw new TestFailureException(message ?? "Expected false, got true.");
            }
        }

        public static void Equal<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new TestFailureException(string.Format(
                    "{0} (expected: <{1}>, actual: <{2}>)",
                    message ?? "Values not equal",
                    expected == null ? "null" : expected.ToString(),
                    actual == null ? "null" : actual.ToString()));
            }
        }

        public static void NotEqual<T>(T notExpected, T actual, string message)
        {
            if (EqualityComparer<T>.Default.Equals(notExpected, actual))
            {
                throw new TestFailureException(string.Format(
                    "{0} (did not expect: <{1}>)",
                    message ?? "Values should not be equal",
                    actual == null ? "null" : actual.ToString()));
            }
        }

        public static void NotNull(object value, string message)
        {
            if (value == null)
            {
                throw new TestFailureException(message ?? "Expected non-null value.");
            }
        }

        public static void Null(object value, string message)
        {
            if (value != null)
            {
                throw new TestFailureException(string.Format(
                    "{0} (expected null, actual: <{1}>)",
                    message ?? "Expected null value",
                    value));
            }
        }

        public static void Contains(string haystack, string needle, string message)
        {
            if (haystack == null || needle == null || haystack.IndexOf(needle, StringComparison.Ordinal) < 0)
            {
                throw new TestFailureException(string.Format(
                    "{0} (expected <{1}> to contain <{2}>)",
                    message ?? "Substring missing",
                    haystack ?? "null",
                    needle ?? "null"));
            }
        }

        public static void NotContains(string haystack, string needle, string message)
        {
            if (haystack != null && needle != null && haystack.IndexOf(needle, StringComparison.Ordinal) >= 0)
            {
                throw new TestFailureException(string.Format(
                    "{0} (did not expect <{1}> to contain <{2}>)",
                    message ?? "Unexpected substring found",
                    haystack,
                    needle));
            }
        }

        public static void GreaterThan(double actual, double threshold, string message)
        {
            if (!(actual > threshold))
            {
                throw new TestFailureException(string.Format(
                    "{0} (expected > {1}, actual: {2})",
                    message ?? "Threshold not exceeded",
                    threshold,
                    actual));
            }
        }

        public static void GreaterThanOrEqual(double actual, double threshold, string message)
        {
            if (!(actual >= threshold))
            {
                throw new TestFailureException(string.Format(
                    "{0} (expected >= {1}, actual: {2})",
                    message ?? "Threshold not met",
                    threshold,
                    actual));
            }
        }

        public static void LessOrEqual(double actual, double threshold, string message)
        {
            if (!(actual <= threshold))
            {
                throw new TestFailureException(string.Format(
                    "{0} (expected <= {1}, actual: {2})",
                    message ?? "Threshold exceeded",
                    threshold,
                    actual));
            }
        }
    }

    public static class TestRunner
    {
        private static bool _winFormsInitialized = false;

        [STAThread]
        public static int Main(string[] args)
        {
            string tierArg = (args != null && args.Length > 0) ? args[0] : "all";
            string screenshotArg = (args != null && args.Length > 1) ? args[1] : null;
            string repoArg = (args != null && args.Length > 2) ? args[2] : null;

            string normalizedTier = ParseTierArg(tierArg);
            if (normalizedTier == null)
            {
                Console.WriteLine("[ERROR] Unknown tier argument: " + tierArg);
                Console.WriteLine("Usage: run_tests.bat [all|1|2|3|4|5|tier1..tier5] [screenshot_out_dir]");
                return 2;
            }

            string repoRoot = ResolveRepoRoot(repoArg);
            string screenshotDir = ResolveScreenshotDir(screenshotArg);
            string cscPath = FindCscPath();

            if (!Directory.Exists(screenshotDir))
            {
                Directory.CreateDirectory(screenshotDir);
            }

            EnsureWinFormsInitialized();

            var context = new TestContext(repoRoot, screenshotDir, cscPath);
            string origConfigDirEnv = Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR");
            string suiteCfgTempDir = context.CreateTempDirectory("SonarSuiteCfg_");
            Environment.SetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR", suiteCfgTempDir);

            try
            {
                var suites = new List<KeyValuePair<string, List<TestCaseEntry>>>();

                if (normalizedTier == "all" || normalizedTier == "1")
                {
                    suites.Add(new KeyValuePair<string, List<TestCaseEntry>>("Tier 1 (Build & Smoke)", Tier1_BuildAndSmokeTests.GetTests()));
                }
                if (normalizedTier == "all" || normalizedTier == "2")
                {
                    suites.Add(new KeyValuePair<string, List<TestCaseEntry>>("Tier 2 (Boundary & Corner Cases)", Tier2_AudioDeduplicationTests.GetTests()));
                }
                if (normalizedTier == "all" || normalizedTier == "3")
                {
                    suites.Add(new KeyValuePair<string, List<TestCaseEntry>>("Tier 3 (Cross-Feature UI & Tray Integration)", Tier3_UiLayoutAndTrayTests.GetTests()));
                }
                if (normalizedTier == "all" || normalizedTier == "4")
                {
                    suites.Add(new KeyValuePair<string, List<TestCaseEntry>>("Tier 4 (Real-World E2E & Visual Audit)", Tier4_LiveRegistryE2ETests.GetTests()));
                }
                if (normalizedTier == "all" || normalizedTier == "5")
                {
                    suites.Add(new KeyValuePair<string, List<TestCaseEntry>>("Tier 5 (Adversarial Regression)", Tier5_AdversarialRegressionTests.GetTests()));
                }

                int total = 0;
                int passed = 0;
                int failed = 0;
                var swAll = Stopwatch.StartNew();

                Console.WriteLine("=======================================================");
                Console.WriteLine("  SonarAutoSwitch Zero-Dependency E2E Test Suite");
                Console.WriteLine("  Tier Filter    : " + normalizedTier);
                Console.WriteLine("  Repo Root      : " + repoRoot);
                Console.WriteLine("  Screenshots    : " + screenshotDir);
                Console.WriteLine("=======================================================");

                foreach (KeyValuePair<string, List<TestCaseEntry>> suite in suites)
                {
                    Console.WriteLine();
                    Console.WriteLine("--- " + suite.Key + " (" + suite.Value.Count + " tests) ---");

                    foreach (TestCaseEntry tc in suite.Value)
                    {
                        total++;
                        var sw = Stopwatch.StartNew();
                        try
                        {
                            tc.Body(context);
                            sw.Stop();
                            passed++;
                            Console.WriteLine(string.Format("[PASS] {0} - {1} ({2} ms)", tc.Id, tc.Name, sw.ElapsedMilliseconds));
                        }
                        catch (Exception ex)
                        {
                            sw.Stop();
                            failed++;
                            Exception root = UnwrapException(ex);
                            Console.WriteLine(string.Format("[FAIL] {0} - {1} ({2} ms)", tc.Id, tc.Name, sw.ElapsedMilliseconds));
                            Console.WriteLine("       Reason: " + root.Message);
                        }
                    }
                }

                swAll.Stop();
                Console.WriteLine();
                Console.WriteLine("=======================================================");
                Console.WriteLine(string.Format("  SUMMARY: {0} passed, {1} failed, {2} total ({3} ms)", passed, failed, total, swAll.ElapsedMilliseconds));
                Console.WriteLine("=======================================================");

                return failed == 0 ? 0 : 1;
            }
            finally
            {
                Environment.SetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR", origConfigDirEnv);
                context.SafeDeleteDirectory(suiteCfgTempDir);
            }
        }

        public static string ParseTierArg(string arg)
        {
            if (string.IsNullOrWhiteSpace(arg)) return "all";
            string lower = arg.Trim().ToLowerInvariant();
            if (lower == "all") return "all";
            if (lower == "1" || lower == "tier1") return "1";
            if (lower == "2" || lower == "tier2") return "2";
            if (lower == "3" || lower == "tier3") return "3";
            if (lower == "4" || lower == "tier4") return "4";
            if (lower == "5" || lower == "tier5") return "5";
            return null;
        }

        public static string ResolveScreenshotDir(string arg)
        {
            if (!string.IsNullOrWhiteSpace(arg))
            {
                return Path.GetFullPath(arg.Trim());
            }
            return Path.Combine(Path.GetTempPath(), "SonarAutoSwitch_Screenshots");
        }

        public static string ResolveRepoRoot(string arg)
        {
            if (!string.IsNullOrWhiteSpace(arg) && File.Exists(Path.Combine(arg.Trim(), "build.bat")))
            {
                return Path.GetFullPath(arg.Trim());
            }

            string cur = Environment.CurrentDirectory;
            for (int i = 0; i < 5; i++)
            {
                if (!string.IsNullOrEmpty(cur) && File.Exists(Path.Combine(cur, "build.bat")))
                {
                    return cur;
                }
                DirectoryInfo parent = Directory.GetParent(cur);
                if (parent == null) break;
                cur = parent.FullName;
            }

            string fallback = @"C:\Users\Saleh\Desktop\SonarAutoSwitch";
            return fallback;
        }

        public static string FindCscPath()
        {
            string p64 = @"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe";
            if (File.Exists(p64)) return p64;
            string p32 = @"C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe";
            if (File.Exists(p32)) return p32;
            return null;
        }

        private static void EnsureWinFormsInitialized()
        {
            if (_winFormsInitialized) return;
            _winFormsInitialized = true;
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
            }
            catch { }
        }

        private static Exception UnwrapException(Exception ex)
        {
            if (ex is TargetInvocationException && ex.InnerException != null)
            {
                return UnwrapException(ex.InnerException);
            }
            return ex;
        }
    }

    public static class TestSeam
    {
        public static Control FindControlByName(Control root, string name)
        {
            if (root == null || string.IsNullOrEmpty(name)) return null;
            if (string.Equals(root.Name, name, StringComparison.Ordinal)) return root;

            foreach (Control child in root.Controls)
            {
                Control found = FindControlByName(child, name);
                if (found != null) return found;
            }
            return null;
        }

        public static T FindControl<T>(Form form, string controlName, string fallbackFieldName) where T : Control
        {
            Control byName = FindControlByName(form, controlName);
            if (byName is T) return (T)byName;

            if (form != null && !string.IsNullOrEmpty(fallbackFieldName))
            {
                FieldInfo fi = form.GetType().GetField(fallbackFieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (fi != null)
                {
                    return fi.GetValue(form) as T;
                }
            }
            return null;
        }

        public static bool HasM2FormSeams(SettingsForm form)
        {
            if (form == null) return false;
            Type t = form.GetType();
            MethodInfo mDev = t.GetMethod("SetDevicesForTesting", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            MethodInfo mStatus = t.GetMethod("SetSonarStatusForTesting", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (mDev == null || mStatus == null) return false;

            string[] requiredNames = new string[]
            {
                "listPriorities", "comboActiveDevices", "txtCustomKeyword", "comboDefaultDevice",
                "chkNotifications", "chkAutoStart", "lblStatus",
                "btnAddDetected", "btnAddKeyword", "btnRefresh", "btnOpenLogs", "btnSave", "btnCancel"
            };
            for (int i = 0; i < requiredNames.Length; i++)
            {
                if (FindControlByName(form, requiredNames[i]) == null)
                {
                    return false;
                }
            }
            return true;
        }

        public static void RequireM2FormSeams(SettingsForm form)
        {
            Assert.True(HasM2FormSeams(form),
                "M2 SettingsForm test seams missing: requires SetDevicesForTesting, SetSonarStatusForTesting, and Control.Name on all 13 contract controls.");
        }

        public static bool SetDevicesForTesting(SettingsForm form, IEnumerable<AudioDeviceInfo> devices)
        {
            if (form == null) return false;
            MethodInfo m = form.GetType().GetMethod("SetDevicesForTesting", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (m == null) return false;
            m.Invoke(form, new object[] { devices });
            return true;
        }

        public static bool SetSonarStatusForTesting(SettingsForm form, bool connected, int port, string targetName)
        {
            if (form == null) return false;
            Type t = form.GetType();
            MethodInfo m3 = t.GetMethod("SetSonarStatusForTesting", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                new Type[] { typeof(bool), typeof(int), typeof(string) }, null);
            if (m3 != null)
            {
                m3.Invoke(form, new object[] { connected, port, targetName });
                return true;
            }
            MethodInfo m2 = t.GetMethod("SetSonarStatusForTesting", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                new Type[] { typeof(bool), typeof(int) }, null);
            if (m2 != null)
            {
                m2.Invoke(form, new object[] { connected, port });
                return true;
            }
            return false;
        }

        public static AppConfig InvokeConfigLoadFromPath(string path)
        {
            Type t = typeof(AppConfig);
            MethodInfo mLoad = t.GetMethod("Load", BindingFlags.Static | BindingFlags.Public, null, new Type[] { typeof(string) }, null);
            if (mLoad != null)
            {
                return (AppConfig)mLoad.Invoke(null, new object[] { path });
            }
            MethodInfo mLoadFile = t.GetMethod("LoadFromFile", BindingFlags.Static | BindingFlags.Public, null, new Type[] { typeof(string) }, null);
            if (mLoadFile != null)
            {
                return (AppConfig)mLoadFile.Invoke(null, new object[] { path });
            }
            throw new TestFailureException("AppConfig exposes neither Load(string) nor LoadFromFile(string).");
        }

        public static void InvokeConfigSaveToPath(AppConfig cfg, string path)
        {
            Assert.NotNull(cfg, "AppConfig cannot be null.");
            Type t = typeof(AppConfig);
            MethodInfo mSave = t.GetMethod("Save", BindingFlags.Instance | BindingFlags.Public, null, new Type[] { typeof(string) }, null);
            if (mSave != null)
            {
                mSave.Invoke(cfg, new object[] { path });
                return;
            }
            MethodInfo mSaveFile = t.GetMethod("SaveToFile", BindingFlags.Instance | BindingFlags.Public, null, new Type[] { typeof(string) }, null);
            if (mSaveFile != null)
            {
                mSaveFile.Invoke(cfg, new object[] { path });
                return;
            }
            throw new TestFailureException("AppConfig exposes neither Save(string) nor SaveToFile(string).");
        }

        public static bool SupportsConfigDirEnvOverride()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "SonarEnvProbe_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string prev = Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR");
            try
            {
                Directory.CreateDirectory(tempDir);
                Environment.SetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR", tempDir);
                string resolved = AppConfig.GetConfigPath();
                string normalizedResolved = Path.GetFullPath(resolved);
                string normalizedTemp = Path.GetFullPath(tempDir);
                return normalizedResolved.StartsWith(normalizedTemp, StringComparison.OrdinalIgnoreCase);
            }
            finally
            {
                Environment.SetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR", prev);
                try
                {
                    if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
                }
                catch { }
            }
        }

        public static ContextMenuStrip CreateTrayMenuForTesting(bool connected, int port, string activeTargetName)
        {
            Type t = typeof(SonarAppContext);
            MethodInfo[] methods = t.GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            MethodInfo chosen = null;
            for (int i = 0; i < methods.Length; i++)
            {
                if (methods[i].Name == "CreateTrayMenu" && typeof(ContextMenuStrip).IsAssignableFrom(methods[i].ReturnType))
                {
                    ParameterInfo[] ps = methods[i].GetParameters();
                    if (ps.Length == 3 && ps[0].ParameterType == typeof(bool) && ps[1].ParameterType == typeof(int) && ps[2].ParameterType == typeof(string))
                    {
                        chosen = methods[i];
                        break;
                    }
                    if (chosen == null && ps.Length == 0)
                    {
                        chosen = methods[i];
                    }
                    else if (chosen == null && ps.Length <= 2)
                    {
                        chosen = methods[i];
                    }
                }
            }

            if (chosen == null)
            {
                return null;
            }

            object instance = null;
            if (!chosen.IsStatic)
            {
                instance = FormatterServices.GetUninitializedObject(t);
                FieldInfo fTarget = t.GetField("_currentTargetName", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (fTarget != null) fTarget.SetValue(instance, activeTargetName);
                FieldInfo fPort = t.GetField("_cachedPort", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (fPort != null) fPort.SetValue(instance, connected ? port : -1);
                FieldInfo fCfg = t.GetField("_config", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (fCfg != null) fCfg.SetValue(instance, new AppConfig());
            }

            ParameterInfo[] parameters = chosen.GetParameters();
            object[] callArgs;
            if (parameters.Length == 0)
            {
                callArgs = new object[0];
            }
            else if (parameters.Length == 1 && parameters[0].ParameterType == typeof(string))
            {
                callArgs = new object[] { activeTargetName };
            }
            else if (parameters.Length == 2 && parameters[0].ParameterType == typeof(bool) && parameters[1].ParameterType == typeof(string))
            {
                callArgs = new object[] { connected, activeTargetName };
            }
            else if (parameters.Length == 2 && parameters[0].ParameterType == typeof(int) && parameters[1].ParameterType == typeof(string))
            {
                callArgs = new object[] { connected ? port : -1, activeTargetName };
            }
            else if (parameters.Length == 3)
            {
                callArgs = new object[] { connected, port, activeTargetName };
            }
            else
            {
                return null;
            }

            ContextMenuStrip menu = chosen.Invoke(instance, callArgs) as ContextMenuStrip;
            if (menu != null && !chosen.IsStatic)
            {
                // Also try RefreshTrayMenu/UpdateTrayStatus if available
                MethodInfo mUpdate = t.GetMethod("UpdateTrayStatusForTesting", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (mUpdate != null)
                {
                    try { mUpdate.Invoke(instance, new object[] { menu, connected, port, activeTargetName }); } catch { }
                }
            }
            return menu;
        }

        public static string FormatTrayTooltipForTesting(bool connected, int port, string activeTargetName)
        {
            Type t = typeof(SonarAppContext);
            MethodInfo[] methods = t.GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            MethodInfo chosen = null;
            for (int i = 0; i < methods.Length; i++)
            {
                if (methods[i].Name == "FormatTrayTooltip" && methods[i].ReturnType == typeof(string))
                {
                    chosen = methods[i];
                    break;
                }
            }

            if (chosen == null) return null;

            object instance = chosen.IsStatic ? null : FormatterServices.GetUninitializedObject(t);
            ParameterInfo[] ps = chosen.GetParameters();
            object[] callArgs;

            if (ps.Length == 1 && ps[0].ParameterType == typeof(string))
            {
                callArgs = new object[] { activeTargetName };
            }
            else if (ps.Length == 2 && ps[0].ParameterType == typeof(bool) && ps[1].ParameterType == typeof(string))
            {
                callArgs = new object[] { connected, activeTargetName };
            }
            else if (ps.Length == 2 && ps[0].ParameterType == typeof(string) && ps[1].ParameterType == typeof(bool))
            {
                callArgs = new object[] { activeTargetName, connected };
            }
            else if (ps.Length == 3 && ps[0].ParameterType == typeof(bool) && ps[1].ParameterType == typeof(int) && ps[2].ParameterType == typeof(string))
            {
                callArgs = new object[] { connected, port, activeTargetName };
            }
            else
            {
                return null;
            }

            return chosen.Invoke(instance, callArgs) as string;
        }

        public static SettingsForm CreateOffscreenSettingsForm(AppConfig config)
        {
            var form = new SettingsForm(config ?? new AppConfig(), null);
            form.StartPosition = FormStartPosition.Manual;
            form.ShowInTaskbar = false;
            form.Location = new Point(-20000, -20000);
            return form;
        }

        public static Bitmap RenderFormToBitmap(Form form)
        {
            form.StartPosition = FormStartPosition.Manual;
            form.ShowInTaskbar = false;
            form.Location = new Point(-20000, -20000);
            if (!form.Visible)
            {
                form.Show();
            }
            form.PerformLayout();
            Application.DoEvents();

            int w = Math.Max(1, form.Width);
            int h = Math.Max(1, form.Height);
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            form.DrawToBitmap(bmp, new Rectangle(0, 0, w, h));
            return bmp;
        }

        public static Bitmap RenderMenuToBitmap(ContextMenuStrip menu)
        {
            menu.Show(new Point(-20000, -20000));
            Application.DoEvents();
            menu.PerformLayout();
            Application.DoEvents();

            int w = Math.Max(1, menu.Width);
            int h = Math.Max(1, menu.Height);
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            menu.DrawToBitmap(bmp, new Rectangle(0, 0, w, h));
            menu.Close();
            Application.DoEvents();
            return bmp;
        }

        public static void ClickButton(Button btn)
        {
            Assert.NotNull(btn, "Button is null.");
            MethodInfo onClick = typeof(Button).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic);
            if (onClick != null)
            {
                onClick.Invoke(btn, new object[] { EventArgs.Empty });
            }
            else
            {
                btn.PerformClick();
            }
            Application.DoEvents();
        }

        public static void TrySetSkipShortcut(SettingsForm form)
        {
            if (form == null) return;
            PropertyInfo p = form.GetType().GetProperty("SkipShortcutForTesting", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (p != null && p.CanWrite)
            {
                p.SetValue(form, true, null);
            }
        }

        public static void ClickSaveIsolated(TestContext ctx, SettingsForm form, Button btnSave)
        {
            Assert.NotNull(form, "SettingsForm is null.");
            Assert.NotNull(btnSave, "btnSave is null.");
            TrySetSkipShortcut(form);
            Assert.True(HasStartupShortcutIsolationGuard(ctx),
                "Refusing to click Save: SettingsForm lacks startup shortcut isolation guard (SONAR_AUTOSWITCH_CONFIG_DIR or appContext != null).");
            ClickButton(btnSave);
        }

        public static Button FindButtonContaining(Control root, string textPart)
        {
            if (root == null || string.IsNullOrEmpty(textPart)) return null;
            var buttons = new List<Button>();
            CollectButtonsRecursive(root, buttons);

            string btnPrefixed = "btn" + textPart;
            for (int i = 0; i < buttons.Count; i++)
            {
                string n = buttons[i].Name ?? "";
                if (string.Equals(n, textPart, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, btnPrefixed, StringComparison.OrdinalIgnoreCase))
                {
                    return buttons[i];
                }
            }

            for (int i = 0; i < buttons.Count; i++)
            {
                string t = (buttons[i].Text ?? "").Trim();
                if (string.Equals(t, textPart, StringComparison.OrdinalIgnoreCase))
                {
                    return buttons[i];
                }
            }

            for (int i = 0; i < buttons.Count; i++)
            {
                string t = buttons[i].Text ?? "";
                if (t.IndexOf(textPart, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return buttons[i];
                }
            }

            for (int i = 0; i < buttons.Count; i++)
            {
                string n = buttons[i].Name ?? "";
                if (n.IndexOf(textPart, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return buttons[i];
                }
            }

            return null;
        }

        private static void CollectButtonsRecursive(Control root, List<Button> buttons)
        {
            foreach (Control c in root.Controls)
            {
                var btn = c as Button;
                if (btn != null)
                {
                    buttons.Add(btn);
                }
                if (c.HasChildren)
                {
                    CollectButtonsRecursive(c, buttons);
                }
            }
        }

        public static bool HasStartupShortcutIsolationGuard(TestContext ctx)
        {
            if (ctx == null || string.IsNullOrEmpty(ctx.RepoRoot)) return false;
            string settingsPath = Path.Combine(ctx.RepoRoot, "src", "SettingsForm.cs");
            if (!File.Exists(settingsPath)) return false;
            return HasStartupShortcutIsolationGuardForSource(File.ReadAllText(settingsPath));
        }

        private sealed class MethodDeclSpan
        {
            public string Name;
            public int HeaderStart;
            public int OpenBrace;
            public int CloseBrace;
        }

        public static bool HasStartupShortcutIsolationGuardForSource(string sourceCode)
        {
            if (string.IsNullOrEmpty(sourceCode)) return false;

            const string ConfigDirEnvName = "SONAR_AUTOSWITCH_CONFIG_DIR";
            const string EnvTokenLiteral = "\"__SONAR_CONFIG_DIR_ENV_STR__\"";
            var sb = new StringBuilder(sourceCode.Length);
            int len = sourceCode.Length;
            int idx = 0;
            while (idx < len)
            {
                char ch = sourceCode[idx];
                char next = (idx + 1 < len) ? sourceCode[idx + 1] : '\0';

                if (ch == '/' && next == '/')
                {
                    idx += 2;
                    while (idx < len && sourceCode[idx] != '\n' && sourceCode[idx] != '\r')
                    {
                        idx++;
                    }
                    sb.Append(' ');
                    continue;
                }

                if (ch == '/' && next == '*')
                {
                    idx += 2;
                    while (idx + 1 < len && !(sourceCode[idx] == '*' && sourceCode[idx + 1] == '/'))
                    {
                        if (sourceCode[idx] == '\n') sb.Append('\n');
                        idx++;
                    }
                    idx = (idx + 1 < len) ? idx + 2 : len;
                    sb.Append(' ');
                    continue;
                }

                if (ch == '@' && next == '"')
                {
                    idx += 2;
                    var lit = new StringBuilder();
                    while (idx < len)
                    {
                        if (sourceCode[idx] == '"')
                        {
                            if (idx + 1 < len && sourceCode[idx + 1] == '"')
                            {
                                lit.Append('"');
                                idx += 2;
                                continue;
                            }
                            idx++;
                            break;
                        }
                        lit.Append(sourceCode[idx]);
                        idx++;
                    }
                    sb.Append(lit.ToString() == ConfigDirEnvName ? EnvTokenLiteral : "\"\"");
                    continue;
                }

                if (ch == '"')
                {
                    idx++;
                    var lit = new StringBuilder();
                    while (idx < len)
                    {
                        char sc = sourceCode[idx];
                        if (sc == '\\' && idx + 1 < len)
                        {
                            lit.Append(sourceCode[idx + 1]);
                            idx += 2;
                            continue;
                        }
                        if (sc == '"')
                        {
                            idx++;
                            break;
                        }
                        lit.Append(sc);
                        idx++;
                    }
                    sb.Append(lit.ToString() == ConfigDirEnvName ? EnvTokenLiteral : "\"\"");
                    continue;
                }

                if (ch == '\'')
                {
                    idx++;
                    while (idx < len)
                    {
                        if (sourceCode[idx] == '\\' && idx + 1 < len)
                        {
                            idx += 2;
                            continue;
                        }
                        if (sourceCode[idx] == '\'')
                        {
                            idx++;
                            break;
                        }
                        idx++;
                    }
                    sb.Append("''");
                    continue;
                }

                sb.Append(ch);
                idx++;
            }

            string code = sb.ToString();

            var envAliases = new List<string>();
            MatchCollection aliasMatches = Regex.Matches(
                code,
                @"\b(?:const|readonly)\s+string\s+([A-Za-z_][A-Za-z0-9_]*)\s*=\s*" + Regex.Escape(EnvTokenLiteral) + @"\s*;");
            for (int i = 0; i < aliasMatches.Count; i++)
            {
                envAliases.Add(Regex.Escape(aliasMatches[i].Groups[1].Value));
            }

            code = Regex.Replace(
                code,
                @"\bGetEnvironmentVariable\s*\(\s*" + Regex.Escape(EnvTokenLiteral) + @"\s*\)",
                " __ENV_CONFIG_DIR_GUARD__ ");

            if (envAliases.Count > 0)
            {
                string aliasPattern = @"\bGetEnvironmentVariable\s*\(\s*(?:" + string.Join("|", envAliases.ToArray()) + @")\s*\)";
                code = Regex.Replace(code, aliasPattern, " __ENV_CONFIG_DIR_GUARD__ ");
            }

            code = code.Replace(EnvTokenLiteral, "\"\"");

            List<MethodDeclSpan> allDecls = ExtractMethodDeclarations(code);
            var methodsByName = new Dictionary<string, List<MethodDeclSpan>>(StringComparer.Ordinal);
            var configureDecls = new List<MethodDeclSpan>();
            for (int i = 0; i < allDecls.Count; i++)
            {
                MethodDeclSpan d = allDecls[i];
                List<MethodDeclSpan> list;
                if (!methodsByName.TryGetValue(d.Name, out list))
                {
                    list = new List<MethodDeclSpan>();
                    methodsByName[d.Name] = list;
                }
                list.Add(d);
                if (d.Name == "ConfigureStartupShortcut")
                {
                    configureDecls.Add(d);
                }
            }

            bool verifiedAnyTarget = false;

            if (configureDecls.Count > 0)
            {
                bool allConfigureGuardedInternally = true;
                for (int i = 0; i < configureDecls.Count; i++)
                {
                    MethodDeclSpan d = configureDecls[i];
                    string body = code.Substring(d.OpenBrace, d.CloseBrace - d.OpenBrace + 1);
                    if (!SnippetOrHelpersHaveGuard(code, body, methodsByName, 0, new HashSet<string>(StringComparer.Ordinal)))
                    {
                        allConfigureGuardedInternally = false;
                        break;
                    }
                }

                if (allConfigureGuardedInternally)
                {
                    verifiedAnyTarget = true;
                }
                else
                {
                    List<int> callSites = FindCallSitesOutsideDecls(code, "ConfigureStartupShortcut", configureDecls);
                    if (callSites.Count == 0)
                    {
                        return false;
                    }
                    for (int i = 0; i < callSites.Count; i++)
                    {
                        MethodDeclSpan enclosing = FindEnclosingMethod(allDecls, callSites[i]);
                        if (enclosing == null) return false;
                        string preCall = code.Substring(enclosing.OpenBrace, callSites[i] - enclosing.OpenBrace);
                        if (!SnippetOrHelpersHaveGuard(code, preCall, methodsByName, 0, new HashSet<string>(StringComparer.Ordinal)))
                        {
                            return false;
                        }
                    }
                    verifiedAnyTarget = true;
                }
            }

            // Also inspect any direct CreateShortcut(...) calls outside ConfigureStartupShortcut and CreateShortcut's own body
            List<MethodDeclSpan> createDecls;
            methodsByName.TryGetValue("CreateShortcut", out createDecls);
            List<int> directCreateCalls = FindCallSitesOutsideDecls(code, "CreateShortcut", createDecls);
            int externalCreateCallCount = 0;
            for (int i = 0; i < directCreateCalls.Count; i++)
            {
                int callIdx = directCreateCalls[i];
                bool insideConfigureOrOwnCreate = false;
                for (int j = 0; j < configureDecls.Count; j++)
                {
                    if (callIdx >= configureDecls[j].OpenBrace && callIdx <= configureDecls[j].CloseBrace)
                    {
                        insideConfigureOrOwnCreate = true;
                        break;
                    }
                }
                if (!insideConfigureOrOwnCreate && createDecls != null)
                {
                    for (int j = 0; j < createDecls.Count; j++)
                    {
                        if (callIdx >= createDecls[j].OpenBrace && callIdx <= createDecls[j].CloseBrace)
                        {
                            insideConfigureOrOwnCreate = true;
                            break;
                        }
                    }
                }
                if (insideConfigureOrOwnCreate) continue;

                externalCreateCallCount++;
                MethodDeclSpan enclosing = FindEnclosingMethod(allDecls, callIdx);
                if (enclosing == null) return false;
                string preCall = code.Substring(enclosing.OpenBrace, callIdx - enclosing.OpenBrace);
                if (!SnippetOrHelpersHaveGuard(code, preCall, methodsByName, 0, new HashSet<string>(StringComparer.Ordinal)))
                {
                    return false;
                }
                verifiedAnyTarget = true;
            }

            if (configureDecls.Count == 0 && externalCreateCallCount == 0 && createDecls != null && createDecls.Count > 0)
            {
                for (int i = 0; i < createDecls.Count; i++)
                {
                    MethodDeclSpan cd = createDecls[i];
                    string body = code.Substring(cd.OpenBrace, cd.CloseBrace - cd.OpenBrace + 1);
                    if (!SnippetOrHelpersHaveGuard(code, body, methodsByName, 0, new HashSet<string>(StringComparer.Ordinal)))
                    {
                        return false;
                    }
                }
                verifiedAnyTarget = true;
            }

            return verifiedAnyTarget;
        }

        private static List<MethodDeclSpan> ExtractMethodDeclarations(string code)
        {
            var result = new List<MethodDeclSpan>();
            var excludedPreTokens = new HashSet<string>(StringComparer.Ordinal)
            {
                "return", "new", "throw", "await", "yield", "else", "case", "in", "is", "as",
                "typeof", "sizeof", "delegate", "if", "while", "for", "foreach", "switch", "catch", "using", "lock"
            };

            MatchCollection matches = Regex.Matches(code, @"\b([A-Za-z_][A-Za-z0-9_]*)\s*\(");
            for (int i = 0; i < matches.Count; i++)
            {
                Match m = matches[i];
                string name = m.Groups[1].Value;
                if (excludedPreTokens.Contains(name)) continue;

                int k = m.Index - 1;
                while (k >= 0 && char.IsWhiteSpace(code[k])) k--;
                if (k < 0) continue;
                char prevCh = code[k];
                if (!char.IsLetterOrDigit(prevCh) && prevCh != '_' && prevCh != '>' && prevCh != ']') continue;

                int tokEnd = k;
                while (k >= 0 && (char.IsLetterOrDigit(code[k]) || code[k] == '_')) k--;
                string prevToken = code.Substring(k + 1, tokEnd - k);
                if (excludedPreTokens.Contains(prevToken)) continue;

                int parenStart = m.Index + m.Length - 1;
                int depth = 0;
                int p = parenStart;
                while (p < code.Length)
                {
                    if (code[p] == '(') depth++;
                    else if (code[p] == ')')
                    {
                        depth--;
                        if (depth == 0) break;
                    }
                    p++;
                }
                if (p >= code.Length || code[p] != ')') continue;

                int q = p + 1;
                while (q < code.Length && char.IsWhiteSpace(code[q])) q++;
                if (q >= code.Length || code[q] != '{') continue;

                int braceDepth = 0;
                int b = q;
                while (b < code.Length)
                {
                    if (code[b] == '{') braceDepth++;
                    else if (code[b] == '}')
                    {
                        braceDepth--;
                        if (braceDepth == 0) break;
                    }
                    b++;
                }
                if (b >= code.Length || code[b] != '}') continue;

                result.Add(new MethodDeclSpan
                {
                    Name = name,
                    HeaderStart = m.Index,
                    OpenBrace = q,
                    CloseBrace = b
                });
            }
            return result;
        }

        private static List<int> FindCallSitesOutsideDecls(string code, string methodName, List<MethodDeclSpan> ownDecls)
        {
            var calls = new List<int>();
            MatchCollection matches = Regex.Matches(code, @"\b" + Regex.Escape(methodName) + @"\s*\(");
            for (int i = 0; i < matches.Count; i++)
            {
                int pos = matches[i].Index;
                bool isDeclHeader = false;
                if (ownDecls != null)
                {
                    for (int j = 0; j < ownDecls.Count; j++)
                    {
                        if (pos == ownDecls[j].HeaderStart)
                        {
                            isDeclHeader = true;
                            break;
                        }
                    }
                }
                if (!isDeclHeader)
                {
                    calls.Add(pos);
                }
            }
            return calls;
        }

        private static MethodDeclSpan FindEnclosingMethod(List<MethodDeclSpan> decls, int pos)
        {
            MethodDeclSpan best = null;
            for (int i = 0; i < decls.Count; i++)
            {
                MethodDeclSpan d = decls[i];
                if (pos > d.OpenBrace && pos < d.CloseBrace)
                {
                    if (best == null || (d.CloseBrace - d.OpenBrace) < (best.CloseBrace - best.OpenBrace))
                    {
                        best = d;
                    }
                }
            }
            return best;
        }

        private static bool SnippetOrHelpersHaveGuard(
            string fullCode,
            string snippet,
            Dictionary<string, List<MethodDeclSpan>> methodsByName,
            int depth,
            HashSet<string> visited)
        {
            if (string.IsNullOrEmpty(snippet)) return false;

            if (snippet.IndexOf("__ENV_CONFIG_DIR_GUARD__", StringComparison.Ordinal) >= 0)
            {
                return true;
            }

            if (Regex.IsMatch(
                snippet,
                @"\b_?appContext\s*[!=]=\s*null\b|\bnull\s*[!=]=\s*_?appContext\b|\bReferenceEquals\s*\(\s*(?:_?appContext\s*,\s*null|null\s*,\s*_?appContext)\s*\)"))
            {
                return true;
            }

            if (depth >= 3 || methodsByName == null) return false;

            MatchCollection callMatches = Regex.Matches(snippet, @"\b([A-Za-z_][A-Za-z0-9_]*)\s*\(");
            for (int i = 0; i < callMatches.Count; i++)
            {
                string helperName = callMatches[i].Groups[1].Value;
                if (helperName == "ConfigureStartupShortcut" || helperName == "CreateShortcut") continue;
                List<MethodDeclSpan> helperDecls;
                if (!methodsByName.TryGetValue(helperName, out helperDecls)) continue;
                if (!visited.Add(helperName)) continue;

                for (int j = 0; j < helperDecls.Count; j++)
                {
                    MethodDeclSpan hd = helperDecls[j];
                    string helperBody = fullCode.Substring(hd.OpenBrace, hd.CloseBrace - hd.OpenBrace + 1);
                    if (SnippetOrHelpersHaveGuard(fullCode, helperBody, methodsByName, depth + 1, visited))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private sealed class AssemblyInspector : MarshalByRefObject
        {
            public void Inspect(string exePath, out string[] refNames, out string runtimeVersion, out bool hasStaEntryPoint)
            {
                Assembly asm = Assembly.ReflectionOnlyLoadFrom(exePath);
                AssemblyName[] refs = asm.GetReferencedAssemblies();
                refNames = new string[refs.Length];
                for (int i = 0; i < refs.Length; i++)
                {
                    refNames[i] = refs[i].Name;
                }
                runtimeVersion = asm.ImageRuntimeVersion;
                hasStaEntryPoint = false;

                MethodInfo ep = asm.EntryPoint;
                if (ep != null)
                {
                    IList<CustomAttributeData> attrs = CustomAttributeData.GetCustomAttributes(ep);
                    for (int i = 0; i < attrs.Count; i++)
                    {
                        if (attrs[i].AttributeType.FullName == "System.STAThreadAttribute")
                        {
                            hasStaEntryPoint = true;
                            break;
                        }
                    }
                }
            }
        }

        public static void InspectBuiltAssembly(string exePath, out string[] refNames, out string runtimeVersion, out bool hasStaEntryPoint)
        {
            AppDomain dom = AppDomain.CreateDomain("ROInspect_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                var inspector = (AssemblyInspector)dom.CreateInstanceAndUnwrap(
                    typeof(AssemblyInspector).Assembly.FullName,
                    typeof(AssemblyInspector).FullName);
                inspector.Inspect(exePath, out refNames, out runtimeVersion, out hasStaEntryPoint);
            }
            finally
            {
                AppDomain.Unload(dom);
            }
        }
    }

    public static class UiAuditHelper
    {
        public static void AuditSettingsForm(SettingsForm form, Bitmap rendered, bool allowVerticalScroll, string label)
        {
            Assert.NotNull(form, label + ": form is null.");
            Assert.NotNull(rendered, label + ": rendered bitmap is null.");

            var errors = new List<string>();

            // 1 & 2: Sibling overlaps and parent-bounds clipping
            AuditContainerGeometry(form, allowVerticalScroll, errors);

            // 3, 4, 5: Typography truncation, UseMnemonic == false on &, zero emojis/Arabic
            AuditControlsRecursive(form, errors);

            // 6: Right-edge alignment & dead-space check (check unscaled layout; scaled DPI checks geometry/overlap/clipping)
            if (!allowVerticalScroll)
            {
                AuditAlignmentAndDeadSpace(form, errors);
            }

            // 7: Dark theme surface luminance & contrast + closed ComboBox/ListBox pixel check
            AuditDarkThemeAndContrast(form, rendered, errors);

            if (errors.Count > 0)
            {
                Assert.Fail(label + " failed UI audit (" + errors.Count + " issues): " + string.Join(" | ", errors.ToArray()));
            }
        }

        public static void AuditTrayMenu(ContextMenuStrip menu, Bitmap rendered, string label)
        {
            Assert.NotNull(menu, label + ": menu is null.");
            Assert.NotNull(rendered, label + ": rendered bitmap is null.");

            var errors = new List<string>();

            if (RelativeLuminance(menu.BackColor) >= 0.20)
            {
                errors.Add("ContextMenuStrip BackColor is not dark (L=" + RelativeLuminance(menu.BackColor).ToString("F3") + ")");
            }

            // Sample rendered pixels in menu background
            int darkSamples = 0;
            int totalSamples = 0;
            int stepX = Math.Max(1, rendered.Width / 8);
            int stepY = Math.Max(1, rendered.Height / 10);
            for (int y = 4; y < rendered.Height - 4; y += stepY)
            {
                Color c = rendered.GetPixel(Math.Min(rendered.Width - 3, 6), y);
                totalSamples++;
                if (RelativeLuminance(c) < 0.25) darkSamples++;
            }
            if (totalSamples > 0 && darkSamples < (totalSamples * 2) / 3)
            {
                errors.Add("Rendered ContextMenuStrip background is not dark across sampled strip.");
            }

            for (int i = 0; i < menu.Items.Count; i++)
            {
                ToolStripItem item = menu.Items[i];
                if (item is ToolStripSeparator) continue;
                string txt = item.Text ?? "";
                CheckCleanEnglishText(txt, "TrayMenuItem[" + i + "]", errors);

                // Check unescaped single & in dynamic menu text
                if (HasUnescapedMnemonicAmpersand(txt))
                {
                    errors.Add("TrayMenuItem '" + txt + "' contains unescaped '&' mnemonic.");
                }

                if (!string.IsNullOrEmpty(txt))
                {
                    Size measured = TextRenderer.MeasureText(txt, item.Font, Size.Empty, TextFormatFlags.NoPrefix);
                    if (measured.Width > item.Width - 16)
                    {
                        errors.Add("TrayMenuItem text truncated: '" + txt + "' measured=" + measured.Width + " itemWidth=" + item.Width);
                    }
                    double ratio = ContrastRatio(item.ForeColor, menu.BackColor);
                    double minRatio = item.Enabled ? 4.5 : 3.0;
                    if (ratio < minRatio)
                    {
                        errors.Add("TrayMenuItem '" + txt + "' low contrast ratio=" + ratio.ToString("F2"));
                    }
                }
            }

            if (errors.Count > 0)
            {
                Assert.Fail(label + " failed Tray Menu audit (" + errors.Count + " issues): " + string.Join(" | ", errors.ToArray()));
            }
        }

        public static void AuditPngFile(string path)
        {
            AuditPngFile(path, 5000, 200, 100);
        }

        public static void AuditPngFile(string path, int minBytes, int minWidth, int minHeight)
        {
            Assert.True(File.Exists(path), "Expected PNG file to exist: " + path);
            var info = new FileInfo(path);
            Assert.GreaterThan(info.Length, minBytes, "PNG file too small (" + info.Length + " bytes): " + path);

            using (var bmp = new Bitmap(path))
            {
                Assert.GreaterThanOrEqual(bmp.Width, minWidth, "PNG width too small: " + path);
                Assert.GreaterThanOrEqual(bmp.Height, minHeight, "PNG height too small: " + path);

                var colors = new HashSet<int>();
                int stepX = Math.Max(1, bmp.Width / 24);
                int stepY = Math.Max(1, bmp.Height / 24);
                for (int x = 0; x < bmp.Width; x += stepX)
                {
                    for (int y = 0; y < bmp.Height; y += stepY)
                    {
                        colors.Add(bmp.GetPixel(x, y).ToArgb());
                    }
                }
                Assert.GreaterThan(colors.Count, 10, "PNG lacks visual pixel variance (colors=" + colors.Count + "): " + path);
            }
        }

        private static void AuditContainerGeometry(Control container, bool allowVerticalScroll, List<string> errors)
        {
            var visibleChildren = new List<Control>();
            foreach (Control c in container.Controls)
            {
                if (!c.Visible) continue;
                if (c.Width <= 0 || c.Height <= 0) continue;
                visibleChildren.Add(c);
            }

            bool isScrollable = false;
            var sc = container as ScrollableControl;
            if (sc != null && sc.AutoScroll && allowVerticalScroll)
            {
                isScrollable = true;
            }

            for (int i = 0; i < visibleChildren.Count; i++)
            {
                Control c = visibleChildren[i];

                if (c.Left < 0 || c.Top < 0 || c.Right > container.ClientSize.Width)
                {
                    errors.Add(string.Format("Clipped horizontally: {0} ({1}) bounds={2} parentClient={3}",
                        DescribeControl(c), DescribeControl(container), c.Bounds, container.ClientSize));
                }

                if (!isScrollable && c.Bottom > container.ClientSize.Height)
                {
                    errors.Add(string.Format("Clipped vertically: {0} ({1}) bounds={2} parentClient={3}",
                        DescribeControl(c), DescribeControl(container), c.Bounds, container.ClientSize));
                }

                for (int j = i + 1; j < visibleChildren.Count; j++)
                {
                    Control other = visibleChildren[j];
                    if (c.Bounds.IntersectsWith(other.Bounds))
                    {
                        errors.Add(string.Format("Sibling overlap in {0}: {1} {2} vs {3} {4}",
                            DescribeControl(container), DescribeControl(c), c.Bounds, DescribeControl(other), other.Bounds));
                    }
                }

                if (c.HasChildren && !(c is ComboBox) && !(c is ListBox) && !(c is TextBox))
                {
                    AuditContainerGeometry(c, allowVerticalScroll, errors);
                }
            }
        }

        private static void AuditControlsRecursive(Control root, List<string> errors)
        {
            foreach (Control c in root.Controls)
            {
                if (!c.Visible) continue;

                string txt = c.Text ?? "";
                if (!(c is TextBox) && !(c is ComboBox) && !(c is ListBox))
                {
                    CheckCleanEnglishText(txt, DescribeControl(c), errors);
                }

                // Mnemonic check on Label / ButtonBase containing &
                if (txt.Contains("&"))
                {
                    var lbl = c as Label;
                    if (lbl != null && lbl.UseMnemonic)
                    {
                        errors.Add("Label '" + DescribeControl(c) + "' has '&' without UseMnemonic=false.");
                    }
                    var btn = c as ButtonBase;
                    if (btn != null && btn.UseMnemonic)
                    {
                        errors.Add("ButtonBase '" + DescribeControl(c) + "' has '&' without UseMnemonic=false.");
                    }
                }

                // Typography truncation check for Label, Button, CheckBox, RadioButton
                if ((c is Label || c is Button || c is CheckBox || c is RadioButton) && !string.IsNullOrEmpty(txt))
                {
                    int availW = Math.Max(1, c.Width - c.Padding.Horizontal);
                    Size wrapped = MeasureControlText(c, txt, new Size(availW, int.MaxValue), true);
                    if (wrapped.Height + c.Padding.Vertical > c.Height + 2)
                    {
                        errors.Add(string.Format("Vertical text overflow on {0}: measuredH={1}+padV({2}) > ctrlH={3}",
                            DescribeControl(c), wrapped.Height, c.Padding.Vertical, c.Height));
                    }

                    bool isAutoEllipsis = (c is Label) && ((Label)c).AutoEllipsis;
                    if (!isAutoEllipsis)
                    {
                        int singleLineH = MeasureControlText(c, "Ag", Size.Empty, false).Height;
                        if (c.Height <= singleLineH * 2 + 4 && !txt.Contains("\n"))
                        {
                            Size single = MeasureControlText(c, txt, Size.Empty, false);
                            int extraChrome = (c is CheckBox || c is RadioButton) ? 20 : (c is Button ? 4 : 0);
                            int availCtrlW = (c is Label) ? Math.Max(1, c.Width - c.Padding.Horizontal) : c.Width;
                            if (single.Width + extraChrome > availCtrlW + 2)
                            {
                                errors.Add(string.Format("Horizontal text truncation on {0}: measuredW={1}+chrome({2}) > ctrlW={3}",
                                    DescribeControl(c), single.Width, extraChrome, availCtrlW));
                            }
                        }
                    }
                }

                if (c is ListBox)
                {
                    var lb = (ListBox)c;
                    for (int i = 0; i < lb.Items.Count; i++)
                    {
                        CheckCleanEnglishText(lb.Items[i] != null ? lb.Items[i].ToString() : "", "ListBoxItem[" + i + "]", errors);
                    }
                }
                else if (c is ComboBox)
                {
                    var cb = (ComboBox)c;
                    for (int i = 0; i < cb.Items.Count; i++)
                    {
                        CheckCleanEnglishText(cb.Items[i] != null ? cb.Items[i].ToString() : "", "ComboBoxItem[" + i + "]", errors);
                    }
                }

                if (c.HasChildren)
                {
                    AuditControlsRecursive(c, errors);
                }
            }
        }

        private static Size MeasureControlText(Control c, string txt, Size proposed, bool wordBreak)
        {
            bool useGdiPlus = (c is Label && ((Label)c).UseCompatibleTextRendering) ||
                              (c is ButtonBase && ((ButtonBase)c).UseCompatibleTextRendering);
            if (useGdiPlus)
            {
                using (var bmp = new Bitmap(1, 1))
                using (Graphics g = Graphics.FromImage(bmp))
                using (var sf = new StringFormat(StringFormat.GenericDefault))
                {
                    sf.HotkeyPrefix = System.Drawing.Text.HotkeyPrefix.None;
                    if (!wordBreak)
                    {
                        sf.FormatFlags |= StringFormatFlags.NoWrap;
                    }
                    SizeF sz = (wordBreak && proposed.Width > 0)
                        ? g.MeasureString(txt, c.Font, proposed.Width, sf)
                        : g.MeasureString(txt, c.Font, new PointF(0, 0), sf);
                    return new Size((int)Math.Ceiling(sz.Width), (int)Math.Ceiling(sz.Height));
                }
            }

            TextFormatFlags flags = TextFormatFlags.NoPrefix;
            if (wordBreak)
            {
                flags |= TextFormatFlags.WordBreak;
            }
            return TextRenderer.MeasureText(txt, c.Font, proposed, flags);
        }

        private static void AuditAlignmentAndDeadSpace(SettingsForm form, List<string> errors)
        {
            // Check right-edge alignment among primary right-aligned buttons/combos in form coordinates
            var rightAlignTargets = new List<Control>();
            string[] names = new string[] { "btnSave", "btnCancel", "btnRefresh", "btnAddKeyword", "comboDefaultDevice" };
            for (int i = 0; i < names.Length; i++)
            {
                Control ctrl = TestSeam.FindControlByName(form, names[i]);
                if (ctrl != null && ctrl.Visible)
                {
                    rightAlignTargets.Add(ctrl);
                }
            }

            // Check footer right edge vs content right edge when M2 named controls exist
            Control btnCancel = TestSeam.FindControlByName(form, "btnCancel");
            Control comboDefault = TestSeam.FindControlByName(form, "comboDefaultDevice");
            if (btnCancel != null && comboDefault != null && btnCancel.Visible && comboDefault.Visible)
            {
                int cancelRight = ToFormBounds(form, btnCancel).Right;
                int comboRight = ToFormBounds(form, comboDefault).Right;
                // Allow btnRefresh or right-most action button to match card right edge; check footer right aligns cleanly
                Control btnRefresh = TestSeam.FindControlByName(form, "btnRefresh");
                int contentRight = (btnRefresh != null && btnRefresh.Visible)
                    ? Math.Max(comboRight, ToFormBounds(form, btnRefresh).Right)
                    : comboRight;

                if (Math.Abs(cancelRight - contentRight) > 8)
                {
                    errors.Add(string.Format("Right-edge misalignment: btnCancel.Right={0} vs contentRight={1}",
                        cancelRight, contentRight));
                }
            }

            // Check bottom dead-space inside non-docked main content panel
            foreach (Control c in form.Controls)
            {
                if (c is Panel && c.Dock == DockStyle.None && c.Visible && c.Height > 250)
                {
                    int maxBottom = 0;
                    foreach (Control child in c.Controls)
                    {
                        if (child.Visible && child.Bottom > maxBottom)
                        {
                            maxBottom = child.Bottom;
                        }
                    }
                    int deadSpace = c.ClientSize.Height - maxBottom;
                    if (deadSpace > 48)
                    {
                        errors.Add(string.Format("Excessive bottom dead space in mainPanel: {0}px (max allowed 48px)", deadSpace));
                    }
                }
            }
        }

        private static void AuditDarkThemeAndContrast(SettingsForm form, Bitmap rendered, List<string> errors)
        {
            if (RelativeLuminance(form.BackColor) >= 0.20)
            {
                errors.Add("Form BackColor is not dark (L=" + RelativeLuminance(form.BackColor).ToString("F3") + ")");
            }

            AuditContainerLuminanceAndContrast(form, form, rendered, errors);
        }

        private static void AuditContainerLuminanceAndContrast(Form form, Control parent, Bitmap rendered, List<string> errors)
        {
            foreach (Control c in parent.Controls)
            {
                if (!c.Visible) continue;

                if (c is Panel || c is ListBox || c is ComboBox || c is TextBox)
                {
                    double bgL = RelativeLuminance(c.BackColor);
                    if (bgL >= 0.20)
                    {
                        errors.Add(string.Format("Control {0} BackColor is not dark (L={1:F3})", DescribeControl(c), bgL));
                    }
                }

                if (c is ComboBox || c is ListBox)
                {
                    if (c is ComboBox)
                    {
                        var cb = (ComboBox)c;
                        if (cb.DrawMode == DrawMode.Normal)
                        {
                            errors.Add("ComboBox '" + DescribeControl(c) + "' uses DrawMode.Normal (causes white native Windows box).");
                        }
                    }

                    Rectangle rect = ToFormBounds(form, c);
                    int sampleY = rect.Top + rect.Height / 2;
                    int xStart = rect.Left + 10;
                    int xEnd = rect.Right - 30;
                    if (xEnd > xStart && sampleY >= 0 && sampleY < rendered.Height)
                    {
                        double sumL = 0;
                        int count = 0;
                        int step = Math.Max(4, (xEnd - xStart) / 8);
                        for (int x = Math.Max(0, xStart); x <= Math.Min(rendered.Width - 1, xEnd); x += step)
                        {
                            sumL += RelativeLuminance(rendered.GetPixel(x, sampleY));
                            count++;
                        }
                        if (count > 0 && (sumL / count) >= 0.25)
                        {
                            errors.Add(string.Format("Rendered interior of {0} is too bright (avg L={1:F3} >= 0.25)",
                                DescribeControl(c), sumL / count));
                        }
                    }
                }

                if ((c is Label || c is CheckBox || c is Button) && !string.IsNullOrEmpty(c.Text))
                {
                    Color bg = EffectiveBackColor(c);
                    double ratio = ContrastRatio(c.ForeColor, bg);
                    double minRatio = (c is Label && c.Font.Size < 9.0f) ? 3.0 : 4.5;
                    if (c is Label && c.Font.Size >= 12.0f) minRatio = 3.0;
                    if (ratio < minRatio)
                    {
                        errors.Add(string.Format("Low contrast on {0}: Fore={1} Bg={2} ratio={3:F2} < {4:F1}",
                            DescribeControl(c), c.ForeColor, bg, ratio, minRatio));
                    }
                }

                if (c.HasChildren)
                {
                    AuditContainerLuminanceAndContrast(form, c, rendered, errors);
                }
            }
        }

        public static void CheckCleanEnglishText(string text, string owner, List<string> errors)
        {
            if (string.IsNullOrEmpty(text)) return;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (char.IsSurrogate(ch))
                {
                    errors.Add(owner + " contains surrogate/emoji character.");
                    return;
                }
                if ((ch >= 0x2600 && ch <= 0x27BF))
                {
                    errors.Add(string.Format("{0} contains dingbat/emoji char U+{1:X4}.", owner, (int)ch));
                    return;
                }
                if (ch >= 0x0600 && ch <= 0x06FF)
                {
                    errors.Add(owner + " contains Arabic script character.");
                    return;
                }
            }
        }

        private static bool HasUnescapedMnemonicAmpersand(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '&')
                {
                    if (i + 1 < text.Length && text[i + 1] == '&')
                    {
                        i++;
                    }
                    else
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static Rectangle ToFormBounds(Form form, Control c)
        {
            if (c == form || c.Parent == null) return c.Bounds;
            Point screenTopLeft = c.Parent.PointToScreen(c.Location);
            Point formTopLeft = form.PointToClient(screenTopLeft);
            return new Rectangle(formTopLeft, c.Size);
        }

        private static Color EffectiveBackColor(Control c)
        {
            Control cur = c;
            while (cur != null)
            {
                if (cur.BackColor != Color.Transparent && cur.BackColor.A == 255)
                {
                    return cur.BackColor;
                }
                cur = cur.Parent;
            }
            return Color.Black;
        }

        private static string DescribeControl(Control c)
        {
            if (c == null) return "null";
            string id = !string.IsNullOrEmpty(c.Name) ? c.Name : c.GetType().Name;
            string preview = (c.Text ?? "").Replace("\r", "").Replace("\n", " ");
            if (preview.Length > 24) preview = preview.Substring(0, 24) + "...";
            return string.IsNullOrEmpty(preview) ? id : (id + "(\"" + preview + "\")");
        }

        public static double RelativeLuminance(Color c)
        {
            double r = Linearize(c.R / 255.0);
            double g = Linearize(c.G / 255.0);
            double b = Linearize(c.B / 255.0);
            return 0.2126 * r + 0.7152 * g + 0.0722 * b;
        }

        public static double ContrastRatio(Color a, Color b)
        {
            double l1 = RelativeLuminance(a);
            double l2 = RelativeLuminance(b);
            double light = Math.Max(l1, l2);
            double dark = Math.Min(l1, l2);
            return (light + 0.05) / (dark + 0.05);
        }

        private static double Linearize(double channel)
        {
            return channel <= 0.03928
                ? (channel / 12.92)
                : Math.Pow((channel + 0.055) / 1.055, 2.4);
        }
    }

    public static class TestDataFactory
    {
        public static AudioDeviceInfo Dev(string guid, int state, string name, string desc, string enumerator, string instanceId)
        {
            string id = guid.StartsWith("{0.0.0.00000000}.", StringComparison.OrdinalIgnoreCase)
                ? guid
                : "{0.0.0.00000000}." + guid;

            return new AudioDeviceInfo
            {
                Id = id,
                DeviceState = state,
                Name = name ?? "",
                Description = desc ?? "",
                EnumeratorName = enumerator ?? "",
                InstanceId = instanceId ?? ""
            };
        }

        public static List<AudioDeviceInfo> Build41EntryWindowsSnapshot()
        {
            return new List<AudioDeviceInfo>
            {
                Dev("{5913e21c-bb2e-411d-9464-89159d9e48d2}", 0x00000001, "BenQ RL2455", "NVIDIA High Definition Audio", "HDAUDIO", @"{1}.HDAUDIO\FUNC_01&VEN_10DE&DEV_009F&SUBSYS_10438818&REV_1001\5&347FFC40&0&0001"),
                Dev("{3f06e35d-3628-422c-ad46-0f6d39a186d2}", 0x00000001, "Headset Earphone", "HyperX Virtual Surround Sound", "USB", @"{1}.USB\VID_0951&PID_16A4&MI_00\7&3321D09B&0&0000"),
                Dev("{c80657aa-2f74-4cf9-af90-59a07f398d81}", 0x00000001, "KG241Q S", "NVIDIA High Definition Audio", "HDAUDIO", @"{1}.HDAUDIO\FUNC_01&VEN_10DE&DEV_009F&SUBSYS_10438818&REV_1001\5&347FFC40&0&0001"),
                Dev("{1e515d73-2e47-47fc-aa16-fef923083776}", 0x00000001, "SteelSeries Sonar - Chat", "SteelSeries Sonar Virtual Audio Device", "ROOT", @"{1}.ROOT\MEDIA\0000"),
                Dev("{9dc8b219-e660-48e5-b322-2e95bf8fdb7b}", 0x00000001, "SteelSeries Sonar - Gaming", "SteelSeries Sonar Virtual Audio Device", "ROOT", @"{1}.ROOT\MEDIA\0000"),
                Dev("{368cdd74-347a-4c03-8ff7-05893eae4d26}", 0x00000001, "SteelSeries Sonar - Media", "SteelSeries Sonar Virtual Audio Device", "ROOT", @"{1}.ROOT\MEDIA\0000"),
                Dev("{8def53b7-b873-4242-9d59-a9e7aa891fa2}", 0x00000001, "SteelSeries Sonar - Microphone", "SteelSeries Sonar Virtual Audio Device", "ROOT", @"{1}.ROOT\MEDIA\0000"),
                Dev("{4a0a5f8c-20ba-420e-b708-2ae078b63723}", 0x00000001, "SteelSeries Sonar - Stream", "SteelSeries Sonar Virtual Audio Device", "ROOT", @"{1}.ROOT\MEDIA\0000"),
                Dev("{2997a543-9626-4fbc-89cc-2dc1ec6c48a0}", 0x00000004, "BenQ RL2455", "HD Audio Driver for Display Audio", "HDAUDIO", @"{1}.HDAUDIO\SUBFUNC_01&VEN_8086&DEV_2816&NID_0001&SUBSYS_00000000&REV_1000\5&27045D5D&1&0002&00000013"),
                Dev("{7712d40c-fc43-4d10-ba3b-4d49425a2020}", 0x00000004, "BenQ RL2455", "NVIDIA High Definition Audio", "HDAUDIO", @"{1}.HDAUDIO\FUNC_01&VEN_10DE&DEV_009F&SUBSYS_10438818&REV_1001\5&347FFC40&0&0001"),
                Dev("{53ae8dba-9798-4ae6-879b-4684af990655}", 0x00000004, "Headphones", "TOZO-T6", "BTHENUM", @"{1}.BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_LOCALMFG&005D\7&2E9E88A3&0&58FCC62950F6_C00000000"),
                Dev("{f2233a29-58f6-4eaa-8d62-a83d7ca113f2}", 0x00000004, "Speakers", "DualSense Wireless Controller", "USB", @"{1}.USB\VID_054C&PID_0CE6&MI_00\6&349E4986&2&0000"),
                Dev("{0250c0cb-008b-4e17-bfde-9b6d9c03e4fc}", 0x00000004, "Speakers", "DualSense Wireless Controller", "USB", @"{1}.USB\VID_054C&PID_0CE6&MI_00\7&27EA8E90&2&0000"),
                Dev("{fa3aba92-3b74-40b6-89ff-4c3fa2da4327}", 0x00000004, "Speakers", "Echo-287", "BTHENUM", @"{1}.BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_LOCALMFG&005D\7&2E9E88A3&0&48785E4C606F_C00000000"),
                Dev("{da85146d-125b-49fc-a25e-37a3ada8f738}", 0x00000008, "Headphones", "soundcore  Q30", "BTHENUM", @"{1}.BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_LOCALMFG&005D\7&2E9E88A3&0&880E85761E42_C00000000"),
                Dev("{4780d444-804e-4ee0-9e43-84e8ae1ebc0d}", 0x00000008, "Headphones", "TOZO-T6", "BTHENUM", @"{1}.BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_VID&00010094_PID&0123\7&2E9E88A3&0&58FCC62950F6_C00000000"),
                Dev("{d89ef7cc-f777-4091-b1fe-a316a358b704}", 0x00000008, "Headset", "soundcore  Q30 Hands-Free", "BTHHFENUM", @"{1}.BTHHFENUM\BTHHFPAUDIO\8&32699933&0&97"),
                Dev("{34a5d18b-8ed6-4284-933f-990dc0d1ed45}", 0x00000008, "Headset", "TOZO-T6 Hands-Free", "BTHHFENUM", @"{1}.BTHHFENUM\BTHHFPAUDIO\8&2601C26B&2&97"),
                Dev("{d95af21f-28f5-45f9-93fb-708fa4919e57}", 0x00000008, "KG241Q S", "NVIDIA High Definition Audio", "HDAUDIO", @"{1}.HDAUDIO\FUNC_01&VEN_10DE&DEV_009F&SUBSYS_10438818&REV_1001\5&347FFC40&0&0001"),
                Dev("{1c608cd8-7b95-4c58-9334-baecef8202e0}", 0x00000008, "Realtek HD Audio 2nd output", "Realtek(R) Audio", "HDAUDIO", @"{1}.HDAUDIO\FUNC_01&VEN_10EC&DEV_0897&SUBSYS_14629D09&REV_1004\4&1809D7E5&0&0001"),
                Dev("{c04e693e-2867-40f8-b988-a640daae2fa2}", 0x00000008, "SAMSUNG", "NVIDIA High Definition Audio", "HDAUDIO", @"{1}.HDAUDIO\FUNC_01&VEN_10DE&DEV_009F&SUBSYS_10438818&REV_1001\5&347FFC40&0&0001"),
                Dev("{7f5cd00d-4f15-45b2-99b8-99c43704b15b}", 0x00000008, "Speakers", "2saleh1 Hands-Free HF Audio", "BTHHFENUM", @"{1}.BTHHFENUM\BTHHFPAUDIO\8&3986C918&1&97"),
                Dev("{d8ea9814-a222-42ea-a545-ecc51eb93066}", 0x00000008, "Speakers", "Echo-287", "BTHENUM", @"{1}.BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_VID&00010171_PID&02C0\7&2E9E88A3&0&48785E4C606F_C00000000"),
                Dev("{da80c0bd-d302-483a-b7d8-a512af1494f1}", 0x00000008, "Speakers", "iPhoneS Hands-Free HF Audio", "BTHHFENUM", @"{1}.BTHHFENUM\BTHHFPAUDIO\8&73134BB&0&97"),
                Dev("{f2b17a41-62a2-4023-879c-c3b1174af0ec}", 0x00000008, "Speakers", "Realtek(R) Audio", "HDAUDIO", @"{1}.HDAUDIO\FUNC_01&VEN_10EC&DEV_0897&SUBSYS_14629D09&REV_1004\4&1809D7E5&0&0001"),
                Dev("{72d24a10-b18e-4e08-a173-92769d708170}", 0x10000001, "SteelSeries Sonar - Aux", "SteelSeries Sonar Virtual Audio Device", "ROOT", @"{1}.ROOT\MEDIA\0000"),
                Dev("{a87bbb53-8a3f-448c-abd4-fa9911ad9799}", 0x20000004, "BenQ RL2455", "NVIDIA High Definition Audio", "HDAUDIO", @"{1}.HDAUDIO\FUNC_01&VEN_10DE&DEV_009F&SUBSYS_10438818&REV_1001\5&347FFC40&0&0001"),
                Dev("{25f81a24-8331-44fa-844b-d65b4615ac7e}", 0x20000004, "BenQ RL2455", "NVIDIA High Definition Audio", "HDAUDIO", @"{1}.HDAUDIO\FUNC_01&VEN_10DE&DEV_009F&SUBSYS_10438818&REV_1001\5&347FFC40&0&0001"),
                Dev("{1ce848a9-c9c0-46a1-99bc-39441d19cecd}", 0x20000004, "KG241Q S", "NVIDIA High Definition Audio", "HDAUDIO", @"{1}.HDAUDIO\FUNC_01&VEN_10DE&DEV_009F&SUBSYS_10438818&REV_1001\5&347FFC40&0&0001"),
                Dev("{6b29de90-68b4-44fe-9c96-de88503eca57}", 0x20000004, "SAMSUNG", "NVIDIA High Definition Audio", "HDAUDIO", @"{1}.HDAUDIO\FUNC_01&VEN_10DE&DEV_009F&SUBSYS_10438818&REV_1001\5&347FFC40&0&0001"),
                Dev("{e63ea230-ecbc-483d-9cc7-059d9a1a6bd1}", 0x20000004, "SAMSUNG", "NVIDIA High Definition Audio", "HDAUDIO", @"{1}.HDAUDIO\FUNC_01&VEN_10DE&DEV_009F&SUBSYS_10438818&REV_1001\5&347FFC40&0&0001"),
                Dev("{2b26e701-0854-449a-b27f-3130e8ea8049}", 0x20000004, "Speakers", "NVIDIA Broadcast", "ROOT", @"{1}.ROOT\UNNAMED_DEVICE\0003"),
                Dev("{d0ceabfa-1969-4536-bd9e-0a19d6dc0fb7}", 0x22000004, "Digital Audio (HDMI)", "High Definition Audio Device", "HDAUDIO", @"{1}.HDAUDIO\FUNC_01&VEN_10DE&DEV_009F&SUBSYS_10438818&REV_1001\5&347FFC40&0&0001"),
                Dev("{8586c37e-79b7-4a43-bc3e-8a7a4003cabd}", 0x22000004, "Digital Audio (HDMI)", "High Definition Audio Device", "HDAUDIO", @"{1}.HDAUDIO\FUNC_01&VEN_10DE&DEV_009F&SUBSYS_10438818&REV_1001\5&347FFC40&0&0001"),
                Dev("{2baed245-59f0-472d-b396-df5d964157f3}", 0x22000004, "Digital Audio (HDMI)", "High Definition Audio Device", "HDAUDIO", @"{1}.HDAUDIO\FUNC_01&VEN_10DE&DEV_009F&SUBSYS_10438818&REV_1001\5&347FFC40&0&0001"),
                Dev("{6234bcfb-eef3-4b57-99f8-10c071095e6f}", 0x22000004, "Digital Audio (HDMI)", "High Definition Audio Device", "HDAUDIO", @"{1}.HDAUDIO\FUNC_01&VEN_10DE&DEV_009F&SUBSYS_10438818&REV_1001\5&347FFC40&0&0001"),
                Dev("{9282f3b1-9e97-4c77-af4b-589d49280b8c}", 0x22000004, "Digital Audio (HDMI)", "High Definition Audio Device", "HDAUDIO", @"{1}.HDAUDIO\FUNC_01&VEN_8086&DEV_2816&SUBSYS_80860101&REV_1000\4&1809D7E5&0&0201"),
                Dev("{85a8be85-d5f7-4750-b6ef-8c50cc170d53}", 0x22000004, "Headphones", "High Definition Audio Device", "HDAUDIO", @"{1}.HDAUDIO\FUNC_01&VEN_10EC&DEV_0897&SUBSYS_14629D09&REV_1004\4&1809D7E5&0&0001"),
                Dev("{23a2c51e-c759-43fd-ae43-9f0f0f32592d}", 0x22000004, "Speakers", "High Definition Audio Device", "HDAUDIO", @"{1}.HDAUDIO\FUNC_01&VEN_10EC&DEV_0897&SUBSYS_14629D09&REV_1004\4&1809D7E5&0&0001"),
                Dev("{f7e1ff96-9745-4fe2-921e-33332967a7bb}", 0x32000004, "Internal AUX Jack", "High Definition Audio Device", "HDAUDIO", @"{1}.HDAUDIO\FUNC_01&VEN_10EC&DEV_0897&SUBSYS_14629D09&REV_1004\4&1809D7E5&0&0001"),
                Dev("{0ebe54cd-b98f-4ba1-909f-94d955d1b873}", 0x32000004, "Internal AUX Jack", "High Definition Audio Device", "HDAUDIO", @"{1}.HDAUDIO\FUNC_01&VEN_10EC&DEV_0897&SUBSYS_14629D09&REV_1004\4&1809D7E5&0&0001")
            };
        }
    }
}
