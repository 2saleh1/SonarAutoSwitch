using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace SonarAutoSwitch
{
    static class Program
    {
        private const string MutexName = "Local\\SonarAutoSwitch_SingleInstance_Mutex";
        public const string EventName = "Local\\SonarAutoSwitch_ShowSettings_Event";

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(int dwProcessId);

        public static bool IsSilentArgument(string[] args)
        {
            if (args == null || args.Length == 0)
            {
                return false;
            }

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (string.IsNullOrWhiteSpace(arg))
                {
                    continue;
                }

                string trimmed = arg.Trim();
                if (string.Equals(trimmed, "--silent", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(trimmed, "-silent", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(trimmed, "/silent", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(trimmed, "silent", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        [STAThread]
        static void Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                SonarClient.Log("Unhandled exception: " + e.ExceptionObject);
            };
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                SonarClient.Log("Thread exception: " + e.Exception.Message);
            };

            try
            {
                SetProcessDPIAware();
            }
            catch { }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool createdNew;
            using (Mutex mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    SignalRunningInstance();
                    return;
                }

                AppConfig config = AppConfig.Load();
                SonarClient.Log("=== SonarAutoSwitch Started ===");

                EnsureStartupShortcutIfEnabled(config);

                bool silent = IsSilentArgument(args);
                SonarClient.Log(string.Format("Program Main - createdNew={0}, silent={1}", createdNew, silent));

                using (var appContext = new SonarAppContext(config, silent))
                {
                    Application.Run(appContext);
                }
                SonarClient.Log("Program Main - Application.Run ended");
            }
        }

        private static void SignalRunningInstance()
        {
            try
            {
                using (Process current = Process.GetCurrentProcess())
                {
                    Process[] processes = Process.GetProcessesByName(current.ProcessName);
                    if (processes != null)
                    {
                        try
                        {
                            bool granted = false;
                            for (int i = 0; i < processes.Length; i++)
                            {
                                Process proc = processes[i];
                                if (proc == null) continue;
                                if (!granted && proc.Id != current.Id)
                                {
                                    AllowSetForegroundWindow(proc.Id);
                                    granted = true;
                                }
                            }
                        }
                        finally
                        {
                            for (int i = 0; i < processes.Length; i++)
                            {
                                if (processes[i] != null)
                                {
                                    processes[i].Dispose();
                                }
                            }
                        }
                    }
                }

                using (EventWaitHandle evt = EventWaitHandle.OpenExisting(EventName))
                {
                    evt.Set();
                }
            }
            catch (Exception ex)
            {
                SonarClient.Log("Error signaling running instance: " + ex.Message);
            }
        }

        private static void EnsureStartupShortcutIfEnabled(AppConfig config)
        {
            if (config == null || !config.AutoStartWithWindows)
            {
                return;
            }

            string configDirOverride = Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR");
            if (!string.IsNullOrWhiteSpace(configDirOverride))
            {
                return;
            }

            try
            {
                string startupPath = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
                string lnkPath = Path.Combine(startupPath, "SonarAutoSwitch.lnk");
                if (!File.Exists(lnkPath))
                {
                    SettingsForm.CreateShortcut(lnkPath, Application.ExecutablePath, "--silent");
                }
            }
            catch { }
        }
    }
}
