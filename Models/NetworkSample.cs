namespace PcMonitor.Models
{
    public sealed class NetworkSample
    {
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public double DownBps { get; set; }
        public double UpBps { get; set; }
        public long DeltaDownBytes { get; set; }
        public long DeltaUpBytes { get; set; }
        public long TotalDownBytes { get; set; }
        public long TotalUpBytes { get; set; }
        public List<AdapterSample> Adapters { get; set; } = new List<AdapterSample>();
    }

    public sealed class AdapterSample
    {
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public double SpeedMbps { get; set; }
        public double DownBps { get; set; }
        public double UpBps { get; set; }
        public long TotalDownBytes { get; set; }
        public long TotalUpBytes { get; set; }
    }
}
