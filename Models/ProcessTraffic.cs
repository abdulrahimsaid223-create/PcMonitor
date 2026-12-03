namespace PcMonitor.Models
{
    public sealed class ProcessTrafficLive
    {
        public string ProcessName { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public int Pid { get; set; }
        public double DownBps { get; set; }
        public double UpBps { get; set; }
        public long SessionDown { get; set; }
        public long SessionUp { get; set; }
        public int ActiveConnections { get; set; }
    }

    public sealed class ProcessNetworkSnapshot
    {
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public bool Measured { get; set; }
        public string Status { get; set; } = "Starting...";
        public List<ProcessTrafficLive> Rows { get; set; } = new List<ProcessTrafficLive>();
        public double CoveragePercent { get; set; }
    }

    public sealed class ProcessTrafficDelta
    {
        public string ProcessName { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public long DownBytes { get; set; }
        public long UpBytes { get; set; }
    }
}
