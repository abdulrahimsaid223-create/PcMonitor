using System.Drawing.Drawing2D;
using System.Drawing.Text;
using PcMonitor.Infrastructure;
using PcMonitor.Models;
using PcMonitor.Services;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace PcMonitor.Services
{
    /// <summary>
    /// System tray integration: live icon, tooltip with the selected indicators,
    /// and the app menu. Uses WinForms NotifyIcon from the WPF process.
    /// </summary>
    public sealed class TrayService : IDisposable
    {
        private readonly Forms.NotifyIcon _icon;
        private readonly Forms.ContextMenuStrip _menu;
        private readonly Forms.ToolStripMenuItem _widgetItem;
        private readonly Forms.ToolStripMenuItem _startupItem;
        private readonly Action _openDashboard;
        private readonly Action _openSettings;
        private readonly Action<bool> _setWidgetVisible;

        private Drawing.Icon? _currentIcon;
        private string _lastKey = string.Empty;
        private string _lastTooltip = string.Empty;
        private bool _disposed;

        public TrayService(
            Action openDashboard,
            Action openSettings,
            Action<bool> setWidgetVisible,
            Func<bool> widgetVisible,
            Func<bool> startupEnabled,
            Action<bool> setStartup)
        {
            _openDashboard = openDashboard;
            _openSettings = openSettings;
            _setWidgetVisible = setWidgetVisible;

            _menu = new Forms.ContextMenuStrip();
            _menu.Items.Add("Open dashboard", null, delegate { _openDashboard(); });
            _menu.Items.Add("Settings", null, delegate { _openSettings(); });
            _menu.Items.Add(new Forms.ToolStripSeparator());

            _widgetItem = new Forms.ToolStripMenuItem("Floating widget");
            _widgetItem.Click += delegate { _setWidgetVisible(!widgetVisible()); };
            _menu.Items.Add(_widgetItem);

            _startupItem = new Forms.ToolStripMenuItem("Start with Windows");
            _startupItem.Click += delegate { setStartup(!startupEnabled()); };
            _menu.Items.Add(_startupItem);

            _menu.Items.Add(new Forms.ToolStripSeparator());
            _menu.Items.Add("Exit", null, delegate { App.RequestExit(); });

            _menu.Opening += delegate
            {
                _widgetItem.Checked = widgetVisible();
                _startupItem.Checked = startupEnabled();
            };

            _icon = new Forms.NotifyIcon
            {
                ContextMenuStrip = _menu,
                Icon = Drawing.SystemIcons.Application,
                Text = "PcMonitor",
                Visible = true
            };
            _icon.DoubleClick += delegate { _openDashboard(); };
        }

        public void Update(HardwareSample hardware, NetworkSample network, AppSettings settings)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                Indicator indicator = PickIndicator(hardware, network, settings);
                string key = indicator.Key + "|" + indicator.Value.ToString("0.0") + "|" + indicator.Unit;
                if (key != _lastKey)
                {
                    _lastKey = key;
                    Drawing.Icon icon = CreateIcon(indicator);
                    _icon.Icon = icon;
                    if (_currentIcon != null)
                    {
                        _currentIcon.Dispose();
                    }
                    _currentIcon = icon;
                }

                string tooltip = BuildTooltip(hardware, network, settings);
                if (tooltip != _lastTooltip)
                {
                    _lastTooltip = tooltip;
                    _icon.Text = tooltip;
                }
            }
            catch (Exception ex)
            {
                Log.Error("Tray update failed.", ex);
            }
        }

        public void Notify(string title, string message)
        {
            if (_disposed)
            {
                return;
            }
            try
            {
                _icon.BalloonTipTitle = title;
                _icon.BalloonTipText = message;
                _icon.BalloonTipIcon = Forms.ToolTipIcon.Info;
                _icon.ShowBalloonTip(6000);
            }
            catch (Exception ex)
            {
                Log.Error("Tray notification failed.", ex);
            }
        }

        private sealed class Indicator
        {
            public string Key { get; set; } = string.Empty;
            public double Value { get; set; }
            public double Fraction { get; set; }
            public string Text { get; set; } = string.Empty;
            public string Unit { get; set; } = string.Empty;
            public Drawing.Color Color { get; set; }
            public string Glyph { get; set; } = string.Empty;
        }

        private static Indicator PickIndicator(HardwareSample hardware, NetworkSample network, AppSettings settings)
        {
            if (settings.ShowTrayCpu)
            {
                return PercentIndicator("cpu", "C", hardware.CpuPercent);
            }
            if (settings.ShowTrayRam)
            {
                return PercentIndicator("ram", "R", hardware.MemoryPercent);
            }
            if (settings.ShowTrayGpu)
            {
                double gpu = hardware.GpuAvailable ? hardware.GpuPercent : 0;
                Indicator indicator = PercentIndicator("gpu", "G", gpu);
                indicator.Text = hardware.GpuAvailable ? indicator.Text : "n/a";
                return indicator;
            }
            if (settings.ShowTrayDownload)
            {
                double bits = network.DownBps * 8;
                return new Indicator
                {
                    Key = "down",
                    Value = bits / 1_000_000.0,
                    Fraction = SpeedFraction(bits / 1_000_000.0),
                    Text = Format.CompactSpeed(network.DownBps, SpeedChannel.Download),
                    Unit = Format.SpeedUnitFor(network.DownBps),
                    Color = Drawing.Color.FromArgb(91, 156, 255),
                    Glyph = "D"
                };
            }
            if (settings.ShowTrayUpload)
            {
                double bits = network.UpBps * 8;
                return new Indicator
                {
                    Key = "up",
                    Value = bits / 1_000_000.0,
                    Fraction = SpeedFraction(bits / 1_000_000.0),
                    Text = Format.CompactSpeed(network.UpBps, SpeedChannel.Upload),
                    Unit = Format.SpeedUnitFor(network.UpBps),
                    Color = Drawing.Color.FromArgb(70, 196, 106),
                    Glyph = "U"
                };
            }

            return PercentIndicator("cpu", "C", hardware.CpuPercent);
        }

        private static Indicator PercentIndicator(string key, string glyph, double percent)
        {
            double value = Math.Clamp(percent, 0, 100);
            Drawing.Color color = value >= 85
                ? Drawing.Color.FromArgb(255, 93, 93)
                : value >= 60
                    ? Drawing.Color.FromArgb(224, 167, 46)
                    : Drawing.Color.FromArgb(70, 196, 106);

            return new Indicator
            {
                Key = key,
                Value = value,
                Fraction = value / 100.0,
                Text = value.ToString("0"),
                Unit = "%",
                Color = color,
                Glyph = glyph
            };
        }

        private static double SpeedFraction(double mbps)
        {
            // Log scale so 0-1000 Mbps maps sensibly onto the ring.
            double value = Math.Log10(1 + Math.Max(0, mbps)) / 3.2;
            return Math.Clamp(value, 0, 1);
        }

        private static string BuildTooltip(HardwareSample hardware, NetworkSample network, AppSettings settings)
        {
            List<string> parts = new List<string>();

            if (settings.ShowTrayCpu)
            {
                parts.Add("CPU " + hardware.CpuPercent.ToString("0") + "%");
            }
            if (settings.ShowTrayRam)
            {
                parts.Add("RAM " + hardware.MemoryPercent.ToString("0") + "%");
            }
            if (settings.ShowTrayGpu)
            {
                parts.Add(hardware.GpuAvailable
                    ? "GPU " + hardware.GpuPercent.ToString("0") + "%"
                    : "GPU n/a");
            }
            if (settings.ShowTrayDownload)
            {
                parts.Add("D " + Format.Speed(network.DownBps, SpeedChannel.Download));
            }
            if (settings.ShowTrayUpload)
            {
                parts.Add("U " + Format.Speed(network.UpBps, SpeedChannel.Upload));
            }

            string text = parts.Count == 0
                ? "PcMonitor"
                : string.Join("  |  ", parts);

            if (text.Length > 63)
            {
                text = text.Substring(0, 63);
            }
            return text;
        }

        private static Drawing.Icon CreateIcon(Indicator indicator)
        {
            using Drawing.Bitmap bitmap = new Drawing.Bitmap(32, 32);
            using Drawing.Graphics graphics = Drawing.Graphics.FromImage(bitmap);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            graphics.Clear(Drawing.Color.Transparent);

            using (Drawing.SolidBrush background = new Drawing.SolidBrush(Drawing.Color.FromArgb(28, 32, 40)))
            {
                graphics.FillEllipse(background, 0, 0, 31, 31);
            }

            using (Drawing.Pen track = new Drawing.Pen(Drawing.Color.FromArgb(58, 65, 78), 3f))
            {
                graphics.DrawEllipse(track, 2.5f, 2.5f, 26f, 26f);
            }

            using (Drawing.Pen arc = new Drawing.Pen(indicator.Color, 3f))
            {
                arc.StartCap = LineCap.Round;
                arc.EndCap = LineCap.Round;
                graphics.DrawArc(arc, 2.5f, 2.5f, 26f, 26f, -90f, (float)(indicator.Fraction * 360.0));
            }

            string text = indicator.Text;
            float size = text.Length >= 4 ? 8f : text.Length == 3 ? 9.5f : 11.5f;
            using (Drawing.Font font = new Drawing.Font("Segoe UI", size, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Point))
            using (Drawing.StringFormat format = new Drawing.StringFormat())
            {
                format.Alignment = Drawing.StringAlignment.Center;
                format.LineAlignment = Drawing.StringAlignment.Center;

                using (Drawing.SolidBrush glyphBrush = new Drawing.SolidBrush(indicator.Color))
                {
                    using Drawing.Font glyphFont = new Drawing.Font("Segoe UI", 6.5f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Point);
                    graphics.DrawString(indicator.Glyph, glyphFont, glyphBrush, new Drawing.RectangleF(0, 3.5f, 32, 9), format);
                }

                graphics.DrawString(text, font, Drawing.Brushes.White, new Drawing.RectangleF(0, 6f, 32, 24), format);
            }

            IntPtr handle = bitmap.GetHicon();
            try
            {
                using Drawing.Icon temporary = Drawing.Icon.FromHandle(handle);
                return (Drawing.Icon)temporary.Clone();
            }
            finally
            {
                NativeMethods.DestroyIcon(handle);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            _icon.Visible = false;
            _icon.Dispose();
            _menu.Dispose();
            if (_currentIcon != null)
            {
                _currentIcon.Dispose();
                _currentIcon = null;
            }
        }
    }
}
