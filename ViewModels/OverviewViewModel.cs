using System.Collections.ObjectModel;
using PcMonitor.Infrastructure;
using PcMonitor.Models;

namespace PcMonitor.ViewModels
{
    public sealed class OverviewViewModel : ObservableObject
    {
        private string _greeting = "Overview";
        private string _subtitle = string.Empty;
        private string _timestamp = string.Empty;

        private string _cpuText = "0%";
        private string _cpuDetail = "Waiting for samples";
        private string _ramText = "0%";
        private string _ramDetail = "n/a";
        private string _gpuText = "n/a";
        private string _gpuDetail = "n/a";
        private string _diskText = "0%";
        private string _diskDetail = "n/a";
        private string _downText = Format.Speed(0);
        private string _upText = Format.Speed(0);
        private string _networkDetail = "No active adapters";

        private string _todayTraffic = "0 B";
        private string _weekTraffic = "0 B";
        private string _monthTraffic = "0 B";
        private string _todayBreakdown = "0 B down \u00B7 0 B up";
        private string _uptime = "n/a";

        private double[] _cpuSeries = Array.Empty<double>();
        private double[] _ramSeries = Array.Empty<double>();
        private double[] _gpuSeries = Array.Empty<double>();
        private double[] _diskSeries = Array.Empty<double>();
        private double[] _downSeries = Array.Empty<double>();
        private double[] _upSeries = Array.Empty<double>();
        private double[] _networkCombined = Array.Empty<double>();

        public ObservableCollection<TopAppRow> TopApps { get; } = new ObservableCollection<TopAppRow>();

        private bool _hasTopApps;

        public bool HasTopApps
        {
            get => _hasTopApps;
            set => SetProperty(ref _hasTopApps, value);
        }

        public string Greeting
        {
            get => _greeting;
            set => SetProperty(ref _greeting, value);
        }

        public string Subtitle
        {
            get => _subtitle;
            set => SetProperty(ref _subtitle, value);
        }

        public string Timestamp
        {
            get => _timestamp;
            set => SetProperty(ref _timestamp, value);
        }

        public string CpuText { get => _cpuText; set => SetProperty(ref _cpuText, value); }
        public string CpuDetail { get => _cpuDetail; set => SetProperty(ref _cpuDetail, value); }
        public string RamText { get => _ramText; set => SetProperty(ref _ramText, value); }
        public string RamDetail { get => _ramDetail; set => SetProperty(ref _ramDetail, value); }
        public string GpuText { get => _gpuText; set => SetProperty(ref _gpuText, value); }
        public string GpuDetail { get => _gpuDetail; set => SetProperty(ref _gpuDetail, value); }
        public string DiskText { get => _diskText; set => SetProperty(ref _diskText, value); }
        public string DiskDetail { get => _diskDetail; set => SetProperty(ref _diskDetail, value); }
        public string DownText { get => _downText; set => SetProperty(ref _downText, value); }
        public string UpText { get => _upText; set => SetProperty(ref _upText, value); }
        public string NetworkDetail { get => _networkDetail; set => SetProperty(ref _networkDetail, value); }
        public string TodayTraffic { get => _todayTraffic; set => SetProperty(ref _todayTraffic, value); }
        public string WeekTraffic { get => _weekTraffic; set => SetProperty(ref _weekTraffic, value); }
        public string MonthTraffic { get => _monthTraffic; set => SetProperty(ref _monthTraffic, value); }
        public string TodayBreakdown { get => _todayBreakdown; set => SetProperty(ref _todayBreakdown, value); }
        public string Uptime { get => _uptime; set => SetProperty(ref _uptime, value); }

        public double[] CpuSeries { get => _cpuSeries; set => SetProperty(ref _cpuSeries, value); }
        public double[] RamSeries { get => _ramSeries; set => SetProperty(ref _ramSeries, value); }
        public double[] GpuSeries { get => _gpuSeries; set => SetProperty(ref _gpuSeries, value); }
        public double[] DiskSeries { get => _diskSeries; set => SetProperty(ref _diskSeries, value); }
        public double[] DownSeries { get => _downSeries; set => SetProperty(ref _downSeries, value); }
        public double[] UpSeries { get => _upSeries; set => SetProperty(ref _upSeries, value); }
        public double[] NetworkCombined { get => _networkCombined; set => SetProperty(ref _networkCombined, value); }

        public void Update(
            HardwareSample hardware,
            NetworkSample network,
            UsageTotals totals,
            IReadOnlyList<AppUsageRow> apps,
            double[] cpuSeries,
            double[] ramSeries,
            double[] gpuSeries,
            double[] diskSeries,
            double[] downSeries,
            double[] upSeries)
        {
            int hour = DateTime.Now.Hour;
            Greeting = hour < 12 ? "Good morning" : hour < 18 ? "Good afternoon" : "Good evening";
            Subtitle = string.Format("{0} \u00B7 live hardware and network activity", DateTime.Now.ToString("dddd, dd MMMM"));
            Timestamp = "Updated " + Format.Time(DateTime.Now);

            CpuText = Format.Percent(hardware.CpuPercent);
            CpuDetail = string.Format("{0} cores / {1} threads \u00B7 {2}",
                hardware.CpuCores > 0 ? hardware.CpuCores : Environment.ProcessorCount,
                hardware.CpuThreads,
                Format.Clock(hardware.CpuClockMhz));

            RamText = Format.Percent(hardware.MemoryPercent);
            RamDetail = string.Format("{0} of {1} used \u00B7 {2} free",
                Format.Gb(hardware.MemoryUsedGb),
                Format.Gb(hardware.MemoryTotalGb),
                Format.Gb(hardware.MemoryAvailableGb));

            GpuText = hardware.GpuAvailable ? Format.Percent(hardware.GpuPercent) : "n/a";
            GpuDetail = hardware.GpuAvailable
                ? string.Format("{0} \u00B7 {1:0} / {2:0} MB VRAM",
                    Shorten(hardware.GpuName),
                    hardware.GpuMemoryUsedMb,
                    hardware.GpuMemoryTotalMb)
                : "nvidia-smi not available";

            DiskText = Format.Percent(hardware.DiskPercent);
            DiskDetail = string.Format("R {0} \u00B7 W {1}",
                Format.DataRate(hardware.DiskReadBps),
                Format.DataRate(hardware.DiskWriteBps));

            DownText = Format.Speed(network.DownBps, SpeedChannel.Download);
            UpText = Format.Speed(network.UpBps, SpeedChannel.Upload);
            NetworkDetail = string.Format("{0} active adapter{1}",
                network.Adapters.Count,
                network.Adapters.Count == 1 ? string.Empty : "s");

            TodayTraffic = Format.Bytes(totals.TodayTotal);
            WeekTraffic = Format.Bytes(totals.WeekTotal);
            MonthTraffic = Format.Bytes(totals.MonthTotal);
            TodayBreakdown = string.Format("{0} down \u00B7 {1} up",
                Format.Bytes(totals.TodayDown),
                Format.Bytes(totals.TodayUp));

            Uptime = FormatUptime(TimeSpan.FromMilliseconds(Environment.TickCount64));

            CpuSeries = cpuSeries;
            RamSeries = ramSeries;
            GpuSeries = gpuSeries;
            DiskSeries = diskSeries;

            if (!ReferenceEquals(_downSeries, downSeries) || !ReferenceEquals(_upSeries, upSeries))
            {
                DownSeries = downSeries;
                UpSeries = upSeries;
                NetworkCombined = downSeries.Select((value, index) =>
                    value + (index < upSeries.Length ? upSeries[index] : 0)).ToArray();
            }

            UpdateTopApps(apps);
        }

        private void UpdateTopApps(IReadOnlyList<AppUsageRow> apps)
        {
            List<AppUsageRow> top = apps
                .Where(row => row.Total > 0 || row.DownBps + row.UpBps > 0)
                .OrderByDescending(row => row.Total)
                .ThenByDescending(row => row.DownBps + row.UpBps)
                .Take(5)
                .ToList();

            long max = top.Count == 0 ? 1 : Math.Max(1, top.Max(row => row.Total));

            TopApps.Clear();
            foreach (AppUsageRow row in top)
            {
                TopApps.Add(new TopAppRow
                {
                    Name = string.IsNullOrWhiteSpace(row.DisplayName) ? row.ProcessName : row.DisplayName,
                    TotalText = Format.Bytes(row.Total),
                    RateText = row.IsActive
                        ? "\u2193 " + Format.Speed(row.DownBps) + "  \u2191 " + Format.Speed(row.UpBps)
                        : "Idle",
                    BarFraction = Math.Clamp((double)row.Total / max, 0.02, 1)
                });
            }

            HasTopApps = top.Count > 0;
        }

        private static string Shorten(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return "GPU";
            }
            return name.Length > 34 ? name.Substring(0, 33) + "\u2026" : name;
        }

        private static string FormatUptime(TimeSpan uptime)
        {
            if (uptime.TotalMinutes < 1)
            {
                return "just started";
            }
            if (uptime.TotalHours < 1)
            {
                return string.Format("{0:0}m", uptime.TotalMinutes);
            }
            if (uptime.TotalDays < 1)
            {
                return string.Format("{0:0}h {1:0}m", uptime.TotalHours, uptime.Minutes);
            }
            return string.Format("{0:0}d {1:0}h {2:0}m", uptime.TotalDays, uptime.Hours, uptime.Minutes);
        }
    }
}
