namespace PcMonitor.Models
{
    /// <summary>How internet speeds choose their display unit.</summary>
    public enum SpeedDisplayMode
    {
        /// <summary>KB/s below 1,000 KB/s, MB/s at or above it (with hysteresis).</summary>
        Automatic,
        Kilobytes,
        Megabytes,
        Megabits
    }

    /// <summary>Download and upload resolve their units independently.</summary>
    public enum SpeedChannel
    {
        Download,
        Upload
    }
}
