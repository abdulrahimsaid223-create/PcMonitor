using System.IO;
using System.Text;

namespace PcMonitor.Infrastructure
{
    public static class AppPaths
    {
        public static string DataDirectory
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "PcMonitor");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static string DatabasePath => Path.Combine(DataDirectory, "monitor.db");
        public static string SettingsPath => Path.Combine(DataDirectory, "settings.json");
        public static string LogPath => Path.Combine(DataDirectory, "app.log");
    }

    public static class Log
    {
        private static readonly object Gate = new object();

        public static void Info(string message)
        {
            Write("INFO", message, null);
        }

        public static void Error(string message, Exception? exception = null)
        {
            Write("ERROR", message, exception);
        }

        private static void Write(string level, string message, Exception? exception)
        {
            try
            {
                lock (Gate)
                {
                    string line = string.Format(
                        "{0:yyyy-MM-dd HH:mm:ss.fff} [{1}] {2}{3}",
                        DateTime.Now,
                        level,
                        message,
                        exception == null ? string.Empty : Environment.NewLine + exception);
                    File.AppendAllText(AppPaths.LogPath, line + Environment.NewLine, Encoding.UTF8);

                    FileInfo info = new FileInfo(AppPaths.LogPath);
                    if (info.Length > 2 * 1024 * 1024)
                    {
                        string backup = AppPaths.LogPath + ".old";
                        try
                        {
                            if (File.Exists(backup))
                            {
                                File.Delete(backup);
                            }
                            File.Move(AppPaths.LogPath, backup);
                        }
                        catch
                        {
                        }
                    }
                }
            }
            catch
            {
            }
        }
    }
}
