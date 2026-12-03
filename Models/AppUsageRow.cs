using System.Windows.Media;
using PcMonitor.Infrastructure;

namespace PcMonitor.Models
{
    public sealed class AppUsageRow : ObservableObject
    {
        private string _processName = string.Empty;
        private string _displayName = string.Empty;
        private string _processIdText = string.Empty;
        private string _status = "Idle";
        private ImageSource? _icon;
        private bool _isActive;
        private double _downBps;
        private double _upBps;
        private double _share;
        private long _periodDown;
        private long _periodUp;
        private int _activeConnections;

        public string ProcessName
        {
            get => _processName;
            set => SetProperty(ref _processName, value);
        }

        public string DisplayName
        {
            get => _displayName;
            set => SetProperty(ref _displayName, value);
        }

        public string ProcessIdText
        {
            get => _processIdText;
            set => SetProperty(ref _processIdText, value);
        }

        public string Status
        {
            get => _status;
            set => SetProperty(ref _status, value);
        }

        public ImageSource? Icon
        {
            get => _icon;
            set => SetProperty(ref _icon, value);
        }

        public bool IsActive
        {
            get => _isActive;
            set
            {
                if (SetProperty(ref _isActive, value))
                {
                    Status = value ? "Active" : "Idle";
                }
            }
        }

        public double DownBps
        {
            get => _downBps;
            set
            {
                if (SetProperty(ref _downBps, value))
                {
                    OnPropertyChanged(nameof(DownText));
                }
            }
        }

        public double UpBps
        {
            get => _upBps;
            set
            {
                if (SetProperty(ref _upBps, value))
                {
                    OnPropertyChanged(nameof(UpText));
                }
            }
        }

        public double Share
        {
            get => _share;
            set
            {
                if (SetProperty(ref _share, value))
                {
                    OnPropertyChanged(nameof(ShareText));
                }
            }
        }

        public long PeriodDown
        {
            get => _periodDown;
            set
            {
                if (SetProperty(ref _periodDown, value))
                {
                    OnPropertyChanged(nameof(PeriodDownText));
                    OnPropertyChanged(nameof(Total));
                    OnPropertyChanged(nameof(TotalText));
                }
            }
        }

        public long PeriodUp
        {
            get => _periodUp;
            set
            {
                if (SetProperty(ref _periodUp, value))
                {
                    OnPropertyChanged(nameof(PeriodUpText));
                    OnPropertyChanged(nameof(Total));
                    OnPropertyChanged(nameof(TotalText));
                }
            }
        }

        public int ActiveConnections
        {
            get => _activeConnections;
            set => SetProperty(ref _activeConnections, value);
        }

        public long Total => PeriodDown + PeriodUp;

        public string DownText => Format.Speed(DownBps);
        public string UpText => Format.Speed(UpBps);
        public string PeriodDownText => Format.Bytes(PeriodDown);
        public string PeriodUpText => Format.Bytes(PeriodUp);
        public string TotalText => Format.Bytes(Total);
        public string ShareText => Share.ToString("0.0") + "%";
    }
}
