using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using PcMonitor.Infrastructure;
using PcMonitor.Models;
using PcMonitor.Services;
using PcMonitor.ViewModels;
using PcMonitor.Views;

namespace PcMonitor
{
    public partial class App : Application
    {
        private Mutex? _mutex;
        private bool _hasMutex;
        private MainViewModel? _viewModel;
        private TrayService? _tray;
        private MainWindow? _window;
        private FloatingWidget? _widget;
        private EventWaitHandle? _exitSignal;
        private bool _settingsSaved;

        public static bool IsExiting { get; private set; }

        public static void RequestExit()
        {
            IsExiting = true;
            Log.Info("Exit requested.");

            Application? app = Current;
            if (app == null)
            {
                return;
            }

            if (!app.Dispatcher.CheckAccess())
            {
                app.Dispatcher.BeginInvoke(new Action(() => app.Shutdown()));
                return;
            }

            app.Shutdown();
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            bool startMinimized = e.Args.Any(arg =>
                arg.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
            bool elevatedLaunch = e.Args.Any(arg =>
                arg.Equals("--elevated", StringComparison.OrdinalIgnoreCase));

            if (!AcquireSingleInstance())
            {
                Shutdown();
                return;
            }

            StartExitListener();

            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
                Log.Error("Unhandled background exception.", args.ExceptionObject as Exception);
            SessionEnding += OnSessionEnding;

            try
            {
                SettingsService settings = new SettingsService();
                settings.Load();
                ThemeManager.Apply(settings.Current.Theme);
                Log.Info("PcMonitor starting. Elevated=" + ElevationService.IsElevated +
                         " (requested=" + elevatedLaunch + ")");

                _viewModel = new MainViewModel(settings);
                _viewModel.SettingsChanged += ApplyShellSettings;

                _window = new MainWindow { DataContext = _viewModel };
                _window.Closing += OnMainWindowClosing;
                _window.IsVisibleChanged += (_, _) => UpdateRenderingVisibility();
                _window.StateChanged += (_, _) => UpdateRenderingVisibility();
                MainWindow = _window;

                _widget = new FloatingWidget { DataContext = _viewModel };
                _widget.HideRequested += () => SetWidgetVisible(false);
                _widget.IsVisibleChanged += (_, _) => UpdateRenderingVisibility();
                RestoreWidgetPosition();

                _tray = new TrayService(
                    ShowDashboard,
                    OpenSettings,
                    SetWidgetVisible,
                    () => _viewModel.Settings.Current.ShowFloatingWidget,
                    () => _viewModel.Settings.Current.StartWithWindows,
                    enabled => _viewModel.SetStartWithWindows(enabled));

                _viewModel.TrayUpdateRequested += UpdateTray;
                _viewModel.NotificationRequested += (title, message) => _tray?.Notify(title, message);

                _viewModel.Start();
                ApplyShellSettings();

                bool minimized = startMinimized || settings.Current.StartMinimized;
                if (!minimized)
                {
                    ShowDashboard();
                }

                Log.Info("Startup complete. Window visible=" + !minimized + ".");
            }
            catch (Exception ex)
            {
                Log.Error("Startup failed.", ex);
                MessageBox.Show(
                    "PcMonitor could not start:" + Environment.NewLine + Environment.NewLine + ex.Message,
                    "PcMonitor",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                RequestExit();
            }
        }

        private bool AcquireSingleInstance()
        {
            try
            {
                _mutex = new Mutex(false, @"Global\PcMonitor.SingleInstance");
                try
                {
                    _hasMutex = _mutex.WaitOne(TimeSpan.FromSeconds(8));
                }
                catch (AbandonedMutexException)
                {
                    _hasMutex = true;
                }

                if (!_hasMutex)
                {
                    Log.Info("Another PcMonitor instance is already running; exiting.");
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("Single-instance check failed; continuing.", ex);
                return true;
            }
        }

        private void StartExitListener()
        {
            try
            {
                _exitSignal = new EventWaitHandle(
                    false,
                    EventResetMode.AutoReset,
                    @"Global\PcMonitor.ExitRequested");

                var listener = new Thread(() =>
                {
                    try
                    {
                        _exitSignal.WaitOne();
                        Log.Info("Exit signal received from installer.");
                        Dispatcher.BeginInvoke(new Action(RequestExit));
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                    catch (Exception ex)
                    {
                        Log.Error("Exit listener failed.", ex);
                    }
                })
                {
                    IsBackground = true,
                    Name = "PcMonitor exit listener"
                };
                listener.Start();
            }
            catch (Exception ex)
            {
                Log.Error("Could not create the installer exit signal.", ex);
            }
        }

        private void UpdateTray()
        {
            if (_tray == null || _viewModel == null)
            {
                return;
            }

            HardwareSample? hardware = _viewModel.LastHardware;
            NetworkSample? network = _viewModel.LastNetwork;
            if (hardware == null || network == null)
            {
                return;
            }

            _tray.Update(hardware, network, _viewModel.Settings.Current);
        }

        private void ShowDashboard()
        {
            if (_window == null)
            {
                return;
            }

            if (!_window.IsVisible)
            {
                _window.Show();
            }
            if (_window.WindowState == WindowState.Minimized)
            {
                _window.WindowState = WindowState.Normal;
            }
            _window.Activate();
            UpdateRenderingVisibility();
        }

        private void OpenSettings()
        {
            ShowDashboard();
            _viewModel?.SetNav("Settings");
        }

        private void SetWidgetVisible(bool visible)
        {
            if (_viewModel == null)
            {
                return;
            }
            _viewModel.SetWidgetVisible(visible);
        }

        private void ApplyShellSettings()
        {
            if (_viewModel == null || _widget == null)
            {
                return;
            }

            try
            {
                bool show = _viewModel.Settings.Current.ShowFloatingWidget;
                if (show)
                {
                    if (!_widget.IsVisible)
                    {
                        ClampWidgetPosition();
                        _widget.Show();
                    }
                }
                else if (_widget.IsVisible)
                {
                    _widget.Hide();
                }
            }
            catch (Exception ex)
            {
                Log.Error("Failed to apply widget visibility.", ex);
            }
            finally
            {
                UpdateRenderingVisibility();
            }
        }

        private void UpdateRenderingVisibility()
        {
            if (_viewModel == null)
            {
                return;
            }

            bool windowVisible = _window != null &&
                                 _window.IsVisible &&
                                 _window.WindowState != WindowState.Minimized;
            bool widgetVisible = _widget != null && _widget.IsVisible;
            _viewModel.SetDashboardVisible(windowVisible, widgetVisible);
        }

        private void RestoreWidgetPosition()
        {
            if (_viewModel == null || _widget == null)
            {
                return;
            }

            double? left = _viewModel.Settings.Current.WidgetLeft;
            double? top = _viewModel.Settings.Current.WidgetTop;
            if (left.HasValue && top.HasValue)
            {
                _widget.Left = left.Value;
                _widget.Top = top.Value;
            }
            else
            {
                Rect area = SystemParameters.WorkArea;
                _widget.Left = Math.Max(area.Left + 24, area.Right - 480);
                _widget.Top = Math.Max(area.Top + 24, area.Bottom - 90);
            }

            _widget.LocationChanged += (_, _) =>
            {
                if (_viewModel == null)
                {
                    return;
                }
                _viewModel.Settings.Current.WidgetLeft = _widget.Left;
                _viewModel.Settings.Current.WidgetTop = _widget.Top;
            };
        }

        private void ClampWidgetPosition()
        {
            if (_widget == null)
            {
                return;
            }

            Rect area = SystemParameters.WorkArea;
            if (_widget.Left < area.Left || _widget.Left > area.Right - 80 ||
                _widget.Top < area.Top || _widget.Top > area.Bottom - 40)
            {
                _widget.Left = Math.Max(area.Left + 24, area.Right - 480);
                _widget.Top = Math.Max(area.Top + 24, area.Bottom - 90);
            }
        }

        private void OnMainWindowClosing(object? sender, CancelEventArgs e)
        {
            if (IsExiting || _viewModel == null)
            {
                return;
            }

            if (_viewModel.Settings.Current.MinimizeToTray)
            {
                e.Cancel = true;
                _window?.Hide();
            }
            else
            {
                e.Cancel = true;
                RequestExit();
            }
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            Log.Error("Unhandled UI exception.", e.Exception);
            e.Handled = true;
        }

        private void OnSessionEnding(object sender, SessionEndingCancelEventArgs e)
        {
            try
            {
                _viewModel?.Dispose();
            }
            catch (Exception ex)
            {
                Log.Error("Session-ending cleanup failed.", ex);
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            Log.Info("PcMonitor exiting.");
            try
            {
                if (_viewModel != null && !_settingsSaved)
                {
                    _settingsSaved = true;
                    _viewModel.Settings.Save();
                }
                _tray?.Dispose();
                _viewModel?.Dispose();
                _exitSignal?.Dispose();
                _exitSignal = null;
            }
            catch (Exception ex)
            {
                Log.Error("Shutdown cleanup failed.", ex);
            }
            finally
            {
                _tray = null;
                _viewModel = null;

                if (_hasMutex && _mutex != null)
                {
                    try
                    {
                        _mutex.ReleaseMutex();
                    }
                    catch
                    {
                    }
                }
                _mutex?.Dispose();
                _mutex = null;
            }

            base.OnExit(e);
        }
    }
}
