namespace PcMonitor.Models
{
    public sealed class HardwareSample
    {
        public DateTime Timestamp { get; set; } = DateTime.Now;

        public double CpuPercent { get; set; }
        public string CpuName { get; set; } = "CPU";
        public int CpuCores { get; set; }
        public int CpuThreads { get; set; }
        public double CpuClockMhz { get; set; }
        public double CpuTemperatureC { get; set; } = -1;

        public double MemoryPercent { get; set; }
        public double MemoryUsedGb { get; set; }
        public double MemoryTotalGb { get; set; }
        public double MemoryAvailableGb { get; set; }

        public bool GpuAvailable { get; set; }
        public string GpuName { get; set; } = "GPU";
        public double GpuPercent { get; set; }
        public double GpuMemoryUsedMb { get; set; }
        public double GpuMemoryTotalMb { get; set; }
        public double GpuTemperatureC { get; set; } = -1;
        public double GpuClockMhz { get; set; }

        public double DiskPercent { get; set; }
        public double DiskReadBps { get; set; }
        public double DiskWriteBps { get; set; }
        public double DiskTotalGb { get; set; }
        public double DiskFreeGb { get; set; }
        public string DiskName { get; set; } = "System";
    }
}
