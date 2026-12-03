using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using Microsoft.Win32;
using PcMonitor.Infrastructure;
using PcMonitor.Models;
using PcMonitor.Services;

namespace PcMonitor.ViewModels
{
    public sealed class SettingsViewModel : ObservableObject
    {
        private readonly SettingsService _settings;
        private readonly DatabaseService _database;
        private readonly TaskbarPanelService? _taskbar;
        private readonly DebounceDispatcher _changeNotifier =
            new DebounceDispatcher(TimeSpan.FromMilliseconds(150));
        private string _lastTaskbarStatus = string.Empty;
        private bool _lastTaskbarEmbedded;

        public SettingsViewModel(SettingsService settings, DatabaseService database, TaskbarPanelService? taskbar = null)
        {
            _settings = settings;
            _database = database;
            _taskbar = taskbar;

            ResetHistoryCommand = new RelayCommand(ResetHistory);
            ExportReportCommand = new RelayCommand(ExportReport);
            OpenDataFolderCommand = new RelayCommand(ElevationService.OpenDataFolder);
            OpenLogCommand = new RelayCommand(ElevationService.OpenLog);
            ElevateCommand = new RelayCommand(Elevate);
            MoveTaskbarUpCommand = new RelayCommand(() => MoveTaskbar(-1));
            MoveTaskbarDownCommand = new RelayCommand(() => MoveTaskbar(1));
            RetryTaskbarCommand = new RelayCommand(RetryTaskbar);

            RefreshTaskbarOrder();
            _lastTaskbarStatus = TaskbarStatus;
            _lastTaskbarEmbedded = TaskbarEmbedded;
        }

        public event Action? Changed;
        public event Action? ResetPerformed;

        public RelayCommand ResetHistoryCommand { get; }
        public RelayCommand ExportReportCommand { get; }
        public RelayCommand OpenDataFolderCommand { get; }
        public RelayCommand OpenLogCommand { get; }
        public RelayCommand ElevateCommand { get; }
        public RelayCommand MoveTaskbarUpCommand { get; }
        public RelayCommand MoveTaskbarDownCommand { get; }
        public RelayCommand RetryTaskbarCommand { get; }

        public string[] Themes { get; } = { "Dark", "Light" };
        public string[] SpeedDisplayModeOptions { get; } = { "Automatic", "Always KB/s", "Always MB/s", "Always Mbps" };
        public string[] TaskbarFormatOptions { get; } = { "Labels", "Compact", "Values" };
        public string[] TaskbarColorModeOptions { get; } = { "Auto", "Dark", "Light", "Custom" };
        public double[] TaskbarFontSizeOptions { get; } = { 7, 8, 9, 10, 11, 12 };
        public int[] TaskbarPaddingOptions { get; } = { 0, 4, 6, 8, 10, 12, 16 };
        public int[] TaskbarSpacingOptions { get; } = { 0, 6, 8, 10, 12, 16, 20 };
        public int[] RefreshIntervalOptions { get; } = { 500, 1000, 2000, 5000 };
        public int[] GpuIntervalOptions { get; } = { 1000, 2000, 5000, 10000, 30000 };
        public int[] GraphIntervalOptions { get; } = { 1000, 2000, 3000, 5000 };
        public int[] ProcessIntervalOptions { get; } = { 1000, 2000, 5000, 10000 };
        public int[] TaskbarIntervalOptions { get; } = { 500, 1000, 2000, 5000 };
        public int[] CooldownOptions { get; } = { 60, 300, 600, 1800 };

        public ObservableCollection<string> TaskbarOrderView { get; } = new ObservableCollection<string>();

        private string? _selectedTaskbarOrder;
        public string? SelectedTaskbarOrder
        {
            get => _selectedTaskbarOrder;
            set => SetProperty(ref _selectedTaskbarOrder, value);
        }

        public string DataFolder => AppPaths.DataDirectory;
        public string DatabasePath => AppPaths.DatabasePath;
        public string Version => "1.0.0";
        public bool IsAdmin => ElevationService.IsElevated;
        public bool IsStandardUser => !ElevationService.IsElevated;

        public string Theme
        {
            get => _settings.Current.Theme;
            set { if (_settings.Current.Theme != value) { _settings.Current.Theme = value; Commit(); } }
        }

        public int RefreshIntervalMs
        {
            get => _settings.Current.RefreshIntervalMs;
            set { if (_settings.Current.RefreshIntervalMs != value && value > 0) { _settings.Current.RefreshIntervalMs = value; Commit(); } }
        }

        public int GpuIntervalMs
        {
            get => _settings.Current.GpuIntervalMs;
            set { if (_settings.Current.GpuIntervalMs != value && value >= 1000) { _settings.Current.GpuIntervalMs = value; Commit(); } }
        }

        public int GraphIntervalMs
        {
            get => _settings.Current.GraphIntervalMs;
            set { if (_settings.Current.GraphIntervalMs != value && value >= 500) { _settings.Current.GraphIntervalMs = value; Commit(); } }
        }

        public int ProcessSampleIntervalMs
        {
            get => _settings.Current.ProcessSampleIntervalMs;
            set { if (_settings.Current.ProcessSampleIntervalMs != value && value > 0) { _settings.Current.ProcessSampleIntervalMs = value; Commit(); } }
        }

        public bool StartWithWindows
        {
            get => _settings.Current.StartWithWindows;
            set { if (_settings.Current.StartWithWindows != value) { _settings.Current.StartWithWindows = value; Commit(); } }
        }

        public bool StartMinimized
        {
            get => _settings.Current.StartMinimized;
            set { if (_settings.Current.StartMinimized != value) { _settings.Current.StartMinimized = value; Commit(); } }
        }

        public bool MinimizeToTray
        {
            get => _settings.Current.MinimizeToTray;
            set { if (_settings.Current.MinimizeToTray != value) { _settings.Current.MinimizeToTray = value; Commit(); } }
        }

        public bool ShowFloatingWidget
        {
            get => _settings.Current.ShowFloatingWidget;
            set { if (_settings.Current.ShowFloatingWidget != value) { _settings.Current.ShowFloatingWidget = value; Commit(); } }
        }

        public bool ShowTaskbarPanel
        {
            get => _settings.Current.ShowTaskbarPanel;
            set { if (_settings.Current.ShowTaskbarPanel != value) { _settings.Current.ShowTaskbarPanel = value; Commit(); } }
        }

        public bool TaskbarShowCpu
        {
            get => _settings.Current.TaskbarShowCpu;
            set { if (_settings.Current.TaskbarShowCpu != value) { _settings.Current.TaskbarShowCpu = value; Commit(); } }
        }

        public bool TaskbarShowCpuModel
        {
            get => _settings.Current.TaskbarShowCpuModel;
            set { if (_settings.Current.TaskbarShowCpuModel != value) { _settings.Current.TaskbarShowCpuModel = value; Commit(); } }
        }

        public bool TaskbarShowCpuTemp
        {
            get => _settings.Current.TaskbarShowCpuTemp;
            set { if (_settings.Current.TaskbarShowCpuTemp != value) { _settings.Current.TaskbarShowCpuTemp = value; Commit(); } }
        }

        public bool TaskbarShowRam
        {
            get => _settings.Current.TaskbarShowRam;
            set { if (_settings.Current.TaskbarShowRam != value) { _settings.Current.TaskbarShowRam = value; Commit(); } }
        }

        public bool TaskbarShowRamDetail
        {
            get => _settings.Current.TaskbarShowRamDetail;
            set { if (_settings.Current.TaskbarShowRamDetail != value) { _settings.Current.TaskbarShowRamDetail = value; Commit(); } }
        }

        public bool TaskbarShowGpu
        {
            get => _settings.Current.TaskbarShowGpu;
            set { if (_settings.Current.TaskbarShowGpu != value) { _settings.Current.TaskbarShowGpu = value; Commit(); } }
        }

        public bool TaskbarShowGpuModel
        {
            get => _settings.Current.TaskbarShowGpuModel;
            set { if (_settings.Current.TaskbarShowGpuModel != value) { _settings.Current.TaskbarShowGpuModel = value; Commit(); } }
        }

        public bool TaskbarShowGpuTemp
        {
            get => _settings.Current.TaskbarShowGpuTemp;
            set { if (_settings.Current.TaskbarShowGpuTemp != value) { _settings.Current.TaskbarShowGpuTemp = value; Commit(); } }
        }

        public bool TaskbarShowVram
        {
            get => _settings.Current.TaskbarShowVram;
            set { if (_settings.Current.TaskbarShowVram != value) { _settings.Current.TaskbarShowVram = value; Commit(); } }
        }

        public bool TaskbarShowDisk
        {
            get => _settings.Current.TaskbarShowDisk;
            set { if (_settings.Current.TaskbarShowDisk != value) { _settings.Current.TaskbarShowDisk = value; Commit(); } }
        }

        public bool TaskbarShowDownload
        {
            get => _settings.Current.TaskbarShowDownload;
            set { if (_settings.Current.TaskbarShowDownload != value) { _settings.Current.TaskbarShowDownload = value; Commit(); } }
        }

        public bool TaskbarShowUpload
        {
            get => _settings.Current.TaskbarShowUpload;
            set { if (_settings.Current.TaskbarShowUpload != value) { _settings.Current.TaskbarShowUpload = value; Commit(); } }
        }

        public string TaskbarFormat
        {
            get => _settings.Current.TaskbarFormat;
            set { if (_settings.Current.TaskbarFormat != value) { _settings.Current.TaskbarFormat = value; Commit(); } }
        }

        public int TaskbarUpdateMs
        {
            get => _settings.Current.TaskbarUpdateMs;
            set { if (_settings.Current.TaskbarUpdateMs != value && value >= 250) { _settings.Current.TaskbarUpdateMs = value; Commit(); } }
        }

        public string TaskbarColorMode
        {
            get => _settings.Current.TaskbarColorMode;
            set { if (_settings.Current.TaskbarColorMode != value && !string.IsNullOrWhiteSpace(value)) { _settings.Current.TaskbarColorMode = value; Commit(); } }
        }

        public string TaskbarBackgroundColor
        {
            get => _settings.Current.TaskbarBackgroundColor;
            set { if (_settings.Current.TaskbarBackgroundColor != value) { _settings.Current.TaskbarBackgroundColor = value ?? string.Empty; Commit(); } }
        }

        public string TaskbarLabelColor
        {
            get => _settings.Current.TaskbarLabelColor;
            set { if (_settings.Current.TaskbarLabelColor != value) { _settings.Current.TaskbarLabelColor = value ?? string.Empty; Commit(); } }
        }

        public string TaskbarValueColor
        {
            get => _settings.Current.TaskbarValueColor;
            set { if (_settings.Current.TaskbarValueColor != value) { _settings.Current.TaskbarValueColor = value ?? string.Empty; Commit(); } }
        }

        public string TaskbarFontFamily
        {
            get => _settings.Current.TaskbarFontFamily;
            set { if (_settings.Current.TaskbarFontFamily != value) { _settings.Current.TaskbarFontFamily = value ?? string.Empty; Commit(); } }
        }

        public double TaskbarFontSize
        {
            get => _settings.Current.TaskbarFontSize;
            set { if (Math.Abs(_settings.Current.TaskbarFontSize - value) > 0.001) { _settings.Current.TaskbarFontSize = value; Commit(); } }
        }

        public int TaskbarPadding
        {
            get => _settings.Current.TaskbarPadding;
            set { if (_settings.Current.TaskbarPadding != value) { _settings.Current.TaskbarPadding = Math.Max(0, value); Commit(); } }
        }

        public int TaskbarItemSpacing
        {
            get => _settings.Current.TaskbarItemSpacing;
            set { if (_settings.Current.TaskbarItemSpacing != value) { _settings.Current.TaskbarItemSpacing = Math.Max(0, value); Commit(); } }
        }

        public string TaskbarStatus => _taskbar?.Status ?? "Taskbar readout is off.";
        public bool TaskbarEmbedded => _taskbar?.IsEmbedded ?? false;

        public void RefreshTaskbarStatus()
        {
            string status = TaskbarStatus;
            bool embedded = TaskbarEmbedded;
            if (status != _lastTaskbarStatus)
            {
                _lastTaskbarStatus = status;
                OnPropertyChanged(nameof(TaskbarStatus));
            }
            if (embedded != _lastTaskbarEmbedded)
            {
                _lastTaskbarEmbedded = embedded;
                OnPropertyChanged(nameof(TaskbarEmbedded));
            }
        }

        private void RetryTaskbar()
        {
            _taskbar?.Reattach();
            RefreshTaskbarStatus();
        }

        public bool ShowTrayCpu
        {
            get => _settings.Current.ShowTrayCpu;
            set { if (_settings.Current.ShowTrayCpu != value) { _settings.Current.ShowTrayCpu = value; Commit(); } }
        }

        public bool ShowTrayRam
        {
            get => _settings.Current.ShowTrayRam;
            set { if (_settings.Current.ShowTrayRam != value) { _settings.Current.ShowTrayRam = value; Commit(); } }
        }

        public bool ShowTrayGpu
        {
            get => _settings.Current.ShowTrayGpu;
            set { if (_settings.Current.ShowTrayGpu != value) { _settings.Current.ShowTrayGpu = value; Commit(); } }
        }

        public bool ShowTrayDownload
        {
            get => _settings.Current.ShowTrayDownload;
            set { if (_settings.Current.ShowTrayDownload != value) { _settings.Current.ShowTrayDownload = value; Commit(); } }
        }

        public bool ShowTrayUpload
        {
            get => _settings.Current.ShowTrayUpload;
            set { if (_settings.Current.ShowTrayUpload != value) { _settings.Current.ShowTrayUpload = value; Commit(); } }
        }

        public string SpeedMode
        {
            get => SpeedModeText(_settings.Current.SpeedDisplayMode);
            set
            {
                SpeedDisplayMode mode = ParseSpeedMode(value);
                if (_settings.Current.SpeedDisplayMode != mode)
                {
                    _settings.Current.SpeedDisplayMode = mode;
                    Commit();
                }
            }
        }

        private static string SpeedModeText(SpeedDisplayMode mode)
        {
            switch (mode)
            {
                case SpeedDisplayMode.Kilobytes:
                    return "Always KB/s";
                case SpeedDisplayMode.Megabytes:
                    return "Always MB/s";
                case SpeedDisplayMode.Megabits:
                    return "Always Mbps";
                default:
                    return "Automatic";
            }
        }

        private static SpeedDisplayMode ParseSpeedMode(string? text)
        {
            if (string.Equals(text, "Always KB/s", StringComparison.OrdinalIgnoreCase))
            {
                return SpeedDisplayMode.Kilobytes;
            }
            if (string.Equals(text, "Always MB/s", StringComparison.OrdinalIgnoreCase))
            {
                return SpeedDisplayMode.Megabytes;
            }
            if (string.Equals(text, "Always Mbps", StringComparison.OrdinalIgnoreCase))
            {
                return SpeedDisplayMode.Megabits;
            }
            return SpeedDisplayMode.Automatic;
        }

        public bool CpuAlertEnabled
        {
            get => _settings.Current.Alerts.CpuEnabled;
            set { if (_settings.Current.Alerts.CpuEnabled != value) { _settings.Current.Alerts.CpuEnabled = value; Commit(); } }
        }

        public double CpuThreshold
        {
            get => _settings.Current.Alerts.CpuPercent;
            set { if (_settings.Current.Alerts.CpuPercent != value) { _settings.Current.Alerts.CpuPercent = Clamp(value, 1, 100); Commit(); } }
        }

        public bool RamAlertEnabled
        {
            get => _settings.Current.Alerts.RamEnabled;
            set { if (_settings.Current.Alerts.RamEnabled != value) { _settings.Current.Alerts.RamEnabled = value; Commit(); } }
        }

        public double RamThreshold
        {
            get => _settings.Current.Alerts.RamPercent;
            set { if (_settings.Current.Alerts.RamPercent != value) { _settings.Current.Alerts.RamPercent = Clamp(value, 1, 100); Commit(); } }
        }

        public bool GpuAlertEnabled
        {
            get => _settings.Current.Alerts.GpuEnabled;
            set { if (_settings.Current.Alerts.GpuEnabled != value) { _settings.Current.Alerts.GpuEnabled = value; Commit(); } }
        }

        public double GpuThreshold
        {
            get => _settings.Current.Alerts.GpuPercent;
            set { if (_settings.Current.Alerts.GpuPercent != value) { _settings.Current.Alerts.GpuPercent = Clamp(value, 1, 100); Commit(); } }
        }

        public bool CpuTemperatureEnabled
        {
            get => _settings.Current.Alerts.CpuTemperatureEnabled;
            set { if (_settings.Current.Alerts.CpuTemperatureEnabled != value) { _settings.Current.Alerts.CpuTemperatureEnabled = value; Commit(); } }
        }

        public double CpuTemperatureThreshold
        {
            get => _settings.Current.Alerts.CpuTemperatureC;
            set { if (_settings.Current.Alerts.CpuTemperatureC != value) { _settings.Current.Alerts.CpuTemperatureC = Clamp(value, 20, 120); Commit(); } }
        }

        public bool GpuTemperatureEnabled
        {
            get => _settings.Current.Alerts.GpuTemperatureEnabled;
            set { if (_settings.Current.Alerts.GpuTemperatureEnabled != value) { _settings.Current.Alerts.GpuTemperatureEnabled = value; Commit(); } }
        }

        public double GpuTemperatureThreshold
        {
            get => _settings.Current.Alerts.GpuTemperatureC;
            set { if (_settings.Current.Alerts.GpuTemperatureC != value) { _settings.Current.Alerts.GpuTemperatureC = Clamp(value, 20, 120); Commit(); } }
        }

        public bool DailyDataEnabled
        {
            get => _settings.Current.Alerts.DailyDataEnabled;
            set { if (_settings.Current.Alerts.DailyDataEnabled != value) { _settings.Current.Alerts.DailyDataEnabled = value; Commit(); } }
        }

        public double DailyDataLimitGb
        {
            get => _settings.Current.Alerts.DailyDataLimitGb;
            set { if (_settings.Current.Alerts.DailyDataLimitGb != value) { _settings.Current.Alerts.DailyDataLimitGb = Clamp(value, 0.1, 10000); Commit(); } }
        }

        public bool AppDataEnabled
        {
            get => _settings.Current.Alerts.AppDataEnabled;
            set { if (_settings.Current.Alerts.AppDataEnabled != value) { _settings.Current.Alerts.AppDataEnabled = value; Commit(); } }
        }

        public double AppDailyLimitMb
        {
            get => _settings.Current.Alerts.AppDailyLimitMb;
            set { if (_settings.Current.Alerts.AppDailyLimitMb != value) { _settings.Current.Alerts.AppDailyLimitMb = Clamp(value, 1, 1000000); Commit(); } }
        }

        public int CooldownSeconds
        {
            get => _settings.Current.Alerts.CooldownSeconds;
            set { if (_settings.Current.Alerts.CooldownSeconds != value && value > 0) { _settings.Current.Alerts.CooldownSeconds = value; Commit(); } }
        }

        public void RefreshAll()
        {
            foreach (string property in new[]
            {
                nameof(Theme), nameof(RefreshIntervalMs), nameof(GpuIntervalMs),
                nameof(GraphIntervalMs), nameof(ProcessSampleIntervalMs),
                nameof(StartWithWindows), nameof(StartMinimized), nameof(MinimizeToTray),
                nameof(ShowFloatingWidget), nameof(ShowTrayCpu), nameof(ShowTrayRam),
                nameof(ShowTrayGpu), nameof(ShowTrayDownload), nameof(ShowTrayUpload),
                nameof(SpeedMode), nameof(CpuAlertEnabled), nameof(CpuThreshold),
                nameof(RamAlertEnabled), nameof(RamThreshold), nameof(GpuAlertEnabled),
                nameof(GpuThreshold), nameof(CpuTemperatureEnabled), nameof(CpuTemperatureThreshold),
                nameof(GpuTemperatureEnabled), nameof(GpuTemperatureThreshold), nameof(DailyDataEnabled),
                nameof(DailyDataLimitGb), nameof(AppDataEnabled), nameof(AppDailyLimitMb),
                nameof(CooldownSeconds), nameof(ShowTaskbarPanel),
                nameof(TaskbarShowCpu), nameof(TaskbarShowCpuModel), nameof(TaskbarShowCpuTemp),
                nameof(TaskbarShowRam), nameof(TaskbarShowRamDetail), nameof(TaskbarShowGpu),
                nameof(TaskbarShowGpuModel), nameof(TaskbarShowGpuTemp), nameof(TaskbarShowVram),
                nameof(TaskbarShowDisk), nameof(TaskbarShowDownload), nameof(TaskbarShowUpload),
                nameof(TaskbarFormat), nameof(TaskbarUpdateMs),
                nameof(TaskbarColorMode), nameof(TaskbarBackgroundColor), nameof(TaskbarLabelColor),
                nameof(TaskbarValueColor), nameof(TaskbarFontFamily), nameof(TaskbarFontSize),
                nameof(TaskbarPadding), nameof(TaskbarItemSpacing)
            })
            {
                OnPropertyChanged(property);
            }

            RefreshTaskbarOrder();
            OnPropertyChanged(nameof(IsAdmin));
            OnPropertyChanged(nameof(IsStandardUser));
        }

        private void RefreshTaskbarOrder()
        {
            if (_settings.Current.TaskbarOrder == null || _settings.Current.TaskbarOrder.Count == 0)
            {
                _settings.Current.TaskbarOrder = new List<string>
                {
                    "CPU", "RAM", "GPU", "Download", "Upload", "Disk"
                };
            }

            string? selected = SelectedTaskbarOrder;
            TaskbarOrderView.Clear();
            foreach (string item in _settings.Current.TaskbarOrder)
            {
                TaskbarOrderView.Add(item);
            }

            if (selected != null && TaskbarOrderView.Contains(selected))
            {
                SelectedTaskbarOrder = selected;
            }
            else if (TaskbarOrderView.Count > 0)
            {
                SelectedTaskbarOrder = TaskbarOrderView[0];
            }
        }

        private void MoveTaskbar(int delta)
        {
            string? item = SelectedTaskbarOrder;
            List<string>? order = _settings.Current.TaskbarOrder;
            if (item == null || order == null)
            {
                return;
            }

            int index = order.IndexOf(item);
            int target = index + delta;
            if (index < 0 || target < 0 || target >= order.Count)
            {
                return;
            }

            (order[index], order[target]) = (order[target], order[index]);
            _settings.Save();
            SelectedTaskbarOrder = item;
            RefreshTaskbarOrder();
            Changed?.Invoke();
        }

        private static double Clamp(double value, double min, double max)
        {
            return Math.Clamp(value, min, max);
        }

        private void Commit()
        {
            _settings.Save();
            // A slider/text box can raise many setters in a row. Persist each
            // change immediately, but apply the visual/system changes once.
            _changeNotifier.Debounce(() => Changed?.Invoke());
        }

        private void ResetHistory()
        {
            MessageBoxResult result = MessageBox.Show(
                "Delete all monitoring history? This removes daily totals, hardware history and per-application usage.\n\n" +
                "Monitoring continues immediately, but past data cannot be recovered.",
                "Reset all history",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result != MessageBoxResult.Yes)
            {
                return;
            }

            try
            {
                _database.ResetAll();
                ResetPerformed?.Invoke();
                MessageBox.Show("History cleared.", "PcMonitor", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Log.Error("Failed to reset history.", ex);
                MessageBox.Show("Reset failed: " + ex.Message, "Reset error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ExportReport()
        {
            try
            {
                SaveFileDialog dialog = new SaveFileDialog
                {
                    Title = "Export usage report",
                    Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                    FileName = string.Format("pcmonitor-report-{0:yyyyMMdd-HHmm}.csv", DateTime.Now)
                };

                if (dialog.ShowDialog() != true)
                {
                    return;
                }

                StringBuilder builder = new StringBuilder();
                builder.AppendLine("PcMonitor usage report");
                builder.AppendLine("Generated," + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                builder.AppendLine();
                builder.AppendLine("Daily network usage");
                builder.AppendLine("Date,Download bytes,Upload bytes,Total bytes");

                foreach (DailyUsage day in _database.GetDailyUsage(365))
                {
                    builder.AppendLine(string.Join(",",
                        day.Date.ToString("yyyy-MM-dd"),
                        day.Down.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        day.Up.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        day.Total.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                }

                builder.AppendLine();
                builder.AppendLine("Application network usage (all time)");
                builder.AppendLine("Application,Process,Download bytes,Upload bytes,Total bytes");

                foreach (ProcessTotal app in _database.GetProcessTotals(0, 2000))
                {
                    builder.AppendLine(string.Join(",",
                        Csv(app.DisplayName),
                        Csv(app.ProcessName),
                        app.Down.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        app.Up.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        app.Total.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                }

                File.WriteAllText(dialog.FileName, builder.ToString(), Encoding.UTF8);
                MessageBox.Show("Report exported to:" + Environment.NewLine + dialog.FileName,
                    "Export complete", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Log.Error("Failed to export report.", ex);
                MessageBox.Show("Export failed: " + ex.Message, "Export error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static string Csv(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }
            if (value.Contains(',') || value.Contains('"') || value.Contains('\n'))
            {
                return "\"" + value.Replace("\"", "\"\"") + "\"";
            }
            return value;
        }

        private void Elevate()
        {
            Log.Info("Settings: elevation requested.");
            if (ElevationService.IsElevated)
            {
                MessageBox.Show("PcMonitor is already running as administrator.", "Administrator",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            MessageBoxResult result = MessageBox.Show(
                "Restart PcMonitor as administrator? This enables measured per-application TCP tracking.",
                "Restart elevated",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result != MessageBoxResult.Yes)
            {
                return;
            }

            if (ElevationService.RestartElevated())
            {
                App.RequestExit();
            }
        }
    }
}
