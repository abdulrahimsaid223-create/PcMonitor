using System.Collections.ObjectModel;
using System.Windows.Threading;
using PcMonitor.Infrastructure;
using PcMonitor.Models;
using PcMonitor.Services;

namespace PcMonitor.ViewModels
{
    public sealed class MainViewModel : ObservableObject, IDisposable
    {
        private const int ChartPoints = 120;

        private readonly GpuMonitoringService _gpuMonitor;
        private readonly HardwareService _hardware;
        private readonly NetworkService _network;
        private readonly ProcessNetworkService _processNetwork;
        private readonly DatabaseService _database;
        private readonly AlertService _alerts;
        private readonly TaskbarPanelService _taskbar = new TaskbarPanelService();
        private readonly DispatcherTimer _timer;

        private readonly RingBuffer _cpu = new RingBuffer(ChartPoints);
        private readonly RingBuffer _ram = new RingBuffer(ChartPoints);
        private readonly RingBuffer _gpu = new RingBuffer(ChartPoints);
        private readonly RingBuffer _disk = new RingBuffer(ChartPoints);
        private readonly RingBuffer _down = new RingBuffer(ChartPoints);
        private readonly RingBuffer _up = new RingBuffer(ChartPoints);

        private UsageTotals _totals = new UsageTotals();
        private long _pendingDown;
        private long _pendingUp;
        private DateTime _lastFlush = DateTime.MinValue;
        private DateTime _lastTotalsLoad = DateTime.MinValue;
        private DateTime _lastHistoryRefresh = DateTime.MinValue;
        private DateTime _lastPrune = DateTime.MinValue;
        private DateTime _lastGraphSample = DateTime.MinValue;

        private bool _dashboardVisible;
        private bool _widgetVisible;
        private bool _tickErrorLogged;

        private DateTime _currentMinute = DateTime.MinValue;
        private double _minuteCpuSum;
        private double _minuteRamSum;
        private double _minuteGpuSum;
        private double _minuteDiskSum;
        private double _minuteDownSum;
        private double _minuteUpSum;
        private int _minuteSamples;

        private NavItem _selectedNav;
        private bool _disposed;
        private bool _started;

        public MainViewModel(SettingsService settings)
        {
            Settings = settings;
            Settings.Load();
            Format.Mode = Settings.Current.SpeedDisplayMode;

            _database = new DatabaseService();
            _gpuMonitor = new GpuMonitoringService();
            _hardware = new HardwareService(_gpuMonitor);
            _network = new NetworkService();
            _processNetwork = new ProcessNetworkService();
            _alerts = new AlertService(_database);

            Overview = new OverviewViewModel();
            Hardware = new HardwareViewModel();
            Internet = new InternetViewModel();
            Applications = new ApplicationsViewModel(_database);
            History = new HistoryViewModel(_database);
            Preferences = new SettingsViewModel(settings, _database, _taskbar);

            Preferences.Changed += ApplySettings;
            Preferences.ResetPerformed += OnHistoryReset;
            _alerts.Raised += OnAlertRaised;

            NavItems = new ObservableCollection<NavItem>
            {
                new NavItem { Title = "Overview", Glyph = "\uE80F", Page = Overview },
                new NavItem { Title = "Hardware", Glyph = "\uE950", Page = Hardware },
                new NavItem { Title = "Internet", Glyph = "\uE774", Page = Internet },
                new NavItem { Title = "Applications", Glyph = "\uE71D", Page = Applications },
                new NavItem { Title = "Usage history", Glyph = "\uE81C", Page = History },
                new NavItem { Title = "Settings", Glyph = "\uE713", Page = Preferences }
            };

            _selectedNav = NavItems[0];

            _timer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(Math.Max(250, Settings.Current.RefreshIntervalMs))
            };
            _timer.Tick += (_, _) => Tick();

            for (int i = 0; i < ChartPoints; i++)
            {
                _cpu.Add(0);
                _ram.Add(0);
                _gpu.Add(0);
                _disk.Add(0);
                _down.Add(0);
                _up.Add(0);
            }
        }

        public SettingsService Settings { get; }

        public OverviewViewModel Overview { get; }
        public HardwareViewModel Hardware { get; }
        public InternetViewModel Internet { get; }
        public ApplicationsViewModel Applications { get; }
        public HistoryViewModel History { get; }
        public SettingsViewModel Preferences { get; }

        public ObservableCollection<NavItem> NavItems { get; }

        public event Action? TrayUpdateRequested;
        public event Action<string, string>? NotificationRequested;
        public event Action? SettingsChanged;

        public HardwareSample? LastHardware { get; private set; }
        public NetworkSample? LastNetwork { get; private set; }
        public UsageTotals Totals => _totals;
        public bool IsElevated => ElevationService.IsElevated;

        public NavItem SelectedNav
        {
            get => _selectedNav;
            set
            {
                if (SetProperty(ref _selectedNav, value))
                {
                    OnPropertyChanged(nameof(CurrentPage));
                    OnNavigationChanged();
                }
            }
        }

        public object CurrentPage => _selectedNav.Page;

        public string WidgetCpu => LastHardware == null ? "--" : Format.Percent(LastHardware.CpuPercent);
        public string WidgetRam => LastHardware == null ? "--" : Format.Percent(LastHardware.MemoryPercent);
        public string WidgetGpu => LastHardware == null
            ? "--"
            : LastHardware.GpuAvailable ? Format.Percent(LastHardware.GpuPercent) : "n/a";
        public string WidgetDown => LastNetwork == null ? "--" : Format.Speed(LastNetwork.DownBps, SpeedChannel.Download);
        public string WidgetUp => LastNetwork == null ? "--" : Format.Speed(LastNetwork.UpBps, SpeedChannel.Upload);

        public bool WidgetShowCpu => Settings.Current.ShowTrayCpu;
        public bool WidgetShowRam => Settings.Current.ShowTrayRam;
        public bool WidgetShowGpu => Settings.Current.ShowTrayGpu;
        public bool WidgetShowDownload => Settings.Current.ShowTrayDownload;
        public bool WidgetShowUpload => Settings.Current.ShowTrayUpload;

        public void Start()
        {
            if (_started)
            {
                return;
            }
            _started = true;

            try
            {
                _gpuMonitor.Start(Settings.Current.GpuIntervalMs);
            }
            catch (Exception ex)
            {
                Log.Error("Failed to start GPU monitoring.", ex);
            }

            try
            {
                History.Refresh();
            }
            catch (Exception ex)
            {
                Log.Error("Initial history load failed.", ex);
            }

            try
            {
                Applications.Reload();
            }
            catch (Exception ex)
            {
                Log.Error("Initial application usage load failed.", ex);
            }

            try
            {
                _processNetwork.Start(Settings.Current.ProcessSampleIntervalMs);
            }
            catch (Exception ex)
            {
                Log.Error("Failed to start per-process measurement.", ex);
            }

            // Apply persisted settings once so startup registration, timer cadence
            // and the per-process interval match settings.json even after an upgrade.
            ApplySettings();

            Tick();
            _timer.Start();
        }

        private void Tick()
        {
            try
            {
                HardwareSample hardware = _hardware.Sample();
                NetworkSample network = _network.Sample();
                LastHardware = hardware;
                LastNetwork = network;

                _pendingDown += network.DeltaDownBytes;
                _pendingUp += network.DeltaUpBytes;

                DateTime now = DateTime.UtcNow;
                int graphInterval = Math.Max(500, Settings.Current.GraphIntervalMs);
                if ((now - _lastGraphSample).TotalMilliseconds >= graphInterval)
                {
                    _lastGraphSample = now;
                    _cpu.Add(hardware.CpuPercent);
                    _ram.Add(hardware.MemoryPercent);
                    _gpu.Add(hardware.GpuAvailable ? hardware.GpuPercent : 0);
                    _disk.Add(hardware.DiskPercent);
                    _down.Add(network.DownBps);
                    _up.Add(network.UpBps);
                }

                AccumulateMinute(hardware, network);

                if ((now - _lastTotalsLoad).TotalSeconds >= 3)
                {
                    _lastTotalsLoad = now;
                    _totals = _database.GetTotals();
                }

                UsageTotals effective = BuildEffectiveTotals();
                UpdateDashboard(effective, false);

                _alerts.Evaluate(Settings.Current.Alerts, hardware, effective);

                _taskbar.Update(hardware, network, Settings.Current);
                Preferences.RefreshTaskbarStatus();

                if (Settings.Current.ShowFloatingWidget && _widgetVisible)
                {
                    RaiseWidgetValues();
                }

                TrayUpdateRequested?.Invoke();

                if ((now - _lastFlush).TotalSeconds >= Math.Max(5, Settings.Current.DataFlushSeconds))
                {
                    Flush();
                }

                if (_dashboardVisible &&
                    SelectedNav.Page == History &&
                    (now - _lastHistoryRefresh).TotalSeconds >= 30)
                {
                    _lastHistoryRefresh = now;
                    History.Refresh();
                }

                if ((now - _lastPrune).TotalMinutes >= 60)
                {
                    _lastPrune = now;
                    _database.Prune();
                }

                _tickErrorLogged = false;
            }
            catch (Exception ex)
            {
                if (!_tickErrorLogged)
                {
                    _tickErrorLogged = true;
                    Log.Error("Sampling tick failed; further identical errors are suppressed until recovery.", ex);
                }
            }
        }

        /// <summary>
        /// Updates only the page that is actually on screen. Hardware, network,
        /// taskbar and alerts continue sampling while the dashboard is hidden.
        /// </summary>
        private void UpdateDashboard(UsageTotals totals, bool force)
        {
            if (!_dashboardVisible || LastHardware == null || LastNetwork == null)
            {
                return;
            }

            HardwareSample hardware = LastHardware;
            NetworkSample network = LastNetwork;

            if (SelectedNav.Page == Overview || SelectedNav.Page == Applications)
            {
                Applications.Tick(_processNetwork.Latest, network.DownBps, network.UpBps);
            }

            double[] cpuSeries = _cpu.ToArray();
            double[] ramSeries = _ram.ToArray();
            double[] gpuSeries = _gpu.ToArray();
            double[] diskSeries = _disk.ToArray();
            double[] downSeries = _down.ToArray();
            double[] upSeries = _up.ToArray();

            if (SelectedNav.Page == Overview)
            {
                Overview.Update(hardware, network, totals, Applications.Rows,
                    cpuSeries, ramSeries, gpuSeries, diskSeries, downSeries, upSeries);
            }
            else if (SelectedNav.Page == Hardware)
            {
                Hardware.Update(hardware, cpuSeries, ramSeries, gpuSeries, diskSeries);
            }
            else if (SelectedNav.Page == Internet)
            {
                Internet.Update(network, totals, downSeries, upSeries);
            }
            else if (SelectedNav.Page == Applications && force)
            {
                Applications.Reload();
            }
        }

        /// <summary>
        /// Called by the shell host when the dashboard window or floating
        /// widget visibility changes. A hidden dashboard skips WPF formatting
        /// and chart assignment; a visible widget still receives live values.
        /// </summary>
        public void SetDashboardVisible(bool dashboardVisible, bool widgetVisible)
        {
            bool becameVisible = dashboardVisible && !_dashboardVisible;
            _dashboardVisible = dashboardVisible;
            _widgetVisible = widgetVisible;

            if (becameVisible)
            {
                _lastTotalsLoad = DateTime.MinValue;
                RefreshDashboardNow();
            }
            else if (widgetVisible && !dashboardVisible && LastHardware != null)
            {
                RaiseWidgetValues();
            }
        }

        private void RefreshDashboardNow()
        {
            if (!_dashboardVisible || LastHardware == null || LastNetwork == null)
            {
                return;
            }

            try
            {
                if (SelectedNav.Page == History)
                {
                    History.Refresh();
                    _lastHistoryRefresh = DateTime.UtcNow;
                }
                else if (SelectedNav.Page == Preferences)
                {
                    Preferences.RefreshAll();
                }

                _totals = _database.GetTotals();
                _lastTotalsLoad = DateTime.UtcNow;
                UpdateDashboard(BuildEffectiveTotals(), true);
            }
            catch (Exception ex)
            {
                if (!_tickErrorLogged)
                {
                    _tickErrorLogged = true;
                    Log.Error("Dashboard refresh failed.", ex);
                }
            }
        }

        private void OnAlertRaised(string title, string message)
        {
            NotificationRequested?.Invoke(title, message);
        }

        private void AccumulateMinute(HardwareSample hardware, NetworkSample network)
        {
            DateTime now = DateTime.Now;
            DateTime minute = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0);

            if (_currentMinute == DateTime.MinValue)
            {
                _currentMinute = minute;
            }
            else if (minute != _currentMinute)
            {
                WriteHardwareMinute(_currentMinute);
                _currentMinute = minute;
            }

            _minuteCpuSum += hardware.CpuPercent;
            _minuteRamSum += hardware.MemoryPercent;
            _minuteGpuSum += hardware.GpuAvailable ? hardware.GpuPercent : 0;
            _minuteDiskSum += hardware.DiskPercent;
            _minuteDownSum += network.DownBps;
            _minuteUpSum += network.UpBps;
            _minuteSamples++;
        }

        private void WriteHardwareMinute(DateTime minute)
        {
            if (_minuteSamples <= 0)
            {
                return;
            }

            try
            {
                long timestamp = new DateTimeOffset(minute).ToUnixTimeSeconds();
                _database.AddHardwareMinute(
                    timestamp,
                    _minuteCpuSum / _minuteSamples,
                    _minuteRamSum / _minuteSamples,
                    _minuteGpuSum / _minuteSamples,
                    _minuteDiskSum / _minuteSamples,
                    _minuteDownSum / _minuteSamples,
                    _minuteUpSum / _minuteSamples);
            }
            catch (Exception ex)
            {
                Log.Error("Failed to persist hardware minute.", ex);
            }
            finally
            {
                _minuteCpuSum = 0;
                _minuteRamSum = 0;
                _minuteGpuSum = 0;
                _minuteDiskSum = 0;
                _minuteDownSum = 0;
                _minuteUpSum = 0;
                _minuteSamples = 0;
            }
        }

        private UsageTotals BuildEffectiveTotals()
        {
            return new UsageTotals
            {
                TodayDown = _totals.TodayDown + _pendingDown,
                TodayUp = _totals.TodayUp + _pendingUp,
                WeekDown = _totals.WeekDown + _pendingDown,
                WeekUp = _totals.WeekUp + _pendingUp,
                MonthDown = _totals.MonthDown + _pendingDown,
                MonthUp = _totals.MonthUp + _pendingUp,
                AllDown = _totals.AllDown + _pendingDown,
                AllUp = _totals.AllUp + _pendingUp
            };
        }

        private void Flush()
        {
            long down = _pendingDown;
            long up = _pendingUp;
            if (down <= 0 && up <= 0)
            {
                _lastFlush = DateTime.UtcNow;
                return;
            }

            try
            {
                DateTime now = DateTime.Now;
                long timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                long minuteTimestamp = timestamp / 60 * 60;

                _database.InsertTraffic(timestamp, down, up);
                _database.AddDailyUsage(now, down, up);

                List<ProcessTrafficDelta> deltas = _processNetwork.DrainDatabaseDeltas();
                _database.AddProcessTraffic(minuteTimestamp, deltas);

                _totals.TodayDown += down;
                _totals.TodayUp += up;
                _totals.WeekDown += down;
                _totals.WeekUp += up;
                _totals.MonthDown += down;
                _totals.MonthUp += up;
                _totals.AllDown += down;
                _totals.AllUp += up;

                _pendingDown = 0;
                _pendingUp = 0;
            }
            catch (Exception ex)
            {
                Log.Error("Failed to flush usage data.", ex);
            }
            finally
            {
                _lastFlush = DateTime.UtcNow;
            }
        }

        public void ApplySettings()
        {
            try
            {
                ThemeManager.Apply(Settings.Current.Theme);
                Format.Mode = Settings.Current.SpeedDisplayMode;
                _timer.Interval = TimeSpan.FromMilliseconds(Math.Max(250, Settings.Current.RefreshIntervalMs));
                _gpuMonitor.SetInterval(Settings.Current.GpuIntervalMs);
                _processNetwork.SetInterval(Settings.Current.ProcessSampleIntervalMs);
                StartupService.SetEnabled(Settings.Current.StartWithWindows);
                _taskbar.Apply(Settings.Current);

                OnPropertyChanged(nameof(WidgetShowCpu));
                OnPropertyChanged(nameof(WidgetShowRam));
                OnPropertyChanged(nameof(WidgetShowGpu));
                OnPropertyChanged(nameof(WidgetShowDownload));
                OnPropertyChanged(nameof(WidgetShowUpload));

                SettingsChanged?.Invoke();
            }
            catch (Exception ex)
            {
                Log.Error("Failed to apply settings.", ex);
            }
        }

        public void SetStartWithWindows(bool enabled)
        {
            Settings.Current.StartWithWindows = enabled;
            Settings.Save();
            StartupService.SetEnabled(enabled);
            Preferences.RefreshAll();
            OnPropertyChanged(nameof(WidgetShowCpu));
            OnPropertyChanged(nameof(WidgetShowRam));
            OnPropertyChanged(nameof(WidgetShowGpu));
            OnPropertyChanged(nameof(WidgetShowDownload));
            OnPropertyChanged(nameof(WidgetShowUpload));
        }

        public void SetWidgetVisible(bool visible)
        {
            Settings.Current.ShowFloatingWidget = visible;
            Settings.Save();
            Preferences.RefreshAll();
            SettingsChanged?.Invoke();
        }

        public void SetNav(string title)
        {
            NavItem? item = NavItems.FirstOrDefault(nav => nav.Title == title);
            if (item != null)
            {
                SelectedNav = item;
            }
        }

        private void OnNavigationChanged()
        {
            if (SelectedNav.Page == History)
            {
                History.Refresh();
                _lastHistoryRefresh = DateTime.UtcNow;
            }
            else if (SelectedNav.Page == Preferences)
            {
                Preferences.RefreshAll();
            }

            RefreshDashboardNow();
        }

        private void OnHistoryReset()
        {
            _totals = new UsageTotals();
            _lastTotalsLoad = DateTime.MinValue;
            _lastHistoryRefresh = DateTime.MinValue;
            Applications.Reload();
            History.Refresh();
        }

        private void RaiseWidgetValues()
        {
            OnPropertyChanged(nameof(WidgetCpu));
            OnPropertyChanged(nameof(WidgetRam));
            OnPropertyChanged(nameof(WidgetGpu));
            OnPropertyChanged(nameof(WidgetDown));
            OnPropertyChanged(nameof(WidgetUp));
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            _timer.Stop();
            Preferences.Changed -= ApplySettings;
            Preferences.ResetPerformed -= OnHistoryReset;
            _alerts.Raised -= OnAlertRaised;

            Flush();
            WriteHardwareMinute(_currentMinute);
            Settings.Save();

            _processNetwork.Dispose();
            _taskbar.Dispose();
            _network.Dispose();
            _hardware.Dispose();
            _gpuMonitor.Dispose();
            _database.Dispose();
        }
    }
}
