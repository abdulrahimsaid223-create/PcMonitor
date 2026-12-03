using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using PcMonitor.Infrastructure;
using PcMonitor.Models;

namespace PcMonitor.Services
{
    /// <summary>
    /// Hosts a live hardware readout inside the Windows taskbar.
    ///
    /// Windows has no public API for taskbar content (deskbands do not exist on
    /// Windows 11), so - like TrafficMonitor - this creates a dedicated Win32
    /// window, reparents it into the shell taskbar with SetParent, marks it
    /// WS_CHILD and positions it with SetWindowPos. On Windows 10 the task list
    /// window is narrowed to reserve room and restored afterwards; on Windows 11
    /// the readout sits immediately left of TrayNotifyWnd.
    ///
    /// The window is clipped by, moves with and hides with the real taskbar. It
    /// never falls back to a floating overlay: if embedding fails the window is
    /// hidden, the reason is exposed through <see cref="Status"/> and embedding
    /// is retried automatically (and via <see cref="Reattach"/>).
    /// </summary>
    public sealed class TaskbarPanelService : IDisposable
    {
        private const string WindowClassName = "PcMonitorTaskbarWindow";
        private const string WindowTitle = "PcMonitor taskbar readout";
        private const int ClassAlreadyExists = 1410;

        private static readonly object ClassGate = new object();

        private IntPtr _shell;
        private IntPtr _parent;
        private IntPtr _hwnd;
        private IntPtr _minWnd;
        private bool _isWindows11;
        private bool _hasMinOriginal;
        private bool _taskListShrunk;
        private Native.Rect _minOriginal;
        private int _dpi = 96;
        private ushort _classAtom;
        private Native.WndProcDelegate? _wndProc;
        private bool _disposed;

        private AppSettings _settings = new AppSettings();
        private HardwareSample? _hardware;
        private NetworkSample? _network;
        private DateTime _lastRender = DateTime.MinValue;
        private DateTime _lastAttachLog = DateTime.MinValue;

        private List<TaskbarSegment> _currentSegments = new List<TaskbarSegment>();
        private TaskbarTheme _theme = TaskbarTheme.Resolve(new AppSettings());
        private bool _themeDirty = true;
        private string _renderSignature = string.Empty;
        private int _lastX;
        private int _lastY;
        private int _lastWidth;
        private int _lastHeight;

        private string _fontFamily = string.Empty;
        private double _fontSize;
        private int _fontDpi;
        private IntPtr _labelFont;
        private IntPtr _valueFont;

        private IntPtr _memDc;
        private IntPtr _memBitmap;
        private int _memWidth;
        private int _memHeight;

        private string _status = "Taskbar readout is off.";

        public TaskbarPanelService()
        {
            _isWindows11 = Native.IsWindows11();
        }

        public string Status => _status;

        public bool IsEmbedded =>
            _hwnd != IntPtr.Zero &&
            Native.IsWindow(_hwnd) &&
            (Native.GetParent(_hwnd) == _parent ||
             Native.GetWindow(_hwnd, Native.GwOwner) == _parent ||
             Native.GetAncestor(_hwnd, Native.GaParent) == _parent);

        public void Apply(AppSettings settings)
        {
            _settings = settings;
            _themeDirty = true;
            _renderSignature = string.Empty;
            if (!settings.ShowTaskbarPanel)
            {
                DestroyPanel();
                SetStatus("Taskbar readout is off.");
                return;
            }

            if (EnsureAttached() && _hardware != null && _network != null)
            {
                Render(true);
            }
        }

        public void Update(HardwareSample hardware, NetworkSample network, AppSettings settings)
        {
            _settings = settings;
            _hardware = hardware;
            _network = network;

            if (!settings.ShowTaskbarPanel)
            {
                if (_hwnd != IntPtr.Zero)
                {
                    DestroyPanel();
                }
                SetStatus("Taskbar readout is off.");
                return;
            }

            int interval = Math.Max(250, settings.TaskbarUpdateMs);
            DateTime now = DateTime.UtcNow;
            if ((now - _lastRender).TotalMilliseconds < interval)
            {
                return;
            }

            // Advance the clock before attach/layout checks. Hidden taskbars,
            // full-screen apps and Explorer restarts then retry at the configured
            // cadence instead of doing the probe on every UI tick.
            _lastRender = now;

            if (!EnsureAttached())
            {
                return;
            }

            Render(false);
        }

        /// <summary>Destroys and recreates the embedded window. Used by the UI retry button.</summary>
        public void Reattach()
        {
            DestroyPanel();
            if (!_settings.ShowTaskbarPanel)
            {
                return;
            }

            if (EnsureAttached() && _hardware != null && _network != null)
            {
                Render(true);
            }
        }

        private bool EnsureAttached()
        {
            try
            {
                IntPtr shell = Native.FindWindowW("Shell_TrayWnd", null);
                if (shell == IntPtr.Zero)
                {
                    DestroyPanel();
                    SetStatus("Windows taskbar not found (Explorer may be restarting). Retrying every second.");
                    return false;
                }

                ResolveHost(shell, out IntPtr parent, out IntPtr minWnd);
                int dpi = Native.GetDpiForWindowSafe(shell);

                bool stale = _hwnd == IntPtr.Zero ||
                             !Native.IsWindow(_hwnd) ||
                             _parent != parent ||
                             _minWnd != minWnd ||
                             dpi != _dpi ||
                             (minWnd != IntPtr.Zero && !Native.IsWindow(minWnd));

                if (stale)
                {
                    DestroyPanel();

                    _shell = shell;
                    _parent = parent;
                    _minWnd = minWnd;
                    _dpi = dpi;

                    if (!CreatePanel())
                    {
                        return false;
                    }

                    CaptureTaskList();
                    UpdateFonts(true);
                }

                return true;
            }
            catch (Exception ex)
            {
                DestroyPanel();
                SetStatus("Taskbar embedding failed: " + ex.Message + " Retrying every second.");
                LogAttachFailure(ex);
                return false;
            }
        }

        private void ResolveHost(IntPtr shell, out IntPtr parent, out IntPtr minWnd)
        {
            minWnd = IntPtr.Zero;

            if (_isWindows11)
            {
                parent = shell;
                return;
            }

            IntPtr bar = Native.FindWindowExW(shell, IntPtr.Zero, "ReBarWindow32", null);
            if (bar == IntPtr.Zero)
            {
                bar = Native.FindWindowExW(shell, IntPtr.Zero, "WorkerW", null);
            }

            if (bar == IntPtr.Zero)
            {
                // Very old or heavily modified shells: fall back to the taskbar
                // itself and place the readout left of the notification area.
                parent = shell;
                return;
            }

            parent = bar;
            minWnd = Native.FindWindowExW(bar, IntPtr.Zero, "MSTaskSwWClass", null);
            if (minWnd == IntPtr.Zero)
            {
                minWnd = Native.FindWindowExW(bar, IntPtr.Zero, "MSTaskListWClass", null);
            }
        }

        private bool CreatePanel()
        {
            EnsureWindowClass();

            IntPtr createOwner = _isWindows11 ? _parent : IntPtr.Zero;
            _hwnd = Native.CreateWindowExW(
                Native.WsExToolWindow | Native.WsExNoActivate,
                WindowClassName,
                WindowTitle,
                Native.WsPopup | Native.WsClipSiblings,
                0,
                0,
                0,
                0,
                createOwner,
                IntPtr.Zero,
                Native.GetModuleHandleW(null),
                IntPtr.Zero);

            if (_hwnd == IntPtr.Zero)
            {
                int error = Marshal.GetLastWin32Error();
                SetStatus("Could not create the taskbar window (Win32 error " + error + "). Retrying every second.");
                LogAttachFailure(new Win32Exception(error));
                return false;
            }

            long style = Native.GetWindowLongPtr(_hwnd, Native.GwlStyle).ToInt64();
            long exStyle = Native.GetWindowLongPtr(_hwnd, Native.GwlExStyle).ToInt64();
            exStyle |= Native.WsExToolWindow | Native.WsExNoActivate;

            if (!_isWindows11)
            {
                // Windows 10: a real WS_CHILD of the task list host, clipped and
                // moved by the shell itself.
                style &= ~(long)Native.WsPopup;
                style |= Native.WsChild | Native.WsClipSiblings | Native.WsVisible;
            }
            else
            {
                // Windows 11 composites the taskbar with a DirectComposition
                // surface that paints over child windows. Keep a taskbar-owned
                // popup instead: the taskbar is its owner, it is topmost, and it
                // is hidden with the taskbar. This is the same window model
                // TrafficMonitor uses (its taskbar dialog is WS_POPUP).
                style |= Native.WsPopup | Native.WsClipSiblings;
            }

            Native.SetWindowLongPtr(_hwnd, Native.GwlStyle, new IntPtr(style));
            Native.SetWindowLongPtr(_hwnd, Native.GwlExStyle, new IntPtr(exStyle));

            if (!_isWindows11)
            {
                Native.SetParent(_hwnd, _parent);
                int setParentError = Marshal.GetLastWin32Error();
                IntPtr actualParent = Native.GetParent(_hwnd);
                IntPtr ancestor = Native.GetAncestor(_hwnd, Native.GaParent);
                if (actualParent != _parent && ancestor != _parent)
                {
                    Native.DestroyWindow(_hwnd);
                    _hwnd = IntPtr.Zero;
                    SetStatus("Windows refused to embed the readout in the taskbar (Win32 error " + setParentError + "). Retrying every second.");
                    LogAttachFailure(new Win32Exception(setParentError));
                    return false;
                }
            }
            else if (Native.GetWindow(_hwnd, Native.GwOwner) != _parent)
            {
                Native.DestroyWindow(_hwnd);
                _hwnd = IntPtr.Zero;
                SetStatus("Windows refused to attach the readout to the taskbar. Retrying every second.");
                return false;
            }

            Native.SetWindowPos(
                _hwnd,
                IntPtr.Zero,
                0,
                0,
                0,
                0,
                Native.SwpNoActivate | Native.SwpNoZOrder | Native.SwpFrameChanged | Native.SwpHide);

            LogAttachSuccess();
            return true;
        }

        private void CaptureTaskList()
        {
            _hasMinOriginal = false;
            if (_minWnd == IntPtr.Zero || !Native.IsWindow(_minWnd))
            {
                return;
            }

            if (!Native.GetWindowRect(_minWnd, out Native.Rect rect))
            {
                return;
            }

            Native.MapWindowPoints(IntPtr.Zero, _parent, ref rect, 2);
            _minOriginal = rect;
            _hasMinOriginal = rect.Right > rect.Left && rect.Bottom > rect.Top;
        }

        private void Render(bool force)
        {
            try
            {
                _lastRender = DateTime.UtcNow;
                if (_hwnd == IntPtr.Zero || !Native.IsWindow(_hwnd))
                {
                    return;
                }

                List<TaskbarSegment> segments = BuildSegments();
                UpdateFonts(false);

                if (_themeDirty || force)
                {
                    _theme = TaskbarTheme.Resolve(_settings);
                    _themeDirty = false;
                }

                if (segments.Count == 0)
                {
                    _currentSegments = segments;
                    _renderSignature = string.Empty;
                    Native.ShowWindow(_hwnd, Native.SwHide);
                    SetStatus("Embedded in the taskbar, but no indicators are enabled.");
                    return;
                }

                double scale = _dpi / 96.0;
                int padding = Scale(_settings.TaskbarPadding);
                int spacing = Scale(_settings.TaskbarItemSpacing);
                int valueGap = Scale(4);

                int contentWidth = padding * 2;
                for (int i = 0; i < segments.Count; i++)
                {
                    TaskbarSegment segment = segments[i];
                    if (i > 0)
                    {
                        contentWidth += spacing;
                    }

                    segment.LabelWidth = Measure(segment.Label, _labelFont);
                    segment.ValueWidth = Measure(segment.Value, _valueFont);
                    contentWidth += segment.LabelWidth;
                    if (segment.LabelWidth > 0)
                    {
                        contentWidth += valueGap;
                    }
                    contentWidth += segment.ValueWidth;
                }

                if (!TryLayout(contentWidth, scale, out Native.Point point, out int width, out int height))
                {
                    _renderSignature = string.Empty;
                    return;
                }

                string signature = BuildRenderSignature(segments, point.X, point.Y, width, height);
                if (!force &&
                    signature == _renderSignature &&
                    point.X == _lastX &&
                    point.Y == _lastY &&
                    width == _lastWidth &&
                    height == _lastHeight)
                {
                    _currentSegments = segments;
                    return;
                }

                IntPtr insertAfter = _isWindows11 ? Native.HwndTopmost : IntPtr.Zero;

                if (force || _lastWidth != width || _lastHeight != height)
                {
                    Native.SetWindowPos(
                        _hwnd,
                        insertAfter,
                        point.X,
                        point.Y,
                        width,
                        height,
                        Native.SwpNoActivate | Native.SwpShowWindow);
                }
                else
                {
                    Native.SetWindowPos(
                        _hwnd,
                        insertAfter,
                        point.X,
                        point.Y,
                        0,
                        0,
                        Native.SwpNoActivate | Native.SwpNoSize | Native.SwpShowWindow);
                }

                _currentSegments = segments;
                _renderSignature = signature;
                _lastX = point.X;
                _lastY = point.Y;
                _lastWidth = width;
                _lastHeight = height;
                Native.InvalidateRect(_hwnd, IntPtr.Zero, false);
            }
            catch (Exception ex)
            {
                DestroyPanel();
                SetStatus("Taskbar refresh failed: " + ex.Message + " Retrying every second.");
                LogAttachFailure(ex);
            }
        }

        private string BuildRenderSignature(List<TaskbarSegment> segments, int x, int y, int width, int height)
        {
            System.Text.StringBuilder builder = new System.Text.StringBuilder(segments.Count * 32);
            builder.Append(x).Append(',').Append(y).Append(',')
                .Append(width).Append('x').Append(height).Append('|')
                .Append(_theme.Background.ToArgb()).Append('|');
            foreach (TaskbarSegment segment in segments)
            {
                builder.Append(segment.Label).Append('\u001F')
                    .Append(segment.Value).Append('\u001E');
            }
            return builder.ToString();
        }

        private bool TryLayout(int contentWidth, double scale, out Native.Point point, out int width, out int height)
        {
            point = default;
            width = 0;
            height = 0;

            if (!Native.GetWindowRect(_shell, out Native.Rect shellRect))
            {
                SetStatus("Windows taskbar not found (Explorer may be restarting). Retrying every second.");
                return false;
            }

            int shellWidth = shellRect.Right - shellRect.Left;
            int shellHeight = shellRect.Bottom - shellRect.Top;
            if (shellWidth <= 0 || shellHeight <= 0)
            {
                return false;
            }

            if (!IsTaskbarOnScreen(shellRect, out int visibleHeight))
            {
                Native.ShowWindow(_hwnd, Native.SwHide);
                SetStatus("The taskbar is hidden. The readout will appear when the taskbar is shown.");
                return false;
            }

            if (IsFullscreenAppActive())
            {
                Native.ShowWindow(_hwnd, Native.SwHide);
                SetStatus("Hidden while a full-screen app is active.");
                return false;
            }

            if (shellHeight >= shellWidth)
            {
                Native.ShowWindow(_hwnd, Native.SwHide);
                SetStatus("The taskbar is vertical. The readout supports horizontal taskbars (bottom or top).");
                return false;
            }

            int gap = Scale(4);
            int panelHeight = Math.Max(Scale(16), Math.Min(Math.Min(shellHeight - gap * 2, visibleHeight - gap), Scale(34)));
            if (panelHeight <= 0)
            {
                Native.ShowWindow(_hwnd, Native.SwHide);
                SetStatus("The taskbar is hidden. The readout will appear when the taskbar is shown.");
                return false;
            }

            if (_isWindows11 || _minWnd == IntPtr.Zero || !_hasMinOriginal)
            {
                IntPtr tray = Native.FindWindowExW(_shell, IntPtr.Zero, "TrayNotifyWnd", null);
                int right;
                string mode;
                if (tray != IntPtr.Zero && Native.GetWindowRect(tray, out Native.Rect trayRect))
                {
                    right = trayRect.Left - gap;
                }
                else
                {
                    right = shellRect.Right - Scale(170);
                }
                mode = tray == IntPtr.Zero ? "tray-relative fallback" : "notification area";

                // On a centred Windows 11 taskbar, sitting immediately left of
                // the Start button avoids covering the running-app icons.
                if (_isWindows11 && IsTaskbarCentered())
                {
                    IntPtr start = Native.FindWindowExW(_shell, IntPtr.Zero, "Start", null);
                    if (start != IntPtr.Zero && Native.GetWindowRect(start, out Native.Rect startRect))
                    {
                        int startRight = startRect.Left - gap;
                        if (contentWidth <= startRight - (shellRect.Left + gap))
                        {
                            right = startRight;
                            mode = "start button";
                        }
                    }
                }

                int leftLimit = shellRect.Left + gap;
                int available = Math.Max(1, right - leftLimit);
                if (available < Scale(40))
                {
                    Native.ShowWindow(_hwnd, Native.SwHide);
                    SetStatus("Waiting for the taskbar to finish loading. Retrying every second.");
                    return false;
                }

                width = Math.Min(contentWidth, available);
                int left = Math.Max(leftLimit, right - width);
                int top = shellRect.Top + (shellHeight - panelHeight) / 2;

                if (_isWindows11)
                {
                    point = new Native.Point { X = left, Y = top };
                }
                else
                {
                    var screenPoint = new Native.Point { X = left, Y = top };
                    Native.MapWindowPoints(IntPtr.Zero, _parent, ref screenPoint, 1);
                    point = screenPoint;
                }

                height = panelHeight;

                SetStatus(BuildStatus(shellRect, mode));
                return true;
            }

            // Windows 10: reserve room by narrowing the task list, then sit in the
            // freed space. Explorer may restore the width; it is re-applied on the
            // next refresh if that happens.
            width = Math.Min(contentWidth, Math.Max(1, _minOriginal.Right - _minOriginal.Left - gap));
            int reserved = Math.Min(width + gap, Math.Max(1, _minOriginal.Right - _minOriginal.Left - 1));
            int newMinWidth = Math.Max(1, (_minOriginal.Right - _minOriginal.Left) - reserved);

            ApplyTaskListWidth(newMinWidth);
            point = new Native.Point
            {
                X = _minOriginal.Right - width,
                Y = _minOriginal.Top + ((_minOriginal.Bottom - _minOriginal.Top) - panelHeight) / 2
            };
            height = panelHeight;

            SetStatus(BuildStatus(shellRect, "classic task list"));
            return true;
        }

        private void ApplyTaskListWidth(int newWidth)
        {
            if (_minWnd == IntPtr.Zero || !_hasMinOriginal || !Native.IsWindow(_minWnd))
            {
                return;
            }

            if (Native.GetWindowRect(_minWnd, out Native.Rect current))
            {
                Native.MapWindowPoints(IntPtr.Zero, _parent, ref current, 2);
                if (current.Left == _minOriginal.Left &&
                    current.Width == newWidth &&
                    current.Top == _minOriginal.Top &&
                    current.Height == _minOriginal.Height)
                {
                    _taskListShrunk = true;
                    return;
                }
            }

            Native.SetWindowPos(
                _minWnd,
                IntPtr.Zero,
                _minOriginal.Left,
                _minOriginal.Top,
                newWidth,
                _minOriginal.Bottom - _minOriginal.Top,
                Native.SwpNoActivate | Native.SwpNoZOrder);
            _taskListShrunk = true;
        }

        private void RestoreTaskList()
        {
            if (!_taskListShrunk || !_hasMinOriginal || _minWnd == IntPtr.Zero || !Native.IsWindow(_minWnd))
            {
                _taskListShrunk = false;
                return;
            }

            Native.SetWindowPos(
                _minWnd,
                IntPtr.Zero,
                _minOriginal.Left,
                _minOriginal.Top,
                _minOriginal.Right - _minOriginal.Left,
                _minOriginal.Bottom - _minOriginal.Top,
                Native.SwpNoActivate | Native.SwpNoZOrder);
            _taskListShrunk = false;
        }

        private string BuildStatus(Native.Rect shell, string placement)
        {
            string os = _isWindows11 ? "Windows 11" : "Windows 10";
            string edge = GetTaskbarEdge(shell);
            string alignment = _isWindows11 ? GetTaskbarAlignment() : string.Empty;
            string suffix = string.IsNullOrEmpty(alignment) ? edge : edge + ", " + alignment;
            return string.Format(
                "Attached to the {0} taskbar ({1}) via {2}. {3} DPI.",
                os,
                suffix,
                placement,
                _dpi);
        }

        private static string GetTaskbarEdge(Native.Rect shell)
        {
            IntPtr monitor = Native.MonitorFromWindow(
                Native.FindWindowW("Shell_TrayWnd", null),
                Native.MonitorDefaultToNearest);
            var info = new Native.MonitorInfo { cbSize = Marshal.SizeOf<Native.MonitorInfo>() };
            if (monitor != IntPtr.Zero && Native.GetMonitorInfoW(monitor, ref info))
            {
                Native.Rect bounds = info.rcMonitor;
                int mid = (shell.Top + shell.Bottom) / 2;
                int worldMid = (bounds.Top + bounds.Bottom) / 2;
                return mid < worldMid ? "top" : "bottom";
            }

            return "bottom";
        }

        private static bool IsTaskbarCentered()
        {
            try
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
                object? value = key?.GetValue("TaskbarAl");
                return value is not int alignment || alignment != 0;
            }
            catch
            {
            }

            return false;
        }

        private static string GetTaskbarAlignment()
        {
            return IsTaskbarCentered() ? "centered" : "left-aligned";
        }

        private static bool IsFullscreenAppActive()
        {
            try
            {
                if (Native.SHQueryUserNotificationState(out int state) == 0 &&
                    (state == Native.QunsRunningD3DFullScreen || state == Native.QunsPresentationMode))
                {
                    return true;
                }
            }
            catch
            {
            }

            return false;
        }

        private void UpdateFonts(bool force)
        {
            string family = string.IsNullOrWhiteSpace(_settings.TaskbarFontFamily)
                ? "Segoe UI"
                : _settings.TaskbarFontFamily.Trim();
            double size = Math.Clamp(_settings.TaskbarFontSize, 6, 32);

            if (!force && _labelFont != IntPtr.Zero && family == _fontFamily && Math.Abs(size - _fontSize) < 0.01 && _dpi == _fontDpi)
            {
                return;
            }

            if (_labelFont != IntPtr.Zero)
            {
                Native.DeleteObject(_labelFont);
                _labelFont = IntPtr.Zero;
            }
            if (_valueFont != IntPtr.Zero)
            {
                Native.DeleteObject(_valueFont);
                _valueFont = IntPtr.Zero;
            }

            int height = -Native.MulDiv((int)Math.Round(size * 10), _dpi, 720);
            _labelFont = Native.CreateFontW(height, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, family);
            _valueFont = Native.CreateFontW(height, 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, 5, 0, family);
            _fontFamily = family;
            _fontSize = size;
            _fontDpi = _dpi;
        }

        private List<TaskbarSegment> BuildSegments()
        {
            var segments = new List<TaskbarSegment>();
            if (_hardware == null || _network == null)
            {
                return segments;
            }

            bool compact = string.Equals(_settings.TaskbarFormat, "Compact", StringComparison.OrdinalIgnoreCase);
            bool valuesOnly = string.Equals(_settings.TaskbarFormat, "Values", StringComparison.OrdinalIgnoreCase);

            IEnumerable<string> order = _settings.TaskbarOrder != null && _settings.TaskbarOrder.Count > 0
                ? _settings.TaskbarOrder
                : new[] { "CPU", "RAM", "GPU", "Download", "Upload", "Disk" };

            foreach (string item in order)
            {
                switch ((item ?? string.Empty).Trim().ToUpperInvariant())
                {
                    case "CPU":
                        if (_settings.TaskbarShowCpu)
                        {
                            AddCpu(segments, compact, valuesOnly);
                        }
                        break;

                    case "RAM":
                        if (_settings.TaskbarShowRam)
                        {
                            AddRam(segments, compact, valuesOnly);
                        }
                        break;

                    case "GPU":
                        if (_settings.TaskbarShowGpu && _hardware.GpuAvailable)
                        {
                            AddGpu(segments, compact, valuesOnly);
                        }
                        break;

                    case "DISK":
                        if (_settings.TaskbarShowDisk)
                        {
                            segments.Add(new TaskbarSegment(
                                compact ? "D" : valuesOnly ? string.Empty : "Disk",
                                Percent(_hardware.DiskPercent)));
                        }
                        break;

                    case "DOWNLOAD":
                        if (_settings.TaskbarShowDownload)
                        {
                            segments.Add(new TaskbarSegment(
                                valuesOnly && !compact ? string.Empty : "\u2193",
                                Speed(_network.DownBps, compact, SpeedChannel.Download)));
                        }
                        break;

                    case "UPLOAD":
                        if (_settings.TaskbarShowUpload)
                        {
                            segments.Add(new TaskbarSegment(
                                valuesOnly && !compact ? string.Empty : "\u2191",
                                Speed(_network.UpBps, compact, SpeedChannel.Upload)));
                        }
                        break;
                }
            }

            return segments;
        }

        private void AddCpu(List<TaskbarSegment> segments, bool compact, bool valuesOnly)
        {
            string label = valuesOnly
                ? string.Empty
                : compact
                    ? "C"
                    : _settings.TaskbarShowCpuModel ? ShortCpu(_hardware!.CpuName) : "CPU";

            string value = Percent(_hardware!.CpuPercent);
            if (_settings.TaskbarShowCpuTemp && _hardware.CpuTemperatureC > 0)
            {
                value += compact
                    ? " " + Math.Round(_hardware.CpuTemperatureC) + "\u00B0"
                    : " \u00B7 " + Math.Round(_hardware.CpuTemperatureC) + "\u00B0C";
            }

            segments.Add(new TaskbarSegment(label, value));
        }

        private void AddRam(List<TaskbarSegment> segments, bool compact, bool valuesOnly)
        {
            string label = valuesOnly ? string.Empty : compact ? "R" : "RAM";
            string value;

            if (_settings.TaskbarShowRamDetail && _hardware!.MemoryTotalGb > 0)
            {
                value = string.Format("{0:0.0}/{1:0.0} GB", _hardware.MemoryUsedGb, _hardware.MemoryTotalGb);
                if (!compact)
                {
                    value += " (" + Percent(_hardware.MemoryPercent) + ")";
                }
            }
            else
            {
                value = Percent(_hardware!.MemoryPercent);
            }

            segments.Add(new TaskbarSegment(label, value));
        }

        private void AddGpu(List<TaskbarSegment> segments, bool compact, bool valuesOnly)
        {
            string label = valuesOnly
                ? string.Empty
                : compact
                    ? "G"
                    : _settings.TaskbarShowGpuModel ? ShortGpu(_hardware!.GpuName) : "GPU";

            string value = Percent(_hardware!.GpuPercent);
            if (_settings.TaskbarShowGpuTemp && _hardware.GpuTemperatureC > 0)
            {
                value += compact
                    ? " " + Math.Round(_hardware.GpuTemperatureC) + "\u00B0"
                    : " \u00B7 " + Math.Round(_hardware.GpuTemperatureC) + "\u00B0C";
            }

            if (_settings.TaskbarShowVram && _hardware.GpuMemoryTotalMb > 0)
            {
                string used = _hardware.GpuMemoryUsedMb >= 1024
                    ? (_hardware.GpuMemoryUsedMb / 1024.0).ToString("0.0")
                    : _hardware.GpuMemoryUsedMb.ToString("0");
                string total = _hardware.GpuMemoryTotalMb >= 1024
                    ? (_hardware.GpuMemoryTotalMb / 1024.0).ToString("0.0")
                    : _hardware.GpuMemoryTotalMb.ToString("0");
                string unit = _hardware.GpuMemoryTotalMb >= 1024 ? "GB" : "MB";
                value += compact
                    ? " " + used + "/" + total + unit[0]
                    : " \u00B7 VRAM " + used + "/" + total + " " + unit;
            }

            segments.Add(new TaskbarSegment(label, value));
        }

        private static string Percent(double value)
        {
            return Math.Round(Math.Clamp(value, 0, 100)).ToString("0") + "%";
        }

        private static string Speed(double bytesPerSecond, bool compact, SpeedChannel channel)
        {
            return compact
                ? Format.CompactSpeed(bytesPerSecond, channel)
                : Format.Speed(bytesPerSecond, channel);
        }

        private static string ShortCpu(string name)
        {
            return Shorten(name, "CPU", "Intel", "Core", "AMD", "Processor");
        }

        private static string ShortGpu(string name)
        {
            return Shorten(name, "GPU", "NVIDIA", "GeForce", "AMD", "Radeon");
        }

        private static string Shorten(string name, params string[] remove)
        {
            string text = name ?? string.Empty;
            foreach (string token in remove)
            {
                text = text.Replace(token, string.Empty, StringComparison.OrdinalIgnoreCase);
            }

            text = text.Replace("(R)", string.Empty).Replace("(TM)", string.Empty);
            text = string.Join(" ", text.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            if (text.Length > 24)
            {
                text = text.Substring(0, 23) + "\u2026";
            }
            return string.IsNullOrWhiteSpace(text) ? "CPU" : text.Trim();
        }

        private bool IsTaskbarOnScreen(Native.Rect shell, out int visibleHeight)
        {
            visibleHeight = 0;
            if (!Native.IsWindowVisible(_shell))
            {
                return false;
            }

            IntPtr monitor = Native.MonitorFromWindow(_shell, Native.MonitorDefaultToNearest);
            var info = new Native.MonitorInfo { cbSize = Marshal.SizeOf<Native.MonitorInfo>() };
            if (monitor != IntPtr.Zero && Native.GetMonitorInfoW(monitor, ref info))
            {
                int top = Math.Max(shell.Top, info.rcMonitor.Top);
                int bottom = Math.Min(shell.Bottom, info.rcMonitor.Bottom);
                visibleHeight = Math.Max(0, bottom - top);
            }
            else
            {
                visibleHeight = shell.Height;
            }

            return visibleHeight >= Scale(12);
        }

        private int Scale(int value)
        {
            return (int)Math.Round(value * _dpi / 96.0);
        }

        private int GetWindowWidth()
        {
            return Native.GetWindowRect(_hwnd, out Native.Rect rect) ? rect.Right - rect.Left : 0;
        }

        private int GetWindowHeight()
        {
            return Native.GetWindowRect(_hwnd, out Native.Rect rect) ? rect.Bottom - rect.Top : 0;
        }

        private void SetStatus(string status)
        {
            if (_disposed || string.Equals(_status, status, StringComparison.Ordinal))
            {
                return;
            }

            _status = status;
            Log.Info("Taskbar: " + status);
        }

        private void LogAttachSuccess()
        {
            if ((DateTime.UtcNow - _lastAttachLog).TotalSeconds < 5)
            {
                return;
            }

            _lastAttachLog = DateTime.UtcNow;
            Log.Info(string.Format(
                "Taskbar window created (hwnd 0x{0:X}, parent 0x{1:X}, {2}, dpi {3}).",
                _hwnd.ToInt64(),
                _parent.ToInt64(),
                _isWindows11 ? "Windows 11 shell" : "classic shell",
                _dpi));
        }

        private void LogAttachFailure(Exception ex)
        {
            if ((DateTime.UtcNow - _lastAttachLog).TotalSeconds < 60)
            {
                return;
            }

            _lastAttachLog = DateTime.UtcNow;
            Log.Error("Taskbar embedding failure.", ex);
        }

        private void EnsureWindowClass()
        {
            if (_classAtom != 0)
            {
                return;
            }

            lock (ClassGate)
            {
                if (_classAtom != 0)
                {
                    return;
                }

                _wndProc = WndProc;
                var windowClass = new Native.WndClassEx
                {
                    cbSize = Marshal.SizeOf<Native.WndClassEx>(),
                    style = Native.CsHRedraw | Native.CsVRedraw,
                    lpfnWndProc = _wndProc,
                    hInstance = Native.GetModuleHandleW(null),
                    hCursor = Native.LoadCursorW(IntPtr.Zero, Native.IdcArrow),
                    lpszClassName = WindowClassName
                };

                _classAtom = Native.RegisterClassExW(ref windowClass);
                if (_classAtom == 0)
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error != ClassAlreadyExists)
                    {
                        throw new Win32Exception(error);
                    }

                    // The class is already registered by this process; reuse it.
                    _classAtom = 1;
                }
            }
        }

        private IntPtr WndProc(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam)
        {
            switch (message)
            {
                case Native.WmPaint:
                    Paint(hWnd);
                    return IntPtr.Zero;

                case Native.WmEraseBackground:
                    return new IntPtr(1);

                case Native.WmNcHitTest:
                    return new IntPtr(Native.HtTransparent);

                case Native.WmMouseActivate:
                    return new IntPtr(Native.MaNoActivate);

                case Native.WmSettingChange:
                case Native.WmThemeChanged:
                case Native.WmDwmColorizationColorChanged:
                    // Colours are cached between paints; refresh them when Windows
                    // changes its theme or accent colour.
                    _theme = TaskbarTheme.Resolve(_settings);
                    _themeDirty = false;
                    _renderSignature = string.Empty;
                    Native.InvalidateRect(hWnd, IntPtr.Zero, false);
                    break;
            }

            return Native.DefWindowProcW(hWnd, message, wParam, lParam);
        }

        private void Paint(IntPtr hWnd)
        {
            Native.BeginPaint(hWnd, out Native.PaintStruct paint);
            try
            {
                if (!Native.GetWindowRect(hWnd, out Native.Rect windowRect))
                {
                    return;
                }

                int width = windowRect.Right - windowRect.Left;
                int height = windowRect.Bottom - windowRect.Top;
                if (width <= 0 || height <= 0 || _labelFont == IntPtr.Zero)
                {
                    return;
                }

                EnsureBackBuffer(paint.hdc, width, height);
                IntPtr dc = _memDc != IntPtr.Zero ? _memDc : paint.hdc;
                PaintContent(dc, width, height);
                if (_memDc != IntPtr.Zero)
                {
                    Native.BitBlt(paint.hdc, 0, 0, width, height, _memDc, 0, 0, Native.SrcCopy);
                }
            }
            finally
            {
                Native.EndPaint(hWnd, ref paint);
            }
        }

        private void PaintContent(IntPtr dc, int width, int height)
        {
            TaskbarTheme theme = _theme;
            IntPtr brush = Native.CreateSolidBrush(theme.BackgroundRef);
            if (brush != IntPtr.Zero)
            {
                var rect = new Native.Rect { Left = 0, Top = 0, Right = width, Bottom = height };
                Native.FillRect(dc, ref rect, brush);
                Native.DeleteObject(brush);
            }

            List<TaskbarSegment> segments = _currentSegments;
            if (segments.Count == 0 || _labelFont == IntPtr.Zero)
            {
                return;
            }

            int padding = Scale(_settings.TaskbarPadding);
            int spacing = Scale(_settings.TaskbarItemSpacing);
            int valueGap = Scale(4);
            int x = padding;

            Native.SetBkMode(dc, Native.Transparent);
            uint labelColor = theme.LabelRef;
            uint valueColor = theme.ValueRef;

            for (int i = 0; i < segments.Count; i++)
            {
                TaskbarSegment segment = segments[i];
                if (i > 0)
                {
                    int separatorX = x + spacing / 2;
                    IntPtr pen = Native.CreatePen(Native.PsSolid, 1, theme.LineRef);
                    if (pen != IntPtr.Zero)
                    {
                        IntPtr oldPen = Native.SelectObject(dc, pen);
                        int top = (int)(height * 0.3);
                        int bottom = (int)(height * 0.7);
                        Native.MoveToEx(dc, separatorX, top, IntPtr.Zero);
                        Native.LineTo(dc, separatorX, bottom);
                        Native.SelectObject(dc, oldPen);
                        Native.DeleteObject(pen);
                    }
                    x += spacing;
                }

                if (!string.IsNullOrEmpty(segment.Label))
                {
                    int labelWidth = segment.LabelWidth;
                    Native.SelectObject(dc, _labelFont);
                    Native.SetTextColor(dc, labelColor);
                    var labelRect = new Native.Rect { Left = x, Top = 0, Right = x + labelWidth + 2, Bottom = height };
                    Native.DrawTextW(dc, segment.Label, segment.Label.Length, ref labelRect,
                        Native.DtLeft | Native.DtVCenter | Native.DtSingleLine | Native.DtNoPrefix);
                    x += labelWidth + valueGap;
                }

                int valueWidth = segment.ValueWidth;
                Native.SelectObject(dc, _valueFont);
                Native.SetTextColor(dc, valueColor);
                var valueRect = new Native.Rect { Left = x, Top = 0, Right = x + valueWidth + 2, Bottom = height };
                Native.DrawTextW(dc, segment.Value, segment.Value.Length, ref valueRect,
                    Native.DtLeft | Native.DtVCenter | Native.DtSingleLine | Native.DtNoPrefix);
                x += valueWidth;
            }
        }

        private void EnsureBackBuffer(IntPtr targetDc, int width, int height)
        {
            if (_memDc != IntPtr.Zero && _memWidth == width && _memHeight == height)
            {
                return;
            }

            if (_memDc != IntPtr.Zero)
            {
                Native.DeleteDC(_memDc);
                _memDc = IntPtr.Zero;
            }
            if (_memBitmap != IntPtr.Zero)
            {
                Native.DeleteObject(_memBitmap);
                _memBitmap = IntPtr.Zero;
            }

            _memDc = Native.CreateCompatibleDC(targetDc);
            if (_memDc == IntPtr.Zero)
            {
                _memWidth = 0;
                _memHeight = 0;
                return;
            }

            _memBitmap = Native.CreateCompatibleBitmap(targetDc, width, height);
            if (_memBitmap == IntPtr.Zero)
            {
                Native.DeleteDC(_memDc);
                _memDc = IntPtr.Zero;
                _memWidth = 0;
                _memHeight = 0;
                return;
            }

            Native.SelectObject(_memDc, _memBitmap);
            _memWidth = width;
            _memHeight = height;
        }

        private int Measure(string text, IntPtr font)
        {
            if (string.IsNullOrEmpty(text) || font == IntPtr.Zero)
            {
                return 0;
            }

            IntPtr dc = Native.GetDC(_hwnd);
            if (dc == IntPtr.Zero)
            {
                return text.Length * 7;
            }

            try
            {
                IntPtr oldFont = Native.SelectObject(dc, font);
                Native.GetTextExtentPoint32W(dc, text, text.Length, out Native.Size size);
                Native.SelectObject(dc, oldFont);
                return size.cx;
            }
            finally
            {
                Native.ReleaseDC(_hwnd, dc);
            }
        }

        private void DestroyPanel()
        {
            try
            {
                RestoreTaskList();

                if (_hwnd != IntPtr.Zero)
                {
                    if (Native.IsWindow(_hwnd))
                    {
                        Native.DestroyWindow(_hwnd);
                    }
                    _hwnd = IntPtr.Zero;
                }

                if (_memDc != IntPtr.Zero)
                {
                    Native.DeleteDC(_memDc);
                    _memDc = IntPtr.Zero;
                }
                if (_memBitmap != IntPtr.Zero)
                {
                    Native.DeleteObject(_memBitmap);
                    _memBitmap = IntPtr.Zero;
                }
                _memWidth = 0;
                _memHeight = 0;

                if (_labelFont != IntPtr.Zero)
                {
                    Native.DeleteObject(_labelFont);
                    _labelFont = IntPtr.Zero;
                }
                if (_valueFont != IntPtr.Zero)
                {
                    Native.DeleteObject(_valueFont);
                    _valueFont = IntPtr.Zero;
                }
            }
            catch (Exception ex)
            {
                Log.Error("Failed to destroy the taskbar window.", ex);
            }
            finally
            {
                _parent = IntPtr.Zero;
                _shell = IntPtr.Zero;
                _minWnd = IntPtr.Zero;
                _hasMinOriginal = false;
                _taskListShrunk = false;
                _renderSignature = string.Empty;
                _currentSegments = new List<TaskbarSegment>();
                _lastX = 0;
                _lastY = 0;
                _lastWidth = 0;
                _lastHeight = 0;
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            DestroyPanel();

            if (_classAtom != 0)
            {
                Native.UnregisterClassW(WindowClassName, Native.GetModuleHandleW(null));
                _classAtom = 0;
            }
        }
    }

    internal sealed class TaskbarSegment
    {
        public TaskbarSegment(string label, string value)
        {
            Label = label;
            Value = value;
        }

        public string Label { get; }
        public string Value { get; }
        public int LabelWidth { get; set; }
        public int ValueWidth { get; set; }
    }

    internal readonly struct TaskbarTheme
    {
        private TaskbarTheme(Color background, Color label, Color value, Color line)
        {
            Background = background;
            Label = label;
            Value = value;
            Line = line;
        }

        public Color Background { get; }
        public Color Label { get; }
        public Color Value { get; }
        public Color Line { get; }

        public uint BackgroundRef => ToColorRef(Background);
        public uint LabelRef => ToColorRef(Label);
        public uint ValueRef => ToColorRef(Value);
        public uint LineRef => ToColorRef(Line);

        public static TaskbarTheme Resolve(AppSettings settings)
        {
            string mode = settings.TaskbarColorMode ?? "Auto";
            if (string.Equals(mode, "Custom", StringComparison.OrdinalIgnoreCase))
            {
                Color customBackground = ParseColor(settings.TaskbarBackgroundColor, Color.FromArgb(32, 32, 32));
                Color label = ParseColor(settings.TaskbarLabelColor, Color.FromArgb(178, 178, 178));
                Color value = ParseColor(settings.TaskbarValueColor, Color.FromArgb(245, 245, 245));
                return new TaskbarTheme(customBackground, label, value, Blend(label, customBackground, 0.65));
            }

            bool light;
            if (string.Equals(mode, "Light", StringComparison.OrdinalIgnoreCase))
            {
                light = true;
            }
            else if (string.Equals(mode, "Dark", StringComparison.OrdinalIgnoreCase))
            {
                light = false;
            }
            else
            {
                light = false;
                try
                {
                    using RegistryKey? personalize = Registry.CurrentUser.OpenSubKey(
                        @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                    light = personalize?.GetValue("SystemUsesLightTheme") is int value && value != 0;
                }
                catch
                {
                }
            }

            Color background = light ? Color.FromArgb(243, 243, 243) : Color.FromArgb(32, 32, 32);
            bool accentApplied = false;

            if (string.Equals(mode, "Auto", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using RegistryKey? dwm = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
                    bool accent = dwm?.GetValue("ColorPrevalence") is int prevalence && prevalence != 0;
                    int accentArgb = dwm?.GetValue("AccentColor") is int color ? color : 0;
                    if (accent && accentArgb != 0)
                    {
                        background = Color.FromArgb(
                            accentArgb & 0xFF,
                            (accentArgb >> 8) & 0xFF,
                            (accentArgb >> 16) & 0xFF);
                        accentApplied = true;
                    }
                }
                catch
                {
                }
            }

            double luminance = (0.299 * background.R + 0.587 * background.G + 0.114 * background.B) / 255.0;
            bool dark = accentApplied ? luminance < 0.45 : !light;
            Color labelColor = dark ? Color.FromArgb(178, 178, 178) : Color.FromArgb(96, 96, 96);
            Color valueColor = dark ? Color.FromArgb(245, 245, 245) : Color.FromArgb(28, 28, 28);
            Color line = dark ? Color.FromArgb(88, 88, 88) : Color.FromArgb(190, 190, 190);
            return new TaskbarTheme(background, labelColor, valueColor, line);
        }

        private static Color Blend(Color foreground, Color background, double amount)
        {
            // Soft separator derived from the label colour against the background.
            int r = (int)Math.Round(foreground.R * (1 - amount) + background.R * amount);
            int g = (int)Math.Round(foreground.G * (1 - amount) + background.G * amount);
            int b = (int)Math.Round(foreground.B * (1 - amount) + background.B * amount);
            return Color.FromArgb(r, g, b);
        }

        private static Color ParseColor(string? text, Color fallback)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return fallback;
            }

            string value = text.Trim().TrimStart('#');
            if (value.Length == 6 &&
                int.TryParse(value, System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out int rgb))
            {
                return Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
            }

            return fallback;
        }

        private static uint ToColorRef(Color color)
        {
            return (uint)(color.R | (color.G << 8) | (color.B << 16));
        }
    }

    internal static class Native
    {
        internal const int GwlStyle = -16;
        internal const int GwlExStyle = -20;
        internal const int GwOwner = 4;
        internal const uint GaParent = 1;
        internal const int WsChild = 0x40000000;
        internal const int WsPopup = unchecked((int)0x80000000);
        internal const int WsClipSiblings = 0x04000000;
        internal const int WsVisible = 0x10000000;
        internal const int WsExToolWindow = 0x00000080;
        internal const int WsExNoActivate = 0x08000000;
        internal const int SwHide = 0;
        internal const int SwShowNoActivate = 4;
        internal const uint SwpNoActivate = 0x0010;
        internal const uint SwpNoSize = 0x0001;
        internal const uint SwpNoZOrder = 0x0004;
        internal const uint SwpShowWindow = 0x0040;
        internal const uint SwpFrameChanged = 0x0020;
        internal const uint SwpHide = 0x0080;
        internal static readonly IntPtr HwndTopmost = new IntPtr(-1);
        internal const int HtTransparent = -1;
        internal const int MaNoActivate = 3;
        internal const uint WmPaint = 0x000F;
        internal const uint WmEraseBackground = 0x0014;
        internal const uint WmNcHitTest = 0x0084;
        internal const uint WmMouseActivate = 0x0021;
        internal const uint WmSettingChange = 0x001A;
        internal const uint WmThemeChanged = 0x031A;
        internal const uint WmDwmColorizationColorChanged = 0x0320;
        internal const int CsHRedraw = 0x0002;
        internal const int CsVRedraw = 0x0001;
        internal const int PsSolid = 0;
        internal const int Transparent = 1;
        internal const uint DtLeft = 0x0000;
        internal const uint DtVCenter = 0x0004;
        internal const uint DtSingleLine = 0x0020;
        internal const uint DtNoPrefix = 0x0800;
        internal const uint MonitorDefaultToNearest = 2;
        internal const int QunsRunningD3DFullScreen = 3;
        internal const int QunsPresentationMode = 4;
        internal static readonly IntPtr IdcArrow = new IntPtr(32512);
        internal const int SrcCopy = 0x00CC0020;

        [StructLayout(LayoutKind.Sequential)]
        internal struct Rect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;

            public int Width => Right - Left;
            public int Height => Bottom - Top;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Point
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Size
        {
            public int cx;
            public int cy;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct PaintStruct
        {
            public IntPtr hdc;
            public int fErase;
            public Rect rcPaint;
            public int fRestore;
            public int fIncUpdate;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
            public byte[] rgbReserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MonitorInfo
        {
            public int cbSize;
            public Rect rcMonitor;
            public Rect rcWork;
            public uint dwFlags;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct WndClassEx
        {
            public int cbSize;
            public int style;
            [MarshalAs(UnmanagedType.FunctionPtr)]
            public WndProcDelegate lpfnWndProc;
            public int cbClsExtra;
            public int cbWndExtra;
            public IntPtr hInstance;
            public IntPtr hIcon;
            public IntPtr hCursor;
            public IntPtr hbrBackground;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string? lpszMenuName;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string lpszClassName;
            public IntPtr hIconSm;
        }

        internal delegate IntPtr WndProcDelegate(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern IntPtr GetModuleHandleW(string? moduleName);

        [DllImport("kernel32.dll")]
        internal static extern int MulDiv(int number, int numerator, int denominator);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern ushort RegisterClassExW(ref WndClassEx windowClass);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern bool UnregisterClassW(string className, IntPtr instance);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern IntPtr CreateWindowExW(
            int exStyle,
            string className,
            string windowName,
            int style,
            int x,
            int y,
            int width,
            int height,
            IntPtr parent,
            IntPtr menu,
            IntPtr instance,
            IntPtr param);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool DestroyWindow(IntPtr window);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern IntPtr SetParent(IntPtr child, IntPtr parent);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetParent(IntPtr window);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetWindow(IntPtr window, int command);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetAncestor(IntPtr window, uint flags);

        [DllImport("user32.dll")]
        internal static extern bool IsWindow(IntPtr window);

        [DllImport("user32.dll")]
        internal static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern IntPtr FindWindowW(string? className, string? windowName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern IntPtr FindWindowExW(
            IntPtr parent,
            IntPtr childAfter,
            string? className,
            string? windowName);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool GetWindowRect(IntPtr window, out Rect rect);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern int MapWindowPoints(IntPtr from, IntPtr to, ref Rect rect, int count);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern int MapWindowPoints(IntPtr from, IntPtr to, ref Point point, int count);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool SetWindowPos(
            IntPtr window,
            IntPtr insertAfter,
            int x,
            int y,
            int width,
            int height,
            uint flags);

        [DllImport("user32.dll")]
        internal static extern bool ShowWindow(IntPtr window, int command);

        [DllImport("user32.dll")]
        internal static extern int GetDpiForWindow(IntPtr window);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool InvalidateRect(IntPtr window, IntPtr rect, bool erase);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr LoadCursorW(IntPtr instance, IntPtr cursorName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr DefWindowProcW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        internal static extern IntPtr BeginPaint(IntPtr window, out PaintStruct paint);

        [DllImport("user32.dll")]
        internal static extern bool EndPaint(IntPtr window, ref PaintStruct paint);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetDC(IntPtr window);

        [DllImport("user32.dll")]
        internal static extern int ReleaseDC(IntPtr window, IntPtr dc);

        [DllImport("user32.dll")]
        internal static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr GetWindowLongPtr64(IntPtr window, int index);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
        private static extern int GetWindowLong32(IntPtr window, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr SetWindowLongPtr64(IntPtr window, int index, IntPtr value);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
        private static extern int SetWindowLong32(IntPtr window, int index, int value);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr CreateFontW(
            int height,
            int width,
            int escapement,
            int orientation,
            int weight,
            uint italic,
            uint underline,
            uint strikeOut,
            uint charSet,
            uint outPrecision,
            uint clipPrecision,
            uint quality,
            uint pitchAndFamily,
            string faceName);

        [DllImport("gdi32.dll")]
        internal static extern bool DeleteObject(IntPtr obj);

        [DllImport("gdi32.dll")]
        internal static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);

        [DllImport("gdi32.dll")]
        internal static extern uint SetTextColor(IntPtr dc, uint color);

        [DllImport("gdi32.dll")]
        internal static extern int SetBkMode(IntPtr dc, int mode);

        [DllImport("gdi32.dll")]
        internal static extern bool GetTextExtentPoint32W(IntPtr dc, string text, int length, out Size size);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern int DrawTextW(IntPtr dc, string text, int length, ref Rect rect, uint format);

        [DllImport("user32.dll")]
        internal static extern int FillRect(IntPtr dc, ref Rect rect, IntPtr brush);

        [DllImport("gdi32.dll")]
        internal static extern IntPtr CreateSolidBrush(uint color);

        [DllImport("gdi32.dll")]
        internal static extern IntPtr CreatePen(int style, int width, uint color);

        [DllImport("gdi32.dll")]
        internal static extern bool MoveToEx(IntPtr dc, int x, int y, IntPtr previous);

        [DllImport("gdi32.dll")]
        internal static extern bool LineTo(IntPtr dc, int x, int y);

        [DllImport("gdi32.dll")]
        internal static extern IntPtr CreateCompatibleDC(IntPtr dc);

        [DllImport("gdi32.dll")]
        internal static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);

        [DllImport("gdi32.dll")]
        internal static extern bool BitBlt(
            IntPtr destination,
            int x,
            int y,
            int width,
            int height,
            IntPtr source,
            int sourceX,
            int sourceY,
            int rop);

        [DllImport("gdi32.dll")]
        internal static extern bool DeleteDC(IntPtr dc);

        [DllImport("ntdll.dll")]
        private static extern int RtlGetVersion(ref OsVersionInfo version);

        [DllImport("shell32.dll")]
        internal static extern int SHQueryUserNotificationState(out int state);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OsVersionInfo
        {
            public int dwOSVersionInfoSize;
            public int dwMajorVersion;
            public int dwMinorVersion;
            public int dwBuildNumber;
            public int dwPlatformId;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szCSDVersion;
            public ushort wServicePackMajor;
            public ushort wServicePackMinor;
            public ushort wSuiteMask;
            public byte wProductType;
            public byte wReserved;
        }

        internal static bool IsWindows11()
        {
            try
            {
                var info = new OsVersionInfo
                {
                    dwOSVersionInfoSize = Marshal.SizeOf<OsVersionInfo>(),
                    szCSDVersion = string.Empty
                };
                if (RtlGetVersion(ref info) == 0)
                {
                    return info.dwMajorVersion >= 10 && info.dwBuildNumber >= 22000;
                }
            }
            catch
            {
            }

            return Environment.OSVersion.Version.Build >= 22000;
        }

        internal static int GetDpiForWindowSafe(IntPtr window)
        {
            try
            {
                int dpi = GetDpiForWindow(window);
                return dpi > 0 ? dpi : 96;
            }
            catch
            {
                return 96;
            }
        }

        internal static IntPtr GetWindowLongPtr(IntPtr window, int index)
        {
            return IntPtr.Size == 8
                ? GetWindowLongPtr64(window, index)
                : new IntPtr(GetWindowLong32(window, index));
        }

        internal static IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value)
        {
            return IntPtr.Size == 8
                ? SetWindowLongPtr64(window, index, value)
                : new IntPtr(SetWindowLong32(window, index, value.ToInt32()));
        }
    }
}
