using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;

namespace SSTrack
{
    public sealed class AppStartupOptions
    {
        public string DataDir;
        public string InstanceKey;
        public bool AutoStart;
        public bool ShowPopup;
        public bool ShowSettings;
        public bool Quit;
        public bool Quiet;
        public bool NoHotkey;
        public bool Debug;
        public bool DebugTrayMenu;

        public static AppStartupOptions Parse(string[] args)
        {
            AppStartupOptions o = new AppStartupOptions();
            if (args == null) return o;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i] ?? string.Empty;
                string value = null;
                int eq = a.IndexOf('=');
                string key = eq >= 0 ? a.Substring(0, eq) : a;
                if (eq >= 0) value = a.Substring(eq + 1);
                switch (key.ToLowerInvariant())
                {
                    case "--autostart": o.AutoStart = true; break;
                    case "--popup":
                    case "--show": o.ShowPopup = true; break;
                    case "--settings": o.ShowSettings = true; break;
                    case "--quit": o.Quit = true; break;
                    case "--quiet": o.Quiet = true; break;
                    case "--no-hotkey": o.NoHotkey = true; break;
                    case "--debug": o.Debug = true; break;
                    case "--debug-tray-menu": o.DebugTrayMenu = true; break;
                    case "--data-dir":
                        if (value == null && i + 1 < args.Length) value = args[++i];
                        o.DataDir = value == null ? null : value.Trim().Trim('"');
                        break;
                    case "--instance":
                        if (value == null && i + 1 < args.Length) value = args[++i];
                        o.InstanceKey = value == null ? null : value.Trim().Trim('"');
                        break;
                }
            }
            return o;
        }
    }

    internal static class Diag
    {
        private static readonly object Sync = new object();
        private static bool _enabled;
        private static string _path;

        public static void Init(string path, bool enabled)
        {
            _enabled = enabled;
            _path = path;
            if (!enabled) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, "SSTrack debug log " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + Environment.NewLine, Encoding.UTF8);
            }
            catch (Exception) { _enabled = false; }
        }

        public static void Log(string message)
        {
            if (!_enabled) return;
            try
            {
                lock (Sync) File.AppendAllText(_path, DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + Environment.NewLine, Encoding.UTF8);
            }
            catch (Exception) { }
        }

        public static void LogException(string context, Exception ex)
        {
            if (!_enabled) return;
            Log("EXCEPTION " + context + ": " + ex);
        }
    }

    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            AppStartupOptions opts = AppStartupOptions.Parse(args);
            string dataDir;
            try
            {
                dataDir = string.IsNullOrEmpty(opts.DataDir) ? HistoryStore.DefaultDataDir : Path.GetFullPath(opts.DataDir);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Invalid data folder:\n\n" + ex.Message, "SSTrack", MessageBoxButton.OK, MessageBoxImage.Error);
                return 2;
            }

            bool debug = opts.Debug || string.Equals(Environment.GetEnvironmentVariable("SSTRACK_DEBUG"), "1", StringComparison.Ordinal);
            Diag.Init(Path.Combine(dataDir, "debug.log"), debug);
            Diag.Log("Starting. dataDir=" + dataDir + " autostart=" + opts.AutoStart + " popup=" + opts.ShowPopup + " settings=" + opts.ShowSettings + " quit=" + opts.Quit);

            string key = ComputeInstanceKey(dataDir, opts.InstanceKey, string.IsNullOrEmpty(opts.DataDir) && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SSTRACK_DATA_DIR")));
            string baseName = "Local\\SSTrack." + key;
            string mutexName = baseName + ".Mutex";
            string showName = baseName + ".Show";
            string settingsName = baseName + ".Settings";
            string quitName = baseName + ".Quit";

            bool createdNew;
            using (Mutex mutex = new Mutex(true, mutexName, out createdNew))
            {
                if (!createdNew)
                {
                    // Another instance owns this data folder. Forward the request to it and exit.
                    if (opts.Quit)
                    {
                        Diag.Log("Forwarding quit to running instance");
                        bool signaled = SignalEvent(quitName);
                        WaitForMutexRelease(mutexName, signaled ? 5000 : 0);
                    }
                    else if (opts.ShowSettings)
                    {
                        Diag.Log("Forwarding settings request to running instance");
                        if (!SignalEvent(settingsName)) SignalEvent(showName);
                    }
                    else
                    {
                        Diag.Log("Forwarding show-popup request to running instance");
                        SignalEvent(showName);
                    }
                    return 0;
                }

                if (opts.Quit)
                {
                    // Nothing was running.
                    try { mutex.ReleaseMutex(); } catch (Exception) { }
                    return 0;
                }

                EventWaitHandle showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, showName);
                EventWaitHandle settingsEvent = new EventWaitHandle(false, EventResetMode.AutoReset, settingsName);
                EventWaitHandle quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, quitName);
                RegisteredWaitHandle showWait = null, settingsWait = null, quitWait = null;
                int exitCode = 0;
                try
                {
                    SSTrackApp app = new SSTrackApp(opts, dataDir);
                    app.DispatcherUnhandledException += delegate(object s, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
                    {
                        Diag.LogException("DispatcherUnhandledException", e.Exception);
                        e.Handled = true;
                        MessageBox.Show("SSTrack hit an unexpected error:\n\n" + e.Exception.Message, "SSTrack", MessageBoxButton.OK, MessageBoxImage.Warning);
                    };
                    AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
                    {
                        Diag.LogException("AppDomain.UnhandledException", e.ExceptionObject as Exception);
                    };

                    showWait = ThreadPool.RegisterWaitForSingleObject(showEvent, delegate { app.PostShowPopup(); }, null, Timeout.Infinite, false);
                    settingsWait = ThreadPool.RegisterWaitForSingleObject(settingsEvent, delegate { app.PostShowSettings(); }, null, Timeout.Infinite, false);
                    quitWait = ThreadPool.RegisterWaitForSingleObject(quitEvent, delegate { app.PostQuit(); }, null, Timeout.Infinite, false);

                    exitCode = app.Run();
                }
                catch (Exception ex)
                {
                    Diag.LogException("Program.Main", ex);
                    MessageBox.Show("SSTrack couldn't start:\n\n" + ex.Message, "SSTrack", MessageBoxButton.OK, MessageBoxImage.Error);
                    exitCode = 1;
                }
                finally
                {
                    try { if (showWait != null) showWait.Unregister(null); } catch (Exception) { }
                    try { if (settingsWait != null) settingsWait.Unregister(null); } catch (Exception) { }
                    try { if (quitWait != null) quitWait.Unregister(null); } catch (Exception) { }
                    try { showEvent.Dispose(); } catch (Exception) { }
                    try { settingsEvent.Dispose(); } catch (Exception) { }
                    try { quitEvent.Dispose(); } catch (Exception) { }
                    try { mutex.ReleaseMutex(); } catch (Exception) { }
                }
                Diag.Log("Exited with code " + exitCode);
                return exitCode;
            }
        }

        private static string ComputeInstanceKey(string dataDir, string explicitKey, bool isDefaultDir)
        {
            if (!string.IsNullOrEmpty(explicitKey))
            {
                StringBuilder sb = new StringBuilder();
                foreach (char c in explicitKey)
                {
                    if (char.IsLetterOrDigit(c) || c == '_' || c == '-') sb.Append(c);
                    if (sb.Length >= 24) break;
                }
                if (sb.Length > 0) return sb.ToString();
            }
            if (isDefaultDir) return "Default";
            string normalized = Path.GetFullPath(dataDir).TrimEnd('\\', '/').ToLowerInvariant();
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(normalized));
                StringBuilder hex = new StringBuilder();
                for (int i = 0; i < 8; i++) hex.Append(hash[i].ToString("x2"));
                return hex.ToString();
            }
        }

        private static bool SignalEvent(string name)
        {
            for (int attempt = 0; attempt < 20; attempt++)
            {
                try
                {
                    using (EventWaitHandle ev = EventWaitHandle.OpenExisting(name))
                    {
                        ev.Set();
                        return true;
                    }
                }
                catch (WaitHandleCannotBeOpenedException)
                {
                    Thread.Sleep(40);
                }
                catch (Exception)
                {
                    return false;
                }
            }
            return false;
        }

        private static void WaitForMutexRelease(string mutexName, int timeoutMs)
        {
            if (timeoutMs <= 0) return;
            try
            {
                using (Mutex existing = Mutex.OpenExisting(mutexName))
                {
                    bool acquired = false;
                    try { acquired = existing.WaitOne(timeoutMs); }
                    catch (AbandonedMutexException) { acquired = true; }
                    if (acquired)
                    {
                        try { existing.ReleaseMutex(); } catch (Exception) { }
                    }
                }
            }
            catch (Exception) { }
        }
    }
}
