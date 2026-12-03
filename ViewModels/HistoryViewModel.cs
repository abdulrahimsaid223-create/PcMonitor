using System.Collections.ObjectModel;
using PcMonitor.Infrastructure;
using PcMonitor.Models;
using PcMonitor.Services;

namespace PcMonitor.ViewModels
{
    public sealed class HistoryViewModel : ObservableObject
    {
        private readonly DatabaseService _database;

        private string _todayText = "0 B";
        private string _weekText = "0 B";
        private string _monthText = "0 B";
        private string _allText = "0 B";
        private string _averageCpu = "n/a";
        private string _peakCpu = "n/a";
        private string _averageRam = "n/a";
        private string _emptyText = "Collecting history - charts populate as the app runs.";
        private bool _hasData;

        private double[] _dailyValues = Array.Empty<double>();
        private double[] _cpuHistory = Array.Empty<double>();
        private double[] _ramHistory = Array.Empty<double>();

        public HistoryViewModel(DatabaseService database)
        {
            _database = database;
        }

        public ObservableCollection<DailyRow> DailyRows { get; } = new ObservableCollection<DailyRow>();

        public string TodayText { get => _todayText; set => SetProperty(ref _todayText, value); }
        public string WeekText { get => _weekText; set => SetProperty(ref _weekText, value); }
        public string MonthText { get => _monthText; set => SetProperty(ref _monthText, value); }
        public string AllText { get => _allText; set => SetProperty(ref _allText, value); }
        public string AverageCpu { get => _averageCpu; set => SetProperty(ref _averageCpu, value); }
        public string PeakCpu { get => _peakCpu; set => SetProperty(ref _peakCpu, value); }
        public string AverageRam { get => _averageRam; set => SetProperty(ref _averageRam, value); }
        public string EmptyText { get => _emptyText; set => SetProperty(ref _emptyText, value); }
        public bool HasData { get => _hasData; set => SetProperty(ref _hasData, value); }

        public double[] DailyValues { get => _dailyValues; set => SetProperty(ref _dailyValues, value); }
        public double[] CpuHistory { get => _cpuHistory; set => SetProperty(ref _cpuHistory, value); }
        public double[] RamHistory { get => _ramHistory; set => SetProperty(ref _ramHistory, value); }

        public void Refresh()
        {
            try
            {
                UsageTotals totals = _database.GetTotals();
                TodayText = Format.Bytes(totals.TodayTotal);
                WeekText = Format.Bytes(totals.WeekTotal);
                MonthText = Format.Bytes(totals.MonthTotal);
                AllText = Format.Bytes(totals.AllTotal);

                List<DailyUsage> daily = _database.GetDailyUsage(30);
                if (daily.Count == 0)
                {
                    daily.Add(new DailyUsage { Date = DateTime.Today });
                }

                DailyRows.Clear();
                foreach (DailyUsage usage in daily.OrderByDescending(item => item.Date))
                {
                    DailyRows.Add(new DailyRow
                    {
                        Day = usage.Date.ToString("yyyy-MM-dd"),
                        DateText = Format.Date(usage.Date),
                        DownText = Format.Bytes(usage.Down),
                        UpText = Format.Bytes(usage.Up),
                        TotalText = Format.Bytes(usage.Total),
                        Total = usage.Total
                    });
                }

                List<DailyUsage> last14 = _database.GetDailyUsage(14);
                DailyValues = BuildDailySeries(last14, 14);

                List<HistoryPoint> history = _database.GetHardwareHistory(1440);
                CpuHistory = history.Select(point => point.Cpu).ToArray();
                RamHistory = history.Select(point => point.Ram).ToArray();
                HasData = history.Count > 2 || daily.Any(item => item.Total > 0);
                EmptyText = HasData
                    ? string.Empty
                    : "Collecting history - charts populate as the app runs.";

                if (history.Count > 0)
                {
                    AverageCpu = Format.Percent(history.Average(point => point.Cpu), 1);
                    PeakCpu = Format.Percent(history.Max(point => point.Cpu));
                    AverageRam = Format.Percent(history.Average(point => point.Ram), 1);
                }
                else
                {
                    AverageCpu = "n/a";
                    PeakCpu = "n/a";
                    AverageRam = "n/a";
                }
            }
            catch (Exception ex)
            {
                Log.Error("Failed to load history.", ex);
                EmptyText = "History could not be loaded: " + ex.Message;
            }
        }

        private static double[] BuildDailySeries(IReadOnlyList<DailyUsage> usage, int days)
        {
            Dictionary<DateTime, double> map = usage.ToDictionary(
                item => item.Date.Date,
                item => item.Total / 1073741824.0);

            double[] values = new double[days];
            DateTime start = DateTime.Today.AddDays(-(days - 1));
            for (int i = 0; i < days; i++)
            {
                map.TryGetValue(start.AddDays(i), out double value);
                values[i] = value;
            }
            return values;
        }
    }
}
