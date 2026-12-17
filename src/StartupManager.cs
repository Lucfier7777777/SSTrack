using System;
using System.Reflection;
using System.Security;
using Microsoft.Win32;

namespace SSTrack
{
    /// <summary>Reads and writes the per-user "Start with Windows" entry (HKCU Run key; no admin needed).</summary>
    internal static class StartupManager
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "SSTrack";

        public static string ExecutablePath
        {
            get
            {
                string path = Assembly.GetExecutingAssembly().Location;
                // Local\\... paths can't be used by the Run key; normalise if needed.
                try { return System.IO.Path.GetFullPath(path); }
                catch (Exception) { return path; }
            }
        }

        public static string StartupCommand
        {
            get { return "\"" + ExecutablePath + "\" --autostart"; }
        }

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return false;
                    string value = key.GetValue(ValueName) as string;
                    if (string.IsNullOrEmpty(value)) return false;
                    return string.Equals(value.Trim(), StartupCommand, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static bool SetEnabled(bool enabled)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (key == null) return false;
                    if (enabled) key.SetValue(ValueName, StartupCommand, RegistryValueKind.String);
                    else key.DeleteValue(ValueName, false);
                }
                return true;
            }
            catch (SecurityException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (Exception) { return false; }
        }
    }
}
