namespace PcMonitor.Models
{
    /// <summary>
    /// Immutable snapshot of all GPU values published by the centralized
    /// monitoring service. Consumers read this instead of launching processes.
    /// </summary>
    public sealed class GpuSnapshot
    {
        public bool Available { get; set; }
        public string Name { get; set; } = "GPU";
        public double UtilizationPercent { get; set; }
        public double MemoryUsedMb { get; set; }
        public double MemoryTotalMb { get; set; }
        public double TemperatureC { get; set; } = -1;
        public double ClockMhz { get; set; }
        public DateTime UpdatedAt { get; set; } = DateTime.MinValue;
    }
}
