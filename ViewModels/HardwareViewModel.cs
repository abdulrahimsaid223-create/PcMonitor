using PcMonitor.Infrastructure;
using PcMonitor.Models;

namespace PcMonitor.ViewModels
{
    public sealed class HardwareViewModel : ObservableObject
    {
        private string _cpuPercent = "0%";
        private string _cpuName = "CPU";
        private string _cpuCores = "n/a";
        private string _cpuClock = "n/a";
        private string _cpuTemp = "n/a";
        private string _cpuUsageDetail = "Waiting for samples";

        private string _ramPercent = "0%";
        private string _ramUsed = "n/a";
        private string _ramAvailable = "n/a";
        private string _ramTotal = "n/a";

        private string _gpuPercent = "n/a";
        private string _gpuName = "GPU";
        private string _gpuMemory = "n/a";
        private string _gpuTemp = "n/a";
        private string _gpuClock = "n/a";
        private bool _gpuAvailable;

        private string _diskPercent = "0%";
        private string _diskRead = "0 B/s";
        private string _diskWrite = "0 B/s";
        private string _diskFree = "n/a";
        private string _diskTotal = "n/a";
        private string _diskName = "System";

        private double[] _cpuSeries = Array.Empty<double>();
        private double[] _ramSeries = Array.Empty<double>();
        private double[] _gpuSeries = Array.Empty<double>();
        private double[] _diskSeries = Array.Empty<double>();

        public string CpuPercent { get => _cpuPercent; set => SetProperty(ref _cpuPercent, value); }
        public string CpuName { get => _cpuName; set => SetProperty(ref _cpuName, value); }
        public string CpuCores { get => _cpuCores; set => SetProperty(ref _cpuCores, value); }
        public string CpuClock { get => _cpuClock; set => SetProperty(ref _cpuClock, value); }
        public string CpuTemp { get => _cpuTemp; set => SetProperty(ref _cpuTemp, value); }
        public string CpuUsageDetail { get => _cpuUsageDetail; set => SetProperty(ref _cpuUsageDetail, value); }

        public string RamPercent { get => _ramPercent; set => SetProperty(ref _ramPercent, value); }
        public string RamUsed { get => _ramUsed; set => SetProperty(ref _ramUsed, value); }
        public string RamAvailable { get => _ramAvailable; set => SetProperty(ref _ramAvailable, value); }
        public string RamTotal { get => _ramTotal; set => SetProperty(ref _ramTotal, value); }

        public string GpuPercent { get => _gpuPercent; set => SetProperty(ref _gpuPercent, value); }
        public string GpuName { get => _gpuName; set => SetProperty(ref _gpuName, value); }
        public string GpuMemory { get => _gpuMemory; set => SetProperty(ref _gpuMemory, value); }
        public string GpuTemp { get => _gpuTemp; set => SetProperty(ref _gpuTemp, value); }
        public string GpuClock { get => _gpuClock; set => SetProperty(ref _gpuClock, value); }
        public bool GpuAvailable { get => _gpuAvailable; set => SetProperty(ref _gpuAvailable, value); }

        public string DiskPercent { get => _diskPercent; set => SetProperty(ref _diskPercent, value); }
        public string DiskRead { get => _diskRead; set => SetProperty(ref _diskRead, value); }
        public string DiskWrite { get => _diskWrite; set => SetProperty(ref _diskWrite, value); }
        public string DiskFree { get => _diskFree; set => SetProperty(ref _diskFree, value); }
        public string DiskTotal { get => _diskTotal; set => SetProperty(ref _diskTotal, value); }
        public string DiskName { get => _diskName; set => SetProperty(ref _diskName, value); }

        public double[] CpuSeries { get => _cpuSeries; set => SetProperty(ref _cpuSeries, value); }
        public double[] RamSeries { get => _ramSeries; set => SetProperty(ref _ramSeries, value); }
        public double[] GpuSeries { get => _gpuSeries; set => SetProperty(ref _gpuSeries, value); }
        public double[] DiskSeries { get => _diskSeries; set => SetProperty(ref _diskSeries, value); }

        public void Update(HardwareSample hardware, double[] cpu, double[] ram, double[] gpu, double[] disk)
        {
            CpuPercent = Format.Percent(hardware.CpuPercent);
            CpuName = hardware.CpuName;
            CpuCores = string.Format("{0} cores / {1} threads",
                hardware.CpuCores > 0 ? hardware.CpuCores : Environment.ProcessorCount,
                hardware.CpuThreads);
            CpuClock = Format.Clock(hardware.CpuClockMhz);
            CpuTemp = Format.Temperature(hardware.CpuTemperatureC);
            CpuUsageDetail = string.Format("{0} busy \u00B7 {1} idle",
                Format.Percent(hardware.CpuPercent),
                Format.Percent(100 - hardware.CpuPercent));

            RamPercent = Format.Percent(hardware.MemoryPercent);
            RamUsed = Format.Gb(hardware.MemoryUsedGb);
            RamAvailable = Format.Gb(hardware.MemoryAvailableGb);
            RamTotal = Format.Gb(hardware.MemoryTotalGb);

            GpuAvailable = hardware.GpuAvailable;
            GpuPercent = hardware.GpuAvailable ? Format.Percent(hardware.GpuPercent) : "n/a";
            GpuName = hardware.GpuName;
            GpuMemory = hardware.GpuAvailable
                ? string.Format("{0:0} / {1:0} MB", hardware.GpuMemoryUsedMb, hardware.GpuMemoryTotalMb)
                : "n/a";
            GpuTemp = Format.Temperature(hardware.GpuTemperatureC);
            GpuClock = Format.Clock(hardware.GpuClockMhz);

            DiskName = hardware.DiskName;
            DiskPercent = Format.Percent(hardware.DiskPercent);
            DiskRead = Format.DataRate(hardware.DiskReadBps);
            DiskWrite = Format.DataRate(hardware.DiskWriteBps);
            DiskFree = Format.Gb(hardware.DiskFreeGb);
            DiskTotal = Format.Gb(hardware.DiskTotalGb);

            CpuSeries = cpu;
            RamSeries = ram;
            GpuSeries = gpu;
            DiskSeries = disk;
        }
    }
}
