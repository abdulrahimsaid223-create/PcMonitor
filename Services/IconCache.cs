using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PcMonitor.Infrastructure;
using Drawing = System.Drawing;

namespace PcMonitor.Services
{
    /// <summary>Extracts and caches executable icons for the per-app usage list.</summary>
    public static class IconCache
    {
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, ImageSource?> Cache =
            new Dictionary<string, ImageSource?>(StringComparer.OrdinalIgnoreCase);

        public static ImageSource? Get(string processName)
        {
            if (string.IsNullOrWhiteSpace(processName))
            {
                return null;
            }

            lock (Gate)
            {
                if (Cache.TryGetValue(processName, out ImageSource? cached))
                {
                    return cached;
                }
            }

            ImageSource? image = null;
            Drawing.Icon? icon = null;
            try
            {
                string? path = FindExecutable(processName);
                if (!string.IsNullOrWhiteSpace(path))
                {
                    icon = Drawing.Icon.ExtractAssociatedIcon(path);
                    if (icon != null)
                    {
                        BitmapSource source = Imaging.CreateBitmapSourceFromHIcon(
                            icon.Handle,
                            Int32Rect.Empty,
                            BitmapSizeOptions.FromEmptyOptions());
                        source.Freeze();
                        image = source;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("Failed to extract icon for " + processName, ex);
            }
            finally
            {
                icon?.Dispose();
            }

            if (image != null)
            {
                lock (Gate)
                {
                    Cache[processName] = image;
                }
            }
            return image;
        }

        private static string? FindExecutable(string processName)
        {
            try
            {
                Process[] processes = Process.GetProcessesByName(processName);
                foreach (Process process in processes)
                {
                    try
                    {
                        string? path = process.MainModule?.FileName;
                        if (!string.IsNullOrWhiteSpace(path))
                        {
                            return path;
                        }
                    }
                    catch
                    {
                    }
                    finally
                    {
                        process.Dispose();
                    }
                }
            }
            catch
            {
            }
            return null;
        }
    }
}
