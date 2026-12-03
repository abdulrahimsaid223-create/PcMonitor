using System.Diagnostics;
using System.Net.NetworkInformation;
using PcMonitor.Infrastructure;
using PcMonitor.Models;

namespace PcMonitor.Services
{
    public sealed class NetworkService : IDisposable
    {
        private static readonly string[] VirtualKeywords =
        {
            "virtual", "hyper-v", "vmware", "vbox", "virtualbox", "loopback",
            "pseudo", "teredo", "isatap", "tap-", "tun", "wireguard", "vpn",
            "bluetooth", "npcap", "wintun"
        };

        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly Dictionary<string, (long Down, long Up)> _previous = new();
        private readonly HashSet<string> _loggedFailures = new(StringComparer.Ordinal);
        private List<NetworkInterface> _adapters = new List<NetworkInterface>();
        private TimeSpan _lastAdapterRefresh = TimeSpan.MinValue;
        private TimeSpan _lastSample;

        private static readonly TimeSpan AdapterRefreshInterval = TimeSpan.FromSeconds(10);

        public NetworkSample Sample()
        {
            NetworkSample sample = new NetworkSample { Timestamp = DateTime.Now };
            List<(AdapterSample Adapter, long DeltaDown, long DeltaUp)> pending =
                new List<(AdapterSample, long, long)>();

            long totalDown = 0;
            long totalUp = 0;
            long deltaDown = 0;
            long deltaUp = 0;

            TimeSpan adapterTime = _clock.Elapsed;

            try
            {
                foreach (NetworkInterface adapter in GetAdapters(adapterTime))
                {
                    try
                    {
                        IPInterfaceStatistics stats = adapter.GetIPStatistics();
                        long down = stats.BytesReceived;
                        long up = stats.BytesSent;

                        bool hadPrevious = _previous.TryGetValue(adapter.Id, out (long Down, long Up) previous);
                        long dd = hadPrevious ? down - previous.Down : 0;
                        long du = hadPrevious ? up - previous.Up : 0;
                        if (dd < 0)
                        {
                            dd = 0;
                        }
                        if (du < 0)
                        {
                            du = 0;
                        }

                        _previous[adapter.Id] = (down, up);
                        _loggedFailures.Remove(adapter.Id);
                        totalDown += down;
                        totalUp += up;
                        deltaDown += dd;
                        deltaUp += du;

                        AdapterSample item = new AdapterSample
                        {
                            Name = adapter.Name,
                            Description = adapter.Description,
                            Type = DescribeType(adapter.NetworkInterfaceType),
                            Status = adapter.OperationalStatus.ToString(),
                            SpeedMbps = adapter.Speed > 0 ? adapter.Speed / 1_000_000.0 : 0,
                            TotalDownBytes = down,
                            TotalUpBytes = up
                        };
                        pending.Add((item, dd, du));
                    }
                    catch (Exception ex)
                    {
                        // The adapter list is stale; rebuild it next tick.
                        _adapters = new List<NetworkInterface>();
                        _lastAdapterRefresh = TimeSpan.MinValue;
                        if (_loggedFailures.Add(adapter.Id))
                        {
                            Log.Error($"Failed to read adapter '{adapter.Name}'.", ex);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _adapters = new List<NetworkInterface>();
                _lastAdapterRefresh = TimeSpan.MinValue;
                Log.Error("Failed to enumerate network adapters.", ex);
            }

            TimeSpan now = _clock.Elapsed;
            double seconds = (now - _lastSample).TotalSeconds;
            _lastSample = now;
            if (seconds <= 0 || seconds > 30)
            {
                seconds = 1;
            }

            foreach ((AdapterSample adapter, long dd, long du) in pending)
            {
                adapter.DownBps = dd / seconds;
                adapter.UpBps = du / seconds;
                sample.Adapters.Add(adapter);
            }

            sample.DeltaDownBytes = deltaDown;
            sample.DeltaUpBytes = deltaUp;
            sample.DownBps = deltaDown / seconds;
            sample.UpBps = deltaUp / seconds;
            sample.TotalDownBytes = totalDown;
            sample.TotalUpBytes = totalUp;
            return sample;
        }

        private List<NetworkInterface> GetAdapters(TimeSpan now)
        {
            // Enumerating interfaces costs several milliseconds; the adapter set
            // changes rarely, so refresh periodically and on read failures while
            // still polling per-adapter counters every sample.
            if (_adapters.Count > 0 && (now - _lastAdapterRefresh) < AdapterRefreshInterval)
            {
                return _adapters;
            }

            _lastAdapterRefresh = now;
            List<NetworkInterface> adapters = new List<NetworkInterface>();
            foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (IsIncluded(adapter))
                {
                    adapters.Add(adapter);
                }
            }

            _adapters = adapters;

            if (_previous.Count > 0)
            {
                HashSet<string> current = new HashSet<string>(
                    adapters.Select(adapter => adapter.Id), StringComparer.Ordinal);
                List<string> stale = _previous.Keys.Where(id => !current.Contains(id)).ToList();
                foreach (string id in stale)
                {
                    _previous.Remove(id);
                    _loggedFailures.Remove(id);
                }
            }

            return _adapters;
        }

        private static bool IsIncluded(NetworkInterface adapter)
        {
            if (adapter.OperationalStatus != OperationalStatus.Up)
            {
                return false;
            }
            if (adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                adapter.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
            {
                return false;
            }

            string text = (adapter.Name + " " + adapter.Description).ToLowerInvariant();
            foreach (string keyword in VirtualKeywords)
            {
                if (text.Contains(keyword, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        private static string DescribeType(NetworkInterfaceType type)
        {
            return type switch
            {
                NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT
                    => "Ethernet",
                NetworkInterfaceType.Wireless80211 => "Wi-Fi",
                NetworkInterfaceType.Ppp => "PPP",
                _ => type.ToString()
            };
        }

        public void Dispose()
        {
        }
    }
}
