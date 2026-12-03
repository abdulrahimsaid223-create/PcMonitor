using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Data;
using Microsoft.Win32;
using PcMonitor.Infrastructure;
using PcMonitor.Models;
using PcMonitor.Services;

namespace PcMonitor.ViewModels
{
    public sealed class ApplicationsViewModel : ObservableObject
    {
        public static readonly string[] PeriodOptions =
        {
            "Today",
            "Last 7 days",
            "Last 30 days",
            "All time"
        };

        public static readonly string[] SortOptions =
        {
            "Total usage",
            "Live speed",
            "Download",
            "Upload",
            "Name"
        };

        private readonly DatabaseService _database;
        private readonly Dictionary<string, AppUsageRow> _map =
            new Dictionary<string, AppUsageRow>(StringComparer.OrdinalIgnoreCase);

        private string _searchText = string.Empty;
        private string _selectedPeriod = PeriodOptions[0];
        private string _selectedSort = SortOptions[0];
        private string _statusText = "Starting per-process measurement...";
        private string _coverageText = "Waiting for samples";
        private string _summaryText = "0 applications";
        private bool _measured;
        private bool _notElevated;
        private DateTime _lastReload = DateTime.MinValue;
        private ProcessNetworkSnapshot? _lastSnapshot;

        private AppUsageRow? _selectedRow;
        private double[] _historyValues = Array.Empty<double>();
        private string _historyTitle = "Application history";
        private string _historyDetail = "Select an application to see its daily usage.";
        private string _historyPeak = string.Empty;
        private bool _hasSelectedApp;

        public ApplicationsViewModel(DatabaseService database)
        {
            _database = database;
            _notElevated = !ElevationService.IsElevated;

            RowsView = CollectionViewSource.GetDefaultView(Rows);
            RowsView.Filter = FilterRow;
            ApplySort();

            ExportCommand = new RelayCommand(ExportCsv);
            ResetCommand = new RelayCommand(ResetHistory);
            ElevateCommand = new RelayCommand(Elevate);
        }

        public ObservableCollection<AppUsageRow> Rows { get; } = new ObservableCollection<AppUsageRow>();
        public ICollectionView RowsView { get; }

        public RelayCommand ExportCommand { get; }
        public RelayCommand ResetCommand { get; }
        public RelayCommand ElevateCommand { get; }

        public string[] Periods => PeriodOptions;
        public string[] Sorts => SortOptions;

        public string SearchText
        {
            get => _searchText;
            set
            {
                if (SetProperty(ref _searchText, value))
                {
                    RowsView.Refresh();
                    UpdateSummary();
                }
            }
        }

        public string SelectedPeriod
        {
            get => _selectedPeriod;
            set
            {
                if (SetProperty(ref _selectedPeriod, value))
                {
                    _lastReload = DateTime.MinValue;
                    Reload();
                    LoadSelectedHistory();
                }
            }
        }

        public string SelectedSort
        {
            get => _selectedSort;
            set
            {
                if (SetProperty(ref _selectedSort, value))
                {
                    ApplySort();
                }
            }
        }

        public string StatusText { get => _statusText; set => SetProperty(ref _statusText, value); }
        public string CoverageText { get => _coverageText; set => SetProperty(ref _coverageText, value); }
        public string SummaryText { get => _summaryText; set => SetProperty(ref _summaryText, value); }
        public bool Measured { get => _measured; set => SetProperty(ref _measured, value); }
        public bool NotElevated { get => _notElevated; set => SetProperty(ref _notElevated, value); }

        public AppUsageRow? SelectedRow
        {
            get => _selectedRow;
            set
            {
                if (SetProperty(ref _selectedRow, value))
                {
                    LoadSelectedHistory();
                }
            }
        }

        public double[] HistoryValues { get => _historyValues; set => SetProperty(ref _historyValues, value); }
        public string HistoryTitle { get => _historyTitle; set => SetProperty(ref _historyTitle, value); }
        public string HistoryDetail { get => _historyDetail; set => SetProperty(ref _historyDetail, value); }
        public string HistoryPeak { get => _historyPeak; set => SetProperty(ref _historyPeak, value); }
        public bool HasSelectedApp { get => _hasSelectedApp; set => SetProperty(ref _hasSelectedApp, value); }

        public bool IsAdmin => ElevationService.IsElevated;

        /// <summary>Called every UI tick; updates live speeds and refreshes DB totals periodically.</summary>
        public void Tick(ProcessNetworkSnapshot snapshot, double totalDownBps, double totalUpBps)
        {
            _lastSnapshot = snapshot;

            if ((DateTime.UtcNow - _lastReload).TotalSeconds >= 10)
            {
                Reload();
            }

            MergeLive(snapshot);
            UpdateShare();
            UpdateSummary();
            UpdateCoverage(snapshot, totalDownBps + totalUpBps);

            Measured = snapshot.Measured;
            StatusText = snapshot.Status;
        }

        public void Reload()
        {
            _lastReload = DateTime.UtcNow;

            long since = GetSinceTimestamp(_selectedPeriod);
            List<ProcessTotal> totals;
            try
            {
                totals = _database.GetProcessTotals(since, 400);
            }
            catch (Exception ex)
            {
                Log.Error("Failed to load per-application totals.", ex);
                StatusText = "Failed to read usage database: " + ex.Message;
                return;
            }

            HashSet<string> present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (ProcessTotal total in totals)
            {
                present.Add(total.ProcessName);
                if (!_map.TryGetValue(total.ProcessName, out AppUsageRow? row))
                {
                    row = new AppUsageRow
                    {
                        ProcessName = total.ProcessName,
                        DisplayName = string.IsNullOrWhiteSpace(total.DisplayName) ? total.ProcessName : total.DisplayName,
                        Icon = IconCache.Get(total.ProcessName)
                    };
                    _map[total.ProcessName] = row;
                    Rows.Add(row);
                }

                row.PeriodDown = total.Down;
                row.PeriodUp = total.Up;
            }

            foreach (string name in _map.Keys.ToList())
            {
                AppUsageRow row = _map[name];
                if (!present.Contains(name) && !row.IsActive)
                {
                    Rows.Remove(row);
                    _map.Remove(name);
                    if (ReferenceEquals(row, _selectedRow))
                    {
                        SelectedRow = null;
                    }
                }
            }
        }

        private void MergeLive(ProcessNetworkSnapshot snapshot)
        {
            HashSet<string> live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (ProcessTrafficLive item in snapshot.Rows)
            {
                if (string.IsNullOrWhiteSpace(item.ProcessName))
                {
                    continue;
                }

                live.Add(item.ProcessName);
                if (!_map.TryGetValue(item.ProcessName, out AppUsageRow? row))
                {
                    row = new AppUsageRow
                    {
                        ProcessName = item.ProcessName,
                        DisplayName = string.IsNullOrWhiteSpace(item.DisplayName) ? item.ProcessName : item.DisplayName,
                        Icon = IconCache.Get(item.ProcessName)
                    };
                    _map[item.ProcessName] = row;
                    Rows.Add(row);
                }

                if (!string.IsNullOrWhiteSpace(item.DisplayName))
                {
                    row.DisplayName = item.DisplayName;
                }
                row.DownBps = item.DownBps;
                row.UpBps = item.UpBps;
                row.ActiveConnections = item.ActiveConnections;
                row.ProcessIdText = item.Pid > 0 ? item.Pid.ToString() : "-";
                row.IsActive = item.DownBps + item.UpBps > 0 || item.ActiveConnections > 0;
            }

            foreach (AppUsageRow row in _map.Values)
            {
                if (!live.Contains(row.ProcessName))
                {
                    row.IsActive = false;
                    row.DownBps = 0;
                    row.UpBps = 0;
                    row.ActiveConnections = 0;
                }
            }
        }

        private void UpdateShare()
        {
            long sum = 0;
            foreach (AppUsageRow row in _map.Values)
            {
                sum += row.Total;
            }

            foreach (AppUsageRow row in _map.Values)
            {
                row.Share = sum <= 0 ? 0 : 100.0 * row.Total / sum;
            }
        }

        private void UpdateSummary()
        {
            int active = _map.Values.Count(row => row.IsActive);
            int visible = 0;
            foreach (object item in RowsView)
            {
                visible++;
            }

            SummaryText = string.Format("{0} application{1} \u00B7 {2} active \u00B7 {3} shown",
                _map.Count,
                _map.Count == 1 ? string.Empty : "s",
                active,
                visible);
        }

        private void UpdateCoverage(ProcessNetworkSnapshot snapshot, double adapterBps)
        {
            double measuredBps = 0;
            foreach (ProcessTrafficLive row in snapshot.Rows)
            {
                measuredBps += row.DownBps + row.UpBps;
            }

            if (adapterBps <= 1)
            {
                CoverageText = "No adapter traffic in the current sample.";
                return;
            }

            double coverage = Math.Clamp(measuredBps / adapterBps * 100.0, 0, 100);
            CoverageText = string.Format(
                "Measured TCP covers {0:0}% of current adapter traffic ({1} measured of {2} total).",
                coverage,
                Format.Speed(measuredBps),
                Format.Speed(adapterBps));
        }

        private void LoadSelectedHistory()
        {
            if (_selectedRow == null)
            {
                HasSelectedApp = false;
                HistoryValues = Array.Empty<double>();
                HistoryTitle = "Application history";
                HistoryDetail = "Select an application to see its daily usage.";
                HistoryPeak = string.Empty;
                return;
            }

            AppUsageRow row = _selectedRow;
            HistoryTitle = string.IsNullOrWhiteSpace(row.DisplayName) ? row.ProcessName : row.DisplayName;
            HistoryDetail = string.Format(
                "{0} \u00B7 {1} total \u00B7 {2:0.0}% of measured apps",
                _selectedPeriod,
                Format.Bytes(row.Total),
                row.Share);

            try
            {
                const int days = 14;
                List<DailyUsage> daily = _database.GetProcessDailyUsage(row.ProcessName, days);
                Dictionary<DateTime, DailyUsage> map = daily.ToDictionary(item => item.Date.Date);
                double[] values = new double[days];
                DateTime start = DateTime.Today.AddDays(-(days - 1));
                long peakBytes = 0;
                DateTime peakDay = DateTime.MinValue;

                for (int i = 0; i < days; i++)
                {
                    DateTime day = start.AddDays(i);
                    if (map.TryGetValue(day, out DailyUsage? usage))
                    {
                        values[i] = usage.Total / 1073741824.0;
                        if (usage.Total > peakBytes)
                        {
                            peakBytes = usage.Total;
                            peakDay = day;
                        }
                    }
                }

                HistoryValues = values;
                HistoryPeak = peakBytes > 0
                    ? string.Format("Peak day {0}: {1}", Format.Date(peakDay), Format.Bytes(peakBytes))
                    : "No stored daily history for this application yet.";
                HasSelectedApp = true;
            }
            catch (Exception ex)
            {
                Log.Error("Failed to load per-application history.", ex);
                HistoryValues = Array.Empty<double>();
                HistoryPeak = "History could not be loaded: " + ex.Message;
                HasSelectedApp = true;
            }
        }

        private bool FilterRow(object item)
        {
            if (item is not AppUsageRow row)
            {
                return false;
            }
            if (string.IsNullOrWhiteSpace(_searchText))
            {
                return true;
            }

            string search = _searchText.Trim();
            return row.ProcessName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                   row.DisplayName.Contains(search, StringComparison.OrdinalIgnoreCase);
        }

        private void ApplySort()
        {
            using (RowsView.DeferRefresh())
            {
                RowsView.SortDescriptions.Clear();
                switch (_selectedSort)
                {
                    case "Live speed":
                        RowsView.SortDescriptions.Add(new SortDescription(nameof(AppUsageRow.DownBps), ListSortDirection.Descending));
                        RowsView.SortDescriptions.Add(new SortDescription(nameof(AppUsageRow.UpBps), ListSortDirection.Descending));
                        break;
                    case "Download":
                        RowsView.SortDescriptions.Add(new SortDescription(nameof(AppUsageRow.PeriodDown), ListSortDirection.Descending));
                        break;
                    case "Upload":
                        RowsView.SortDescriptions.Add(new SortDescription(nameof(AppUsageRow.PeriodUp), ListSortDirection.Descending));
                        break;
                    case "Name":
                        RowsView.SortDescriptions.Add(new SortDescription(nameof(AppUsageRow.ProcessName), ListSortDirection.Ascending));
                        break;
                    default:
                        RowsView.SortDescriptions.Add(new SortDescription(nameof(AppUsageRow.Total), ListSortDirection.Descending));
                        break;
                }
            }
        }

        private static long GetSinceTimestamp(string period)
        {
            DateTime start;
            switch (period)
            {
                case "Last 7 days":
                    start = DateTime.Today.AddDays(-6);
                    break;
                case "Last 30 days":
                    start = DateTime.Today.AddDays(-29);
                    break;
                case "All time":
                    return 0;
                default:
                    start = DateTime.Today;
                    break;
            }
            return new DateTimeOffset(start).ToUnixTimeSeconds();
        }

        private void ExportCsv()
        {
            try
            {
                SaveFileDialog dialog = new SaveFileDialog
                {
                    Title = "Export application usage",
                    Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                    FileName = string.Format("pcmonitor-app-usage-{0:yyyyMMdd-HHmm}.csv", DateTime.Now)
                };

                if (dialog.ShowDialog() != true)
                {
                    return;
                }

                List<AppUsageRow> rows = RowsView.Cast<AppUsageRow>()
                    .OrderByDescending(row => row.Total)
                    .ToList();

                StringBuilder builder = new StringBuilder();
                builder.AppendLine("Application,Process,PID,Status,Download,Download unit,Upload,Upload unit,Downloaded bytes,Uploaded bytes,Total bytes,Share percent,Period");
                foreach (AppUsageRow row in rows)
                {
                    builder.AppendLine(string.Join(",",
                        Csv(row.DisplayName),
                        Csv(row.ProcessName),
                        Csv(row.ProcessIdText),
                        Csv(row.Status),
                        Format.SpeedValue(row.DownBps).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                        Format.SpeedUnitFor(row.DownBps),
                        Format.SpeedValue(row.UpBps).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                        Format.SpeedUnitFor(row.UpBps),
                        row.PeriodDown.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        row.PeriodUp.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        row.Total.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        row.Share.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                        Csv(_selectedPeriod)));
                }

                File.WriteAllText(dialog.FileName, builder.ToString(), Encoding.UTF8);
                MessageBox.Show(
                    string.Format("Exported {0} applications to:{1}{2}", rows.Count, Environment.NewLine, dialog.FileName),
                    "Export complete",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Log.Error("Failed to export application usage.", ex);
                MessageBox.Show("Export failed: " + ex.Message, "Export error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static string Csv(string value)
        {
            if (value.Contains(',') || value.Contains('"') || value.Contains('\n'))
            {
                return "\"" + value.Replace("\"", "\"\"") + "\"";
            }
            return value;
        }

        private void ResetHistory()
        {
            MessageBoxResult result = MessageBox.Show(
                "Delete all per-application usage history? Daily and hardware history are kept.",
                "Reset application usage",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result != MessageBoxResult.Yes)
            {
                return;
            }

            try
            {
                _database.ResetProcessHistory();
                _map.Clear();
                Rows.Clear();
                SelectedRow = null;
                _lastReload = DateTime.MinValue;
                Reload();
            }
            catch (Exception ex)
            {
                Log.Error("Failed to reset application usage.", ex);
                MessageBox.Show("Reset failed: " + ex.Message, "Reset error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void Elevate()
        {
            Log.Info("Applications: elevation requested.");
            if (ElevationService.IsElevated)
            {
                MessageBox.Show("PcMonitor is already running as administrator.", "Administrator",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            MessageBoxResult result = MessageBox.Show(
                "Windows requires administrator rights to enable per-connection TCP measurement for other applications.\n\n" +
                "PcMonitor will restart elevated. Your history and settings are preserved.",
                "Enable measured per-app tracking",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result != MessageBoxResult.Yes)
            {
                return;
            }

            if (!ElevationService.RestartElevated())
            {
                MessageBox.Show("Elevation was cancelled or failed. PcMonitor keeps running without per-app measurement.",
                    "Administrator rights not granted", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            App.RequestExit();
        }
    }
}
