namespace PcMonitor.Models
{
    public sealed class NavItem
    {
        public string Title { get; init; } = string.Empty;
        public string Glyph { get; init; } = string.Empty;
        public object Page { get; init; } = new object();
    }
}
