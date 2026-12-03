namespace PcMonitor.Models
{
    public sealed class AppSettings
    {
        public string Theme { get; set; } = "Dark";
        public int RefreshIntervalMs { get; set; } = 1000;
        public int GpuIntervalMs { get; set; } = 5000;
        public int GraphIntervalMs { get; set; } = 2000;

        public bool ShowTrayCpu { get; set; } = true;
        public bool ShowTrayRam { get; set; } = true;
        public bool ShowTrayGpu { get; set; } = true;
        public bool ShowTrayDownload { get; set; } = false;
        public bool ShowTrayUpload { get; set; } = false;

        public bool ShowFloatingWidget { get; set; } = false;
        public bool StartWithWindows { get; set; } = false;
        public bool StartMinimized { get; set; } = false;
        public bool MinimizeToTray { get; set; } = true;

        // Taskbar readout. Off by default; on Windows 10 it is a real child of
        // the taskbar, on Windows 11 a taskbar-owned popup (see
        // TaskbarPanelService). It is never a floating desktop window.
        public bool ShowTaskbarPanel { get; set; } = false;
        public bool TaskbarShowCpu { get; set; } = true;
        public bool TaskbarShowCpuModel { get; set; } = false;
        public bool TaskbarShowCpuTemp { get; set; } = false;
        public bool TaskbarShowRam { get; set; } = true;
        public bool TaskbarShowRamDetail { get; set; } = false;
        public bool TaskbarShowGpu { get; set; } = true;
        public bool TaskbarShowGpuModel { get; set; } = false;
        public bool TaskbarShowGpuTemp { get; set; } = false;
        public bool TaskbarShowVram { get; set; } = false;
        public bool TaskbarShowDisk { get; set; } = false;
        public bool TaskbarShowDownload { get; set; } = true;
        public bool TaskbarShowUpload { get; set; } = true;
        public string TaskbarFormat { get; set; } = "Labels";
        public int TaskbarUpdateMs { get; set; } = 1000;
        public string TaskbarColorMode { get; set; } = "Auto";
        public string TaskbarBackgroundColor { get; set; } = "#202020";
        public string TaskbarLabelColor { get; set; } = "#B2B2B2";
        public string TaskbarValueColor { get; set; } = "#F5F5F5";
        public string TaskbarFontFamily { get; set; } = "Segoe UI";
        public double TaskbarFontSize { get; set; } = 9;
        public int TaskbarPadding { get; set; } = 8;
        public int TaskbarItemSpacing { get; set; } = 10;
        public List<string> TaskbarOrder { get; set; } = new List<string>
        {
            "CPU", "RAM", "GPU", "Download", "Upload", "Disk"
        };

        public double? WidgetLeft { get; set; }
        public double? WidgetTop { get; set; }

        public SpeedDisplayMode SpeedDisplayMode { get; set; } = SpeedDisplayMode.Automatic;
        public int ProcessSampleIntervalMs { get; set; } = 2000;
        public int DataFlushSeconds { get; set; } = 10;

        public AlertSettings Alerts { get; set; } = new AlertSettings();
    }

    public sealed class AlertSettings
    {
        public bool CpuEnabled { get; set; } = true;
        public double CpuPercent { get; set; } = 90;

        public bool RamEnabled { get; set; } = true;
        public double RamPercent { get; set; } = 90;

        public bool GpuEnabled { get; set; } = true;
        public double GpuPercent { get; set; } = 95;

        public bool CpuTemperatureEnabled { get; set; } = false;
        public double CpuTemperatureC { get; set; } = 90;

        public bool GpuTemperatureEnabled { get; set; } = true;
        public double GpuTemperatureC { get; set; } = 85;

        public bool DailyDataEnabled { get; set; } = false;
        public double DailyDataLimitGb { get; set; } = 50;

        public bool AppDataEnabled { get; set; } = false;
        public double AppDailyLimitMb { get; set; } = 500;

        public int CooldownSeconds { get; set; } = 300;
    }
}
