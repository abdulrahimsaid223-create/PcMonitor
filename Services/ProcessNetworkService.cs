using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using PcMonitor.Infrastructure;
using PcMonitor.Models;

namespace PcMonitor.Services
{
    public sealed class ProcessNetworkService : IDisposable
    {
        private sealed class ProcessAggregate
        {
            public string Name { get; init; } = string.Empty;
            public string DisplayName { get; set; } = string.Empty;
            public HashSet<int> Pids { get; } = new HashSet<int>();
            public int Connections { get; set; }
            public long DownDelta { get; set; }
            public long UpDelta { get; set; }
        }

        private readonly object _snapshotLock = new object();
        private readonly object _stateLock = new object();
        private readonly Dictionary<string, (ulong In, ulong Out)> _previousBytes =
            new Dictionary<string, (ulong, ulong)>();
        private readonly Dictionary<string, DateTime> _lastSeen =
            new Dictionary<string, DateTime>();
        private readonly HashSet<string> _enabledConnections = new HashSet<string>();
        private readonly Dictionary<string, (long Down, long Up)> _sessionTotals =
            new Dictionary<string, (long, long)>();
        private readonly Dictionary<string, (long Down, long Up, string Display)> _pendingDatabase =
            new Dictionary<string, (long, long, string)>();
        private readonly Dictionary<int, (string Name, string Display, DateTime Cached)> _processCache =
            new Dictionary<int, (string, string, DateTime)>();

        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private TimeSpan _lastSample;
        private System.Threading.Timer? _timer;
        private int _busy;
        private bool _disposed;
        private bool _accessDenied;
        private bool _readSucceeded;
        private bool _loggedBlocked;
        private string _status = "Starting...";
        private ProcessNetworkSnapshot _snapshot = new ProcessNetworkSnapshot();

        public ProcessNetworkSnapshot Latest
        {
            get
            {
                lock (_snapshotLock)
                {
                    return _snapshot;
                }
            }
        }

        public void Start(int intervalMs)
        {
            int interval = Math.Max(500, intervalMs);
            _timer?.Dispose();
            _timer = new System.Threading.Timer(_ => Sample(), null, 0, interval);
        }

        public void SetInterval(int intervalMs)
        {
            Start(intervalMs);
        }

        public List<ProcessTrafficDelta> DrainDatabaseDeltas()
        {
            lock (_stateLock)
            {
                List<ProcessTrafficDelta> result = _pendingDatabase
                    .Select(pair => new ProcessTrafficDelta
                    {
                        ProcessName = pair.Key,
                        DisplayName = pair.Value.Display,
                        DownBytes = pair.Value.Down,
                        UpBytes = pair.Value.Up
                    })
                    .ToList();
                _pendingDatabase.Clear();
                return result;
            }
        }

        public void ResetSession()
        {
            lock (_stateLock)
            {
                _sessionTotals.Clear();
            }
        }

        private void Sample()
        {
            if (_disposed || Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
            {
                return;
            }

            try
            {
                TimeSpan now = _clock.Elapsed;
                double seconds = (now - _lastSample).TotalSeconds;
                _lastSample = now;
                if (seconds <= 0 || seconds > 30)
                {
                    seconds = 2;
                }

                Dictionary<string, ProcessAggregate> aggregates = new Dictionary<string, ProcessAggregate>();
                HashSet<string> seen = new HashSet<string>();
                int established = 0;
                int measuredConnections = 0;
                bool tableError = false;

                try
                {
                    List<TcpNativeMethods.MIB_TCPROW_OWNER_PID> rows = ReadTcp4Table();
                    foreach (TcpNativeMethods.MIB_TCPROW_OWNER_PID row in rows)
                    {
                        if (row.State != TcpNativeMethods.MibTcpStateEstab)
                        {
                            continue;
                        }

                        IPAddress local = ToIPv4(row.LocalAddr);
                        IPAddress remote = ToIPv4(row.RemoteAddr);
                        int localPort = ToPort(row.LocalPort);
                        int remotePort = ToPort(row.RemotePort);
                        if (IsExcludedEndpoint(local, remote, remotePort))
                        {
                            continue;
                        }

                        established++;
                        string key = string.Format("4|{0}:{1}|{2}:{3}", local, localPort, remote, remotePort);
                        seen.Add(key);
                        ProcessAggregate aggregate = GetAggregate(aggregates, (int)row.OwningPid);
                        aggregate.Connections++;

                        if (TryGetDataBytes4(row, key, out ulong bytesIn, out ulong bytesOut))
                        {
                            measuredConnections++;
                            ApplyDelta(aggregate, key, bytesIn, bytesOut);
                        }
                    }
                }
                catch (Exception ex)
                {
                    tableError = true;
                    lock (_stateLock)
                    {
                        _status = "TCP table unavailable: " + ex.Message;
                    }
                }

                if (!tableError)
                {
                    try
                    {
                        List<TcpNativeMethods.MIB_TCP6ROW_OWNER_PID> rows6 = ReadTcp6Table();
                        foreach (TcpNativeMethods.MIB_TCP6ROW_OWNER_PID row in rows6)
                        {
                            if (row.State != TcpNativeMethods.MibTcpStateEstab)
                            {
                                continue;
                            }

                            IPAddress local = new IPAddress(row.LocalAddr);
                            IPAddress remote = new IPAddress(row.RemoteAddr);
                            int localPort = ToPort(row.LocalPort);
                            int remotePort = ToPort(row.RemotePort);
                            if (IsExcludedEndpoint(local, remote, remotePort))
                            {
                                continue;
                            }

                            established++;
                            string key = string.Format("6|{0}:{1}|{2}:{3}", local, localPort, remote, remotePort);
                            seen.Add(key);
                            ProcessAggregate aggregate = GetAggregate(aggregates, (int)row.OwningPid);
                            aggregate.Connections++;

                            if (TryGetDataBytes6(row, key, out ulong bytesIn, out ulong bytesOut))
                            {
                                measuredConnections++;
                                ApplyDelta(aggregate, key, bytesIn, bytesOut);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Error("IPv6 TCP table read failed.", ex);
                    }
                }

                PruneState(seen);

                List<ProcessTrafficLive> live = new List<ProcessTrafficLive>();
                foreach (ProcessAggregate aggregate in aggregates.Values)
                {
                    long sessionDown;
                    long sessionUp;
                    lock (_stateLock)
                    {
                        _sessionTotals.TryGetValue(aggregate.Name, out (long Down, long Up) session);
                        sessionDown = session.Down + aggregate.DownDelta;
                        sessionUp = session.Up + aggregate.UpDelta;
                    }

                    live.Add(new ProcessTrafficLive
                    {
                        ProcessName = aggregate.Name,
                        DisplayName = aggregate.DisplayName,
                        Pid = aggregate.Pids.Count == 1 ? aggregate.Pids.First() : 0,
                        DownBps = aggregate.DownDelta / seconds,
                        UpBps = aggregate.UpDelta / seconds,
                        SessionDown = sessionDown,
                        SessionUp = sessionUp,
                        ActiveConnections = aggregate.Connections
                    });
                }

                lock (_stateLock)
                {
                    foreach (ProcessAggregate aggregate in aggregates.Values)
                    {
                        _sessionTotals.TryGetValue(aggregate.Name, out (long Down, long Up) session);
                        _sessionTotals[aggregate.Name] =
                            (session.Down + aggregate.DownDelta, session.Up + aggregate.UpDelta);

                        if (aggregate.DownDelta > 0 || aggregate.UpDelta > 0)
                        {
                            _pendingDatabase.TryGetValue(aggregate.Name, out (long Down, long Up, string Display) pending);
                            _pendingDatabase[aggregate.Name] =
                                (pending.Down + aggregate.DownDelta,
                                 pending.Up + aggregate.UpDelta,
                                 aggregate.DisplayName);
                        }
                    }

                    if (_accessDenied)
                    {
                        _status = "Per-process TCP measurement is blocked by Windows. Restart PcMonitor as administrator to enable it.";
                    }
                    else if (tableError)
                    {
                        // Keep the specific table error.
                    }
                    else if (established == 0)
                    {
                        _status = "No active external TCP connections.";
                    }
                    else if (measuredConnections == 0)
                    {
                        _status = "TCP connections found, but extended statistics could not be read.";
                    }
                    else
                    {
                        _status = string.Format(
                            "Measured TCP (IPv4 + IPv6) - {0} of {1} connections",
                            measuredConnections,
                            established);
                    }
                }

                ProcessNetworkSnapshot snapshot = new ProcessNetworkSnapshot
                {
                    Timestamp = DateTime.Now,
                    Measured = !_accessDenied && measuredConnections > 0,
                    Status = _status,
                    Rows = live
                };

                lock (_snapshotLock)
                {
                    _snapshot = snapshot;
                }
            }
            catch (Exception ex)
            {
                Log.Error("Per-process network sampling failed.", ex);
                lock (_stateLock)
                {
                    _status = "Per-process measurement error: " + ex.Message;
                }
            }
            finally
            {
                Interlocked.Exchange(ref _busy, 0);
            }
        }

        private ProcessAggregate GetAggregate(Dictionary<string, ProcessAggregate> aggregates, int pid)
        {
            (string name, string display) = GetProcessInfo(pid);
            if (!aggregates.TryGetValue(name, out ProcessAggregate? aggregate))
            {
                aggregate = new ProcessAggregate
                {
                    Name = name,
                    DisplayName = display
                };
                aggregates[name] = aggregate;
            }
            aggregate.Pids.Add(pid);
            return aggregate;
        }

        private void ApplyDelta(ProcessAggregate aggregate, string key, ulong bytesIn, ulong bytesOut)
        {
            lock (_stateLock)
            {
                if (_previousBytes.TryGetValue(key, out (ulong In, ulong Out) previous))
                {
                    long deltaIn = bytesIn >= previous.In ? (long)(bytesIn - previous.In) : (long)bytesIn;
                    long deltaOut = bytesOut >= previous.Out ? (long)(bytesOut - previous.Out) : (long)bytesOut;
                    aggregate.DownDelta += Math.Max(0, deltaIn);
                    aggregate.UpDelta += Math.Max(0, deltaOut);
                }
                _previousBytes[key] = (bytesIn, bytesOut);
                _lastSeen[key] = DateTime.UtcNow;
            }
        }

        private bool TryGetDataBytes4(
            TcpNativeMethods.MIB_TCPROW_OWNER_PID owner,
            string key,
            out ulong bytesIn,
            out ulong bytesOut)
        {
            bytesIn = 0;
            bytesOut = 0;

            try
            {
                TcpNativeMethods.MIB_TCPROW row = new TcpNativeMethods.MIB_TCPROW
                {
                    State = owner.State,
                    LocalAddr = owner.LocalAddr,
                    LocalPort = owner.LocalPort,
                    RemoteAddr = owner.RemoteAddr,
                    RemotePort = owner.RemotePort
                };

                if (!EnsureEnabled4(row, key))
                {
                    return false;
                }

                TcpNativeMethods.TCP_ESTATS_DATA_ROD_v0 rod = new TcpNativeMethods.TCP_ESTATS_DATA_ROD_v0();
                uint size = (uint)Marshal.SizeOf(typeof(TcpNativeMethods.TCP_ESTATS_DATA_ROD_v0));
                uint result = TcpNativeMethods.GetPerTcpConnectionEStats(
                    ref row,
                    TcpNativeMethods.TcpConnectionEstatsData,
                    IntPtr.Zero, 0, 0,
                    IntPtr.Zero, 0, 0,
                    ref rod, 0, size);

                if (result != TcpNativeMethods.ErrorSuccess)
                {
                    return false;
                }

                bytesIn = rod.DataBytesIn;
                bytesOut = rod.DataBytesOut;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private bool EnsureEnabled4(TcpNativeMethods.MIB_TCPROW row, string key)
        {
            lock (_stateLock)
            {
                if (_accessDenied)
                {
                    return false;
                }
                if (_enabledConnections.Contains(key))
                {
                    return true;
                }
            }

            byte enable = 1;
            try
            {
                uint result = TcpNativeMethods.SetPerTcpConnectionEStats(
                    ref row,
                    TcpNativeMethods.TcpConnectionEstatsData,
                    ref enable, 0, 1,
                    IntPtr.Zero, 0, 0,
                    IntPtr.Zero, 0, 0);

                if (result == TcpNativeMethods.ErrorSuccess)
                {
                    lock (_stateLock)
                    {
                        _enabledConnections.Add(key);
                        _readSucceeded = true;
                        _accessDenied = false;
                    }
                    return true;
                }

                if (result == TcpNativeMethods.ErrorAccessDenied && !_readSucceeded)
                {
                    lock (_stateLock)
                    {
                        _accessDenied = true;
                        if (!_loggedBlocked)
                        {
                            _loggedBlocked = true;
                            Log.Info("Per-connection TCP statistics are blocked (not elevated). " +
                                     "Per-app traffic requires administrator rights.");
                        }
                    }
                }
                return false;
            }
            catch
            {
                return false;
            }
        }

        private bool TryGetDataBytes6(
            TcpNativeMethods.MIB_TCP6ROW_OWNER_PID owner,
            string key,
            out ulong bytesIn,
            out ulong bytesOut)
        {
            bytesIn = 0;
            bytesOut = 0;

            try
            {
                TcpNativeMethods.MIB_TCP6ROW row = new TcpNativeMethods.MIB_TCP6ROW
                {
                    LocalAddr = owner.LocalAddr,
                    LocalScopeId = owner.LocalScopeId,
                    LocalPort = owner.LocalPort,
                    RemoteAddr = owner.RemoteAddr,
                    RemoteScopeId = owner.RemoteScopeId,
                    RemotePort = owner.RemotePort,
                    State = owner.State
                };

                if (!EnsureEnabled6(row, key))
                {
                    return false;
                }

                TcpNativeMethods.TCP_ESTATS_DATA_ROD_v0 rod = new TcpNativeMethods.TCP_ESTATS_DATA_ROD_v0();
                uint size = (uint)Marshal.SizeOf(typeof(TcpNativeMethods.TCP_ESTATS_DATA_ROD_v0));
                uint result = TcpNativeMethods.GetPerTcp6ConnectionEStats(
                    ref row,
                    TcpNativeMethods.TcpConnectionEstatsData,
                    IntPtr.Zero, 0, 0,
                    IntPtr.Zero, 0, 0,
                    ref rod, 0, size);

                if (result != TcpNativeMethods.ErrorSuccess)
                {
                    return false;
                }

                bytesIn = rod.DataBytesIn;
                bytesOut = rod.DataBytesOut;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private bool EnsureEnabled6(TcpNativeMethods.MIB_TCP6ROW row, string key)
        {
            lock (_stateLock)
            {
                if (_accessDenied)
                {
                    return false;
                }
                if (_enabledConnections.Contains(key))
                {
                    return true;
                }
            }

            byte enable = 1;
            try
            {
                uint result = TcpNativeMethods.SetPerTcp6ConnectionEStats(
                    ref row,
                    TcpNativeMethods.TcpConnectionEstatsData,
                    ref enable, 0, 1,
                    IntPtr.Zero, 0, 0,
                    IntPtr.Zero, 0, 0);

                if (result == TcpNativeMethods.ErrorSuccess)
                {
                    lock (_stateLock)
                    {
                        _enabledConnections.Add(key);
                        _readSucceeded = true;
                        _accessDenied = false;
                    }
                    return true;
                }

                if (result == TcpNativeMethods.ErrorAccessDenied && !_readSucceeded)
                {
                    lock (_stateLock)
                    {
                        _accessDenied = true;
                        if (!_loggedBlocked)
                        {
                            _loggedBlocked = true;
                            Log.Info("Per-connection TCP statistics are blocked (not elevated). " +
                                     "Per-app traffic requires administrator rights.");
                        }
                    }
                }
                return false;
            }
            catch
            {
                return false;
            }
        }

        private static List<TcpNativeMethods.MIB_TCPROW_OWNER_PID> ReadTcp4Table()
        {
            int size = 0;
            uint result = TcpNativeMethods.GetExtendedTcpTable(
                IntPtr.Zero, ref size, true, TcpNativeMethods.AfInet,
                TcpNativeMethods.TcpTableOwnerPidAll, 0);

            if (result != TcpNativeMethods.ErrorInsufficientBuffer && result != TcpNativeMethods.ErrorSuccess)
            {
                throw new InvalidOperationException("GetExtendedTcpTable(IPv4) sizing failed: " + result);
            }

            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                result = TcpNativeMethods.GetExtendedTcpTable(
                    buffer, ref size, true, TcpNativeMethods.AfInet,
                    TcpNativeMethods.TcpTableOwnerPidAll, 0);
                if (result != TcpNativeMethods.ErrorSuccess)
                {
                    throw new InvalidOperationException("GetExtendedTcpTable(IPv4) failed: " + result);
                }

                int count = Marshal.ReadInt32(buffer);
                IntPtr rowPointer = IntPtr.Add(buffer, 4);
                int rowSize = Marshal.SizeOf(typeof(TcpNativeMethods.MIB_TCPROW_OWNER_PID));
                List<TcpNativeMethods.MIB_TCPROW_OWNER_PID> rows =
                    new List<TcpNativeMethods.MIB_TCPROW_OWNER_PID>(count);

                for (int i = 0; i < count; i++)
                {
                    rows.Add(Marshal.PtrToStructure<TcpNativeMethods.MIB_TCPROW_OWNER_PID>(
                        IntPtr.Add(rowPointer, i * rowSize)));
                }
                return rows;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private static List<TcpNativeMethods.MIB_TCP6ROW_OWNER_PID> ReadTcp6Table()
        {
            int size = 0;
            uint result = TcpNativeMethods.GetExtendedTcpTable(
                IntPtr.Zero, ref size, true, TcpNativeMethods.AfInet6,
                TcpNativeMethods.TcpTableOwnerPidAll, 0);

            if (result != TcpNativeMethods.ErrorInsufficientBuffer && result != TcpNativeMethods.ErrorSuccess)
            {
                throw new InvalidOperationException("GetExtendedTcpTable(IPv6) sizing failed: " + result);
            }

            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                result = TcpNativeMethods.GetExtendedTcpTable(
                    buffer, ref size, true, TcpNativeMethods.AfInet6,
                    TcpNativeMethods.TcpTableOwnerPidAll, 0);
                if (result != TcpNativeMethods.ErrorSuccess)
                {
                    throw new InvalidOperationException("GetExtendedTcpTable(IPv6) failed: " + result);
                }

                int count = Marshal.ReadInt32(buffer);
                IntPtr rowPointer = IntPtr.Add(buffer, 4);
                int rowSize = Marshal.SizeOf(typeof(TcpNativeMethods.MIB_TCP6ROW_OWNER_PID));
                List<TcpNativeMethods.MIB_TCP6ROW_OWNER_PID> rows =
                    new List<TcpNativeMethods.MIB_TCP6ROW_OWNER_PID>(count);

                for (int i = 0; i < count; i++)
                {
                    rows.Add(Marshal.PtrToStructure<TcpNativeMethods.MIB_TCP6ROW_OWNER_PID>(
                        IntPtr.Add(rowPointer, i * rowSize)));
                }
                return rows;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private (string Name, string Display) GetProcessInfo(int pid)
        {
            if (pid <= 0)
            {
                return ("System", "System");
            }

            lock (_stateLock)
            {
                if (_processCache.TryGetValue(pid, out (string Name, string Display, DateTime Cached) cached) &&
                    (DateTime.UtcNow - cached.Cached).TotalSeconds < 30)
                {
                    return (cached.Name, cached.Display);
                }
            }

            string name = "Unknown";
            string display = "Unknown";
            try
            {
                using Process process = Process.GetProcessById(pid);
                name = process.ProcessName;
                display = name;
                try
                {
                    string? path = process.MainModule?.FileName;
                    if (!string.IsNullOrWhiteSpace(path))
                    {
                        FileVersionInfo version = FileVersionInfo.GetVersionInfo(path);
                        if (!string.IsNullOrWhiteSpace(version.FileDescription))
                        {
                            display = version.FileDescription!.Trim();
                        }
                    }
                }
                catch
                {
                }
            }
            catch
            {
            }

            lock (_stateLock)
            {
                _processCache[pid] = (name, display, DateTime.UtcNow);
            }
            return (name, display);
        }

        private static IPAddress ToIPv4(uint address)
        {
            return new IPAddress(BitConverter.GetBytes(address));
        }

        private static int ToPort(uint port)
        {
            return (int)(((port & 0xFF) << 8) | ((port >> 8) & 0xFF));
        }

        private static bool IsExcludedEndpoint(IPAddress local, IPAddress remote, int remotePort)
        {
            if (IPAddress.IsLoopback(local) || IPAddress.IsLoopback(remote))
            {
                return true;
            }
            if (remotePort == 0)
            {
                return true;
            }
            if (local.Equals(IPAddress.Any) || local.Equals(IPAddress.IPv6Any) ||
                remote.Equals(IPAddress.Any) || remote.Equals(IPAddress.IPv6Any))
            {
                return true;
            }
            return false;
        }

        private void PruneState(HashSet<string> seen)
        {
            lock (_stateLock)
            {
                DateTime cutoff = DateTime.UtcNow.AddMinutes(-10);
                List<string> stale = _lastSeen
                    .Where(pair => pair.Value < cutoff)
                    .Select(pair => pair.Key)
                    .ToList();

                foreach (string key in stale)
                {
                    _lastSeen.Remove(key);
                    _previousBytes.Remove(key);
                    _enabledConnections.Remove(key);
                }

                if (_processCache.Count > 512)
                {
                    List<int> oldPids = _processCache
                        .Where(pair => (DateTime.UtcNow - pair.Value.Cached).TotalMinutes > 5)
                        .Select(pair => pair.Key)
                        .ToList();
                    foreach (int pid in oldPids)
                    {
                        _processCache.Remove(pid);
                    }
                }
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _timer?.Dispose();
            _timer = null;
        }
    }
}
