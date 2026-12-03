namespace PcMonitor.Models
{
    public sealed class UsageTotals
    {
        public long TodayDown { get; set; }
        public long TodayUp { get; set; }
        public long WeekDown { get; set; }
        public long WeekUp { get; set; }
        public long MonthDown { get; set; }
        public long MonthUp { get; set; }
        public long AllDown { get; set; }
        public long AllUp { get; set; }

        public long TodayTotal => TodayDown + TodayUp;
        public long WeekTotal => WeekDown + WeekUp;
        public long MonthTotal => MonthDown + MonthUp;
        public long AllTotal => AllDown + AllUp;
    }

    public sealed class HistoryPoint
    {
        public DateTime Timestamp { get; set; }
        public double Cpu { get; set; }
        public double Ram { get; set; }
        public double Gpu { get; set; }
        public double Disk { get; set; }
        public double DownBps { get; set; }
        public double UpBps { get; set; }
    }

    public sealed class DailyUsage
    {
        public DateTime Date { get; set; }
        public long Down { get; set; }
        public long Up { get; set; }
        public long Total => Down + Up;
    }
}
