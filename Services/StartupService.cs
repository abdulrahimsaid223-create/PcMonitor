using System.Diagnostics;
using System.IO;
using System.Reflection;
using Microsoft.Win32;
using PcMonitor.Infrastructure;

namespace PcMonitor.Services
{
    public static class StartupService
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "PcMonitor";

        public static bool IsEnabled()
        {
            try
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey, false);
                return key?.GetValue(ValueName) != null;
            }
            catch (Exception ex)
            {
                Log.Error("Failed to read startup registry value.", ex);
                return false;
            }
        }

        public static void SetEnabled(bool enabled)
        {
            try
            {
                using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey);
                if (enabled)
                {
                    key.SetValue(ValueName, BuildCommand());
                }
                else
                {
                    key.DeleteValue(ValueName, false);
                }
            }
            catch (Exception ex)
            {
                Log.Error("Failed to update startup registry value.", ex);
            }
        }

        private static string BuildCommand()
        {
            string? processPath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(processPath))
            {
                processPath = Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
            }

            string fileName = Path.GetFileName(processPath);
            if (fileName.Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            {
                string? assembly = Assembly.GetEntryAssembly()?.Location;
                if (!string.IsNullOrWhiteSpace(assembly))
                {
                    return $"\"{processPath}\" \"{assembly}\"";
                }
            }

            return $"\"{processPath}\"";
        }
    }
}
