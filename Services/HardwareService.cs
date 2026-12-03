using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using PcMonitor.Infrastructure;
using PcMonitor.Models;

namespace PcMonitor.Services
{
    public sealed class HardwareService : IDisposable
    {
        private readonly object _wmiLock = new object();
        private readonly GpuMonitoringService _gpu;

        private ulong _prevIdle;
        private ulong _prevKernel;
        private ulong _prevUser;
        private bool _hasCpuSample;
        private double _lastCpu;

        private PerformanceCounter? _diskTime;
        private PerformanceCounter? _diskRead;
        private PerformanceCounter? _diskWrite;

        private System.Threading.Timer? _wmiTimer;
        private int _wmiBusy;
        private bool _disposed;
        private bool _wmiErrorLogged;

        private string _cpuName = "CPU";
        private int _cpuCores;
        private int _cpuThreads = Environment.ProcessorCount;
        private double _cpuClockMhz;
        private double _cpuTemperature = -1;

        public HardwareService(GpuMonitoringService gpu)
        {
            _gpu = gpu;

            try
            {
                _diskTime = new PerformanceCounter("PhysicalDisk", "% Disk Time", "_Total", true);
                _diskRead = new PerformanceCounter("PhysicalDisk", "Disk Read Bytes/sec", "_Total", true);
                _diskWrite = new PerformanceCounter("PhysicalDisk", "Disk Write Bytes/sec", "_Total", true);
                _diskTime.NextValue();
                _diskRead.NextValue();
                _diskWrite.NextValue();
            }
            catch (Exception ex)
            {
                Log.Error("Physical disk performance counters are unavailable.", ex);
                DisposeCounters();
            }

            _wmiTimer = new System.Threading.Timer(SampleWmi, null, 0, 5000);
        }

        public HardwareSample Sample()
        {
            HardwareSample sample = new HardwareSample();
            sample.Timestamp = DateTime.Now;
            sample.CpuPercent = SampleCpu();
            sample.CpuName = _cpuName;
            sample.CpuCores = _cpuCores;
            sample.CpuThreads = _cpuThreads;
            sample.CpuClockMhz = _cpuClockMhz;
            sample.CpuTemperatureC = _cpuTemperature;

            GetMemory(out double memPercent, out double usedGb, out double totalGb, out double availableGb);
            sample.MemoryPercent = memPercent;
            sample.MemoryUsedGb = usedGb;
            sample.MemoryTotalGb = totalGb;
            sample.MemoryAvailableGb = availableGb;

            PcMonitor.Models.GpuSnapshot gpu = _gpu.Latest;
            sample.GpuAvailable = gpu.Available;
            sample.GpuName = gpu.Name;
            sample.GpuPercent = gpu.UtilizationPercent;
            sample.GpuMemoryUsedMb = gpu.MemoryUsedMb;
            sample.GpuMemoryTotalMb = gpu.MemoryTotalMb;
            sample.GpuTemperatureC = gpu.TemperatureC;
            sample.GpuClockMhz = gpu.ClockMhz;

            sample.DiskPercent = ReadCounter(_diskTime);
            sample.DiskReadBps = ReadCounter(_diskRead);
            sample.DiskWriteBps = ReadCounter(_diskWrite);
            ReadSystemDisk(out double diskTotalGb, out double diskFreeGb, out string diskName);
            sample.DiskTotalGb = diskTotalGb;
            sample.DiskFreeGb = diskFreeGb;
            sample.DiskName = diskName;

            return sample;
        }

        private double SampleCpu()
        {
            if (!NativeMethods.GetSystemTimes(out NativeMethods.FILETIME idle, out NativeMethods.FILETIME kernel, out NativeMethods.FILETIME user))
            {
                return _lastCpu;
            }

            ulong i = idle.ToUInt64();
            ulong k = kernel.ToUInt64();
            ulong u = user.ToUInt64();

            if (!_hasCpuSample)
            {
                _prevIdle = i;
                _prevKernel = k;
                _prevUser = u;
                _hasCpuSample = true;
                return 0;
            }

            ulong deltaIdle = i - _prevIdle;
            ulong deltaKernel = k - _prevKernel;
            ulong deltaUser = u - _prevUser;

            _prevIdle = i;
            _prevKernel = k;
            _prevUser = u;

            ulong total = deltaKernel + deltaUser;
            if (total == 0)
            {
                return _lastCpu;
            }

            double value = 100.0 * ((double)total - deltaIdle) / total;
            _lastCpu = Math.Clamp(value, 0, 100);
            return _lastCpu;
        }

        private static void GetMemory(out double percent, out double usedGb, out double totalGb, out double availableGb)
        {
            percent = 0;
            usedGb = 0;
            totalGb = 0;
            availableGb = 0;

            NativeMethods.MEMORYSTATUSEX mem = new NativeMethods.MEMORYSTATUSEX();
            mem.dwLength = (uint)Marshal.SizeOf(typeof(NativeMethods.MEMORYSTATUSEX));
            if (!NativeMethods.GlobalMemoryStatusEx(ref mem))
            {
                return;
            }

            percent = mem.dwMemoryLoad;
            totalGb = mem.ullTotalPhys / 1073741824.0;
            availableGb = mem.ullAvailPhys / 1073741824.0;
            usedGb = totalGb - availableGb;
        }

        private static double ReadCounter(PerformanceCounter? counter)
        {
            if (counter == null)
            {
                return 0;
            }
            try
            {
                float value = counter.NextValue();
                return Math.Max(0, value);
            }
            catch
            {
                return 0;
            }
        }

        private static void ReadSystemDisk(out double totalGb, out double freeGb, out string name)
        {
            totalGb = 0;
            freeGb = 0;
            name = "System";
            try
            {
                string? root = Path.GetPathRoot(Environment.SystemDirectory);
                if (string.IsNullOrWhiteSpace(root))
                {
                    return;
                }
                DriveInfo drive = new DriveInfo(root);
                totalGb = drive.TotalSize / 1073741824.0;
                freeGb = drive.AvailableFreeSpace / 1073741824.0;
                name = drive.Name.TrimEnd('\\');
            }
            catch
            {
            }
        }

        private void SampleWmi(object? state)
        {
            if (_disposed || Interlocked.CompareExchange(ref _wmiBusy, 1, 0) != 0)
            {
                return;
            }

            try
            {
                string cpuName = _cpuName;
                int cores = _cpuCores;
                int threads = _cpuThreads;
                double clock = _cpuClockMhz;

                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "SELECT Name, NumberOfCores, NumberOfLogicalProcessors, CurrentClockSpeed FROM Win32_Processor"))
                using (ManagementObjectCollection results = searcher.Get())
                {
                    foreach (ManagementObject item in results)
                    {
                        cpuName = item["Name"]?.ToString()?.Trim() ?? cpuName;
                        cores = ToInt(item["NumberOfCores"], cores);
                        threads = ToInt(item["NumberOfLogicalProcessors"], threads);
                        clock = ToDouble(item["CurrentClockSpeed"], clock);
                        break;
                    }
                }

                double temperature = -1;
                try
                {
                    using ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                        "root\\WMI",
                        "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
                    using ManagementObjectCollection results = searcher.Get();
                    foreach (ManagementObject item in results)
                    {
                        double celsius = ToDouble(item["CurrentTemperature"], 0) / 10.0 - 273.15;
                        if (celsius > 0 && celsius < 150 && celsius > temperature)
                        {
                            temperature = celsius;
                        }
                    }
                }
                catch
                {
                    temperature = -1;
                }

                lock (_wmiLock)
                {
                    _cpuName = cpuName;
                    _cpuCores = cores;
                    if (threads > 0)
                    {
                        _cpuThreads = threads;
                    }
                    _cpuClockMhz = clock;
                    _cpuTemperature = temperature;
                }
            }
            catch (Exception ex)
            {
                if (!_wmiErrorLogged)
                {
                    _wmiErrorLogged = true;
                    Log.Error("CPU WMI sampling failed; continuing with partial data.", ex);
                }
            }
            finally
            {
                Interlocked.Exchange(ref _wmiBusy, 0);
            }
        }

        private static int ToInt(object? value, int fallback)
        {
            try
            {
                return value == null ? fallback : Convert.ToInt32(value, CultureInfo.InvariantCulture);
            }
            catch
            {
                return fallback;
            }
        }

        private static double ToDouble(object? value, double fallback)
        {
            try
            {
                return value == null ? fallback : Convert.ToDouble(value, CultureInfo.InvariantCulture);
            }
            catch
            {
                return fallback;
            }
        }

        private void DisposeCounters()
        {
            _diskTime?.Dispose();
            _diskRead?.Dispose();
            _diskWrite?.Dispose();
            _diskTime = null;
            _diskRead = null;
            _diskWrite = null;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _wmiTimer?.Dispose();
            _wmiTimer = null;
            DisposeCounters();
        }
    }
}
