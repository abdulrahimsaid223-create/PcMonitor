using PcMonitor.Infrastructure;
using PcMonitor.Models;

namespace PcMonitor.Services
{
    /// <summary>
    /// Threshold alerts with per-alert cooldowns so the user is never spammed.
    /// All evaluation stays local; nothing leaves the machine.
    /// </summary>
    public sealed class AlertService
    {
        private readonly DatabaseService _database;
        private readonly Dictionary<string, DateTime> _lastFired = new Dictionary<string, DateTime>();
        private DateTime _lastAppCheck = DateTime.MinValue;

        public AlertService(DatabaseService database)
        {
            _database = database;
        }

        public event Action<string, string>? Raised;

        public void Evaluate(AlertSettings settings, HardwareSample hardware, UsageTotals totals)
        {
            if (settings == null)
            {
                return;
            }

            if (settings.CpuEnabled && hardware.CpuPercent >= settings.CpuPercent)
            {
                Fire("cpu", "High CPU usage",
                    string.Format("CPU is at {0:0}% (alert at {1:0}%).", hardware.CpuPercent, settings.CpuPercent),
                    settings.CooldownSeconds);
            }

            if (settings.RamEnabled && hardware.MemoryPercent >= settings.RamPercent)
            {
                Fire("ram", "High memory usage",
                    string.Format("Memory is at {0:0}% - {1} used of {2}.",
                        hardware.MemoryPercent,
                        Format.Gb(hardware.MemoryUsedGb),
                        Format.Gb(hardware.MemoryTotalGb)),
                    settings.CooldownSeconds);
            }

            if (settings.GpuEnabled && hardware.GpuAvailable && hardware.GpuPercent >= settings.GpuPercent)
            {
                Fire("gpu", "High GPU usage",
                    string.Format("GPU is at {0:0}% (alert at {1:0}%).", hardware.GpuPercent, settings.GpuPercent),
                    settings.CooldownSeconds);
            }

            if (settings.CpuTemperatureEnabled &&
                hardware.CpuTemperatureC > 0 &&
                hardware.CpuTemperatureC >= settings.CpuTemperatureC)
            {
                Fire("cputemp", "High CPU temperature",
                    string.Format("CPU temperature is {0:0} \u00B0C.", hardware.CpuTemperatureC),
                    settings.CooldownSeconds);
            }

            if (settings.GpuTemperatureEnabled &&
                hardware.GpuAvailable &&
                hardware.GpuTemperatureC > 0 &&
                hardware.GpuTemperatureC >= settings.GpuTemperatureC)
            {
                Fire("gputemp", "High GPU temperature",
                    string.Format("GPU temperature is {0:0} \u00B0C.", hardware.GpuTemperatureC),
                    settings.CooldownSeconds);
            }

            if (settings.DailyDataEnabled &&
                totals.TodayTotal >= settings.DailyDataLimitGb * 1024d * 1024d * 1024d)
            {
                Fire("daily", "Daily data limit reached",
                    string.Format("You have used {0} today (limit {1:0.0} GB).",
                        Format.Bytes(totals.TodayTotal),
                        settings.DailyDataLimitGb),
                    Math.Max(settings.CooldownSeconds, 3600));
            }

            if (settings.AppDataEnabled &&
                settings.AppDailyLimitMb > 0 &&
                (DateTime.UtcNow - _lastAppCheck).TotalSeconds >= 60)
            {
                _lastAppCheck = DateTime.UtcNow;
                CheckAppLimits(settings);
            }
        }

        private void CheckAppLimits(AlertSettings settings)
        {
            try
            {
                // process_traffic minute stamps are written as UTC instants for the
                // local day, so the "today" cutoff must be local midnight converted.
                long since = new DateTimeOffset(DateTime.Today).ToUnixTimeSeconds();
                List<ProcessTotal> rows = _database.GetProcessTotals(since, 100);
                double limitBytes = settings.AppDailyLimitMb * 1024d * 1024d;

                foreach (ProcessTotal row in rows)
                {
                    if (row.Total < limitBytes)
                    {
                        continue;
                    }

                    Fire("app:" + row.ProcessName,
                        "Application data limit",
                        string.Format("{0} used {1} today (limit {2:0} MB).",
                            string.IsNullOrWhiteSpace(row.DisplayName) ? row.ProcessName : row.DisplayName,
                            Format.Bytes(row.Total),
                            settings.AppDailyLimitMb),
                        12 * 3600);
                }
            }
            catch (Exception ex)
            {
                Log.Error("Per-app alert evaluation failed.", ex);
            }
        }

        private void Fire(string key, string title, string message, int cooldownSeconds)
        {
            DateTime now = DateTime.UtcNow;
            int cooldown = Math.Max(30, cooldownSeconds);

            if (_lastFired.TryGetValue(key, out DateTime last) &&
                (now - last).TotalSeconds < cooldown)
            {
                return;
            }

            _lastFired[key] = now;
            Raised?.Invoke(title, message);
        }
    }
}
