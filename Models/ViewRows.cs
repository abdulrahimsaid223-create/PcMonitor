namespace PcMonitor.Models
{
    public sealed class AdapterRow
    {
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string SpeedText { get; set; } = string.Empty;
        public string DownText { get; set; } = string.Empty;
        public string UpText { get; set; } = string.Empty;
    }

    public sealed class DailyRow
    {
        public string Day { get; set; } = string.Empty;
        public string DateText { get; set; } = string.Empty;
        public string DownText { get; set; } = string.Empty;
        public string UpText { get; set; } = string.Empty;
        public string TotalText { get; set; } = string.Empty;
        public long Total { get; set; }
    }

    public sealed class ProcessTotal
    {
        public string ProcessName { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public long Down { get; set; }
        public long Up { get; set; }
        public long Total => Down + Up;
    }

    public sealed class TopAppRow
    {
        public string Name { get; set; } = string.Empty;
        public string TotalText { get; set; } = string.Empty;
        public string RateText { get; set; } = string.Empty;
        public double BarFraction { get; set; }
    }
}
