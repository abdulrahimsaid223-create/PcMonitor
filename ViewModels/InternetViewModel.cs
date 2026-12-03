using System.Collections.ObjectModel;
using PcMonitor.Infrastructure;
using PcMonitor.Models;

namespace PcMonitor.ViewModels
{
    public sealed class InternetViewModel : ObservableObject
    {
        private readonly Dictionary<string, AdapterRow> _adapterMap =
            new Dictionary<string, AdapterRow>(StringComparer.OrdinalIgnoreCase);

        private string _downText = Format.Speed(0);
        private string _upText = Format.Speed(0);
        private string _downDetail = "0 B received this sample";
        private string _upDetail = "0 B sent this sample";
        private string _todayTotal = "0 B";
        private string _todayBreakdown = "0 B down \u00B7 0 B up";
        private string _weekTotal = "0 B";
        private string _weekBreakdown = "0 B down \u00B7 0 B up";
        private string _monthTotal = "0 B";
        private string _monthBreakdown = "0 B down \u00B7 0 B up";
        private string _allTotal = "0 B";
        private string _allBreakdown = "0 B down \u00B7 0 B up";
        private string _adapterSummary = "No active adapters";
        private string _connectionType = "Ethernet / Wi-Fi";

        private double[] _downSeries = Array.Empty<double>();
        private double[] _upSeries = Array.Empty<double>();
        private string _chartScale = "Peak \u2193 0.00 KB/s  \u2191 0.00 KB/s";

        public ObservableCollection<AdapterRow> Adapters { get; } = new ObservableCollection<AdapterRow>();

        public string DownText { get => _downText; set => SetProperty(ref _downText, value); }
        public string UpText { get => _upText; set => SetProperty(ref _upText, value); }
        public string DownDetail { get => _downDetail; set => SetProperty(ref _downDetail, value); }
        public string UpDetail { get => _upDetail; set => SetProperty(ref _upDetail, value); }
        public string TodayTotal { get => _todayTotal; set => SetProperty(ref _todayTotal, value); }
        public string TodayBreakdown { get => _todayBreakdown; set => SetProperty(ref _todayBreakdown, value); }
        public string WeekTotal { get => _weekTotal; set => SetProperty(ref _weekTotal, value); }
        public string WeekBreakdown { get => _weekBreakdown; set => SetProperty(ref _weekBreakdown, value); }
        public string MonthTotal { get => _monthTotal; set => SetProperty(ref _monthTotal, value); }
        public string MonthBreakdown { get => _monthBreakdown; set => SetProperty(ref _monthBreakdown, value); }
        public string AllTotal { get => _allTotal; set => SetProperty(ref _allTotal, value); }
        public string AllBreakdown { get => _allBreakdown; set => SetProperty(ref _allBreakdown, value); }
        public string AdapterSummary { get => _adapterSummary; set => SetProperty(ref _adapterSummary, value); }
        public string ConnectionType { get => _connectionType; set => SetProperty(ref _connectionType, value); }

        public double[] DownSeries { get => _downSeries; set => SetProperty(ref _downSeries, value); }
        public double[] UpSeries { get => _upSeries; set => SetProperty(ref _upSeries, value); }
        public string ChartScale { get => _chartScale; set => SetProperty(ref _chartScale, value); }

        public void Update(NetworkSample network, UsageTotals totals, double[] down, double[] up)
        {
            DownText = Format.Speed(network.DownBps, SpeedChannel.Download);
            UpText = Format.Speed(network.UpBps, SpeedChannel.Upload);
            DownDetail = Format.Bytes(network.DeltaDownBytes) + " received this sample";
            UpDetail = Format.Bytes(network.DeltaUpBytes) + " sent this sample";

            TodayTotal = Format.Bytes(totals.TodayTotal);
            TodayBreakdown = string.Format("{0} down \u00B7 {1} up",
                Format.Bytes(totals.TodayDown), Format.Bytes(totals.TodayUp));
            WeekTotal = Format.Bytes(totals.WeekTotal);
            WeekBreakdown = string.Format("{0} down \u00B7 {1} up",
                Format.Bytes(totals.WeekDown), Format.Bytes(totals.WeekUp));
            MonthTotal = Format.Bytes(totals.MonthTotal);
            MonthBreakdown = string.Format("{0} down \u00B7 {1} up",
                Format.Bytes(totals.MonthDown), Format.Bytes(totals.MonthUp));
            AllTotal = Format.Bytes(totals.AllTotal);
            AllBreakdown = string.Format("{0} down \u00B7 {1} up",
                Format.Bytes(totals.AllDown), Format.Bytes(totals.AllUp));

            AdapterSummary = string.Format("{0} active connection{1}",
                network.Adapters.Count,
                network.Adapters.Count == 1 ? string.Empty : "s");

            bool wifi = network.Adapters.Any(a => a.Type == "Wi-Fi");
            bool ethernet = network.Adapters.Any(a => a.Type == "Ethernet");
            ConnectionType = wifi && ethernet ? "Ethernet + Wi-Fi" : wifi ? "Wi-Fi" : ethernet ? "Ethernet" : "Other";

            UpdateAdapters(network);

            double peakDown = down.Length == 0 ? 0 : down.Max();
            double peakUp = up.Length == 0 ? 0 : up.Max();
            ChartScale = string.Format(
                "Peak \u2193 {0}  \u2191 {1}",
                Format.Speed(peakDown),
                Format.Speed(peakUp));

            DownSeries = down;
            UpSeries = up;
        }

        private void UpdateAdapters(NetworkSample network)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (AdapterSample adapter in network.Adapters)
            {
                seen.Add(adapter.Name);
                if (!_adapterMap.TryGetValue(adapter.Name, out AdapterRow? row))
                {
                    row = new AdapterRow();
                    _adapterMap[adapter.Name] = row;
                    Adapters.Add(row);
                }

                row.Name = adapter.Name;
                row.Description = adapter.Description;
                row.Type = adapter.Type;
                row.Status = adapter.Status;
                row.SpeedText = adapter.SpeedMbps > 0 ? string.Format("{0:0} Mbps link", adapter.SpeedMbps) : "n/a";
                row.DownText = Format.Speed(adapter.DownBps);
                row.UpText = Format.Speed(adapter.UpBps);
            }

            List<string> stale = _adapterMap.Keys.Where(key => !seen.Contains(key)).ToList();
            foreach (string key in stale)
            {
                Adapters.Remove(_adapterMap[key]);
                _adapterMap.Remove(key);
            }
        }
    }
}
