using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using PcMonitor.Infrastructure;

namespace PcMonitor.Services
{
    public static class ElevationService
    {
        public static bool IsElevated
        {
            get
            {
                try
                {
                    using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
                    var principal = new System.Security.Principal.WindowsPrincipal(identity);
                    return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
                }
                catch
                {
                    return false;
                }
            }
        }

        /// <summary>
        /// Relaunches PcMonitor elevated so Windows allows per-connection TCP extended
        /// statistics. Returns false when the user cancels the UAC prompt.
        /// </summary>
        public static bool RestartElevated()
        {
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe))
            {
                return false;
            }

            string arguments = "--elevated";
            try
            {
                string? assembly = System.Reflection.Assembly.GetEntryAssembly()?.Location;
                if (!string.IsNullOrWhiteSpace(assembly) &&
                    Path.GetFileName(exe).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
                {
                    arguments = "\"" + assembly + "\" --elevated";
                }

                ProcessStartInfo info = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = arguments,
                    UseShellExecute = true,
                    Verb = "runas",
                    WorkingDirectory = AppContext.BaseDirectory
                };

                using Process? process = Process.Start(info);
                if (process != null)
                {
                    Log.Info("Elevated relaunch started. pid=" + process.Id);
                }
                return process != null;
            }
            catch (Win32Exception)
            {
                // 1223 = ERROR_CANCELLED (user declined UAC)
                return false;
            }
            catch (Exception ex)
            {
                Log.Error("Failed to relaunch elevated.", ex);
                return false;
            }
        }

        public static void OpenDataFolder()
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = AppPaths.DataDirectory,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                Log.Error("Failed to open data folder.", ex);
            }
        }

        public static void OpenLog()
        {
            try
            {
                if (File.Exists(AppPaths.LogPath))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = AppPaths.LogPath,
                        UseShellExecute = true
                    });
                }
            }
            catch (Exception ex)
            {
                Log.Error("Failed to open log file.", ex);
            }
        }
    }
}
