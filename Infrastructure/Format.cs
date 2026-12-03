using PcMonitor.Models;

namespace PcMonitor.Infrastructure
{
    public static class Format
    {
        private enum SpeedUnit
        {
            Kilobytes,
            Megabytes,
            Megabits
        }

        private static readonly string[] SizeUnits = { "B", "KB", "MB", "GB", "TB" };

        // 1,000 KB/s = 1 MB/s. The band below the switch point is hysteresis:
        // once MB/s is shown, stay there until the rate falls clearly below
        // 1,000 KB/s so noise around the threshold cannot flicker the label.
        private const double MegabytePerSecondThreshold = 1_000_000.0;
        private const double MegabytePerSecondHysteresis = 950_000.0;

        private static SpeedDisplayMode _mode = SpeedDisplayMode.Automatic;
        private static bool _downloadMegabytes;
        private static bool _uploadMegabytes;

        /// <summary>
        /// Internet speed display mode. Changing it resets the per-direction
        /// hysteresis so the next sample starts from a clean state.
        /// </summary>
        public static SpeedDisplayMode Mode
        {
            get => _mode;
            set
            {
                if (_mode != value)
                {
                    _mode = value;
                    ResetSpeedUnits();
                }
            }
        }

        /// <summary>Clears the download/upload hysteresis state.</summary>
        public static void ResetSpeedUnits()
        {
            _downloadMegabytes = false;
            _uploadMegabytes = false;
        }

        /// <summary>
        /// Formats an aggregate live speed. Download and upload keep independent
        /// hysteresis, so one direction can show MB/s while the other shows KB/s.
        /// </summary>
        public static string Speed(double bytesPerSecond, SpeedChannel channel)
        {
            return FormatSpeed(bytesPerSecond, ResolveUnit(bytesPerSecond, channel));
        }

        /// <summary>Stateless speed formatting, used for rows and peaks.</summary>
        public static string Speed(double bytesPerSecond)
        {
            return FormatSpeed(bytesPerSecond, ResolveStateless(bytesPerSecond));
        }

        /// <summary>Compact form for the tray, e.g. 850K or 2.50M.</summary>
        public static string CompactSpeed(double bytesPerSecond, SpeedChannel channel)
        {
            return FormatCompact(bytesPerSecond, ResolveUnit(bytesPerSecond, channel));
        }

        /// <summary>Stateless compact form.</summary>
        public static string CompactSpeed(double bytesPerSecond)
        {
            return FormatCompact(bytesPerSecond, ResolveStateless(bytesPerSecond));
        }

        /// <summary>Numeric speed in the unit chosen for this value (stateless).</summary>
        public static double SpeedValue(double bytesPerSecond)
        {
            return SpeedValue(bytesPerSecond, ResolveStateless(bytesPerSecond));
        }

        /// <summary>Unit label for the value returned by <see cref="SpeedValue"/>.</summary>
        public static string SpeedUnitFor(double bytesPerSecond)
        {
            return UnitLabel(ResolveStateless(bytesPerSecond));
        }

        /// <summary>Bytes per second to decimal kilobytes per second.</summary>
        public static double BytesToKBps(double bytesPerSecond)
        {
            return Math.Max(0, bytesPerSecond) / 1_000.0;
        }

        /// <summary>Bytes per second to decimal megabytes per second.</summary>
        public static double BytesToMBps(double bytesPerSecond)
        {
            return Math.Max(0, bytesPerSecond) / 1_000_000.0;
        }

        /// <summary>1 MB/s = 1,000 KB/s.</summary>
        public static double KBpsToMBps(double kilobytesPerSecond)
        {
            return kilobytesPerSecond / 1_000.0;
        }

        /// <summary>1 MB/s = 1,000 KB/s.</summary>
        public static double MBpsToKBps(double megabytesPerSecond)
        {
            return megabytesPerSecond * 1_000.0;
        }

        private static SpeedUnit ResolveUnit(double bytesPerSecond, SpeedChannel channel)
        {
            if (_mode == SpeedDisplayMode.Kilobytes)
            {
                return SpeedUnit.Kilobytes;
            }
            if (_mode == SpeedDisplayMode.Megabytes)
            {
                return SpeedUnit.Megabytes;
            }
            if (_mode == SpeedDisplayMode.Megabits)
            {
                return SpeedUnit.Megabits;
            }

            bool current = channel == SpeedChannel.Download
                ? _downloadMegabytes
                : _uploadMegabytes;

            bool megabytes = current
                ? bytesPerSecond >= MegabytePerSecondHysteresis
                : bytesPerSecond >= MegabytePerSecondThreshold;

            if (channel == SpeedChannel.Download)
            {
                _downloadMegabytes = megabytes;
            }
            else
            {
                _uploadMegabytes = megabytes;
            }
            return megabytes ? SpeedUnit.Megabytes : SpeedUnit.Kilobytes;
        }

        private static SpeedUnit ResolveStateless(double bytesPerSecond)
        {
            if (_mode == SpeedDisplayMode.Kilobytes)
            {
                return SpeedUnit.Kilobytes;
            }
            if (_mode == SpeedDisplayMode.Megabytes)
            {
                return SpeedUnit.Megabytes;
            }
            if (_mode == SpeedDisplayMode.Megabits)
            {
                return SpeedUnit.Megabits;
            }
            return bytesPerSecond >= MegabytePerSecondThreshold
                ? SpeedUnit.Megabytes
                : SpeedUnit.Kilobytes;
        }

        private static double SpeedValue(double bytesPerSecond, SpeedUnit unit)
        {
            return unit switch
            {
                SpeedUnit.Megabits => Math.Max(0, bytesPerSecond) * 8.0 / 1_000_000.0,
                SpeedUnit.Megabytes => BytesToMBps(bytesPerSecond),
                _ => BytesToKBps(bytesPerSecond)
            };
        }

        private static string UnitLabel(SpeedUnit unit)
        {
            return unit switch
            {
                SpeedUnit.Megabits => "Mbps",
                SpeedUnit.Megabytes => "MB/s",
                _ => "KB/s"
            };
        }

        private static string FormatSpeed(double bytesPerSecond, SpeedUnit unit)
        {
            double bytes = Math.Max(0, bytesPerSecond);
            if (unit == SpeedUnit.Megabits)
            {
                return (bytes * 8.0 / 1_000_000.0).ToString("0.00") + " Mbps";
            }
            if (unit == SpeedUnit.Megabytes)
            {
                return (bytes / 1_000_000.0).ToString("0.00") + " MB/s";
            }

            double kilobytes = bytes / 1_000.0;
            string number = kilobytes >= 100
                ? Math.Floor(kilobytes).ToString("0")
                : kilobytes >= 10
                    ? kilobytes.ToString("0.0")
                    : kilobytes.ToString("0.00");
            return number + " KB/s";
        }

        private static string FormatCompact(double bytesPerSecond, SpeedUnit unit)
        {
            double bytes = Math.Max(0, bytesPerSecond);
            if (bytes < 1)
            {
                return "0";
            }
            if (unit == SpeedUnit.Megabits)
            {
                return (bytes * 8.0 / 1_000_000.0).ToString("0.00") + "Mb";
            }
            if (unit == SpeedUnit.Megabytes)
            {
                return (bytes / 1_000_000.0).ToString("0.00") + "M";
            }

            double kilobytes = bytes / 1_000.0;
            string number = kilobytes >= 100
                ? Math.Floor(kilobytes).ToString("0")
                : kilobytes >= 10
                    ? kilobytes.ToString("0.0")
                    : kilobytes.ToString("0.00");
            return number + "K";
        }

        /// <summary>
        /// Disk and other non-network throughput, always in decimal bytes per
        /// second. Internet speed units must not change disk read/write labels.
        /// </summary>
        public static string DataRate(double bytesPerSecond)
        {
            double bytes = Math.Max(0, bytesPerSecond);
            if (bytes >= 1_000_000_000)
            {
                return string.Format("{0:0.0} GB/s", bytes / 1_000_000_000.0);
            }
            if (bytes >= 1_000_000)
            {
                return string.Format("{0:0.0} MB/s", bytes / 1_000_000.0);
            }
            if (bytes >= 1_000)
            {
                return string.Format("{0:0.0} KB/s", bytes / 1_000.0);
            }
            return string.Format("{0:0} B/s", bytes);
        }

        public static string Bytes(long bytes)
        {
            double value = Math.Max(0, bytes);
            int unit = 0;
            while (value >= 1024 && unit < SizeUnits.Length - 1)
            {
                value /= 1024;
                unit++;
            }

            return unit == 0
                ? string.Format("{0:0} {1}", value, SizeUnits[unit])
                : string.Format("{0:0.0} {1}", value, SizeUnits[unit]);
        }

        public static string Bytes(double bytes)
        {
            return Bytes((long)bytes);
        }

        public static string Percent(double value, int decimals = 0)
        {
            double clamped = Math.Clamp(value, 0, 100);
            return decimals <= 0
                ? string.Format("{0:0}%", clamped)
                : string.Format("{0:0.0}%", clamped);
        }

        public static string Clock(double mhz)
        {
            if (mhz <= 0)
            {
                return "n/a";
            }
            return mhz >= 1000
                ? string.Format("{0:0.00} GHz", mhz / 1000)
                : string.Format("{0:0} MHz", mhz);
        }

        public static string Temperature(double celsius)
        {
            return celsius <= 0 ? "n/a" : string.Format("{0:0} \u00B0C", celsius);
        }

        public static string Gb(double gb)
        {
            return string.Format("{0:0.0} GB", gb);
        }

        public static string Date(DateTime date)
        {
            return date.ToString("ddd, dd MMM yyyy");
        }

        public static string Time(DateTime time)
        {
            return time.ToString("HH:mm");
        }
    }
}
