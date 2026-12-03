using System.Windows;
using System.Windows.Media;

namespace PcMonitor.Controls
{
    public enum ChartMode
    {
        Line,
        Bars
    }

    /// <summary>
    /// Lightweight chart rendered directly with a DrawingContext: no third-party
    /// dependency, no per-sample UI elements, and cheap enough to redraw once a second.
    /// </summary>
    public sealed class MiniChart : FrameworkElement
    {
        public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
            nameof(Values),
            typeof(IEnumerable<double>),
            typeof(MiniChart),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty Values2Property = DependencyProperty.Register(
            nameof(Values2),
            typeof(IEnumerable<double>),
            typeof(MiniChart),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
            nameof(Stroke),
            typeof(Brush),
            typeof(MiniChart),
            new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty Stroke2Property = DependencyProperty.Register(
            nameof(Stroke2),
            typeof(Brush),
            typeof(MiniChart),
            new FrameworkPropertyMetadata(Brushes.MediumSeaGreen, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
            nameof(Fill),
            typeof(Brush),
            typeof(MiniChart),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(
            nameof(GridBrush),
            typeof(Brush),
            typeof(MiniChart),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
            nameof(MaxValue),
            typeof(double),
            typeof(MiniChart),
            new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty AutoScaleProperty = DependencyProperty.Register(
            nameof(AutoScale),
            typeof(bool),
            typeof(MiniChart),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty ModeProperty = DependencyProperty.Register(
            nameof(Mode),
            typeof(ChartMode),
            typeof(MiniChart),
            new FrameworkPropertyMetadata(ChartMode.Line, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
            nameof(StrokeThickness),
            typeof(double),
            typeof(MiniChart),
            new FrameworkPropertyMetadata(2d, FrameworkPropertyMetadataOptions.AffectsRender));

        public IEnumerable<double>? Values
        {
            get => (IEnumerable<double>?)GetValue(ValuesProperty);
            set => SetValue(ValuesProperty, value);
        }

        public IEnumerable<double>? Values2
        {
            get => (IEnumerable<double>?)GetValue(Values2Property);
            set => SetValue(Values2Property, value);
        }

        public Brush? Stroke
        {
            get => (Brush?)GetValue(StrokeProperty);
            set => SetValue(StrokeProperty, value);
        }

        public Brush? Stroke2
        {
            get => (Brush?)GetValue(Stroke2Property);
            set => SetValue(Stroke2Property, value);
        }

        public Brush? Fill
        {
            get => (Brush?)GetValue(FillProperty);
            set => SetValue(FillProperty, value);
        }

        public Brush? GridBrush
        {
            get => (Brush?)GetValue(GridBrushProperty);
            set => SetValue(GridBrushProperty, value);
        }

        public double MaxValue
        {
            get => (double)GetValue(MaxValueProperty);
            set => SetValue(MaxValueProperty, value);
        }

        public bool AutoScale
        {
            get => (bool)GetValue(AutoScaleProperty);
            set => SetValue(AutoScaleProperty, value);
        }

        public ChartMode Mode
        {
            get => (ChartMode)GetValue(ModeProperty);
            set => SetValue(ModeProperty, value);
        }

        public double StrokeThickness
        {
            get => (double)GetValue(StrokeThicknessProperty);
            set => SetValue(StrokeThicknessProperty, value);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double width = ActualWidth;
            double height = ActualHeight;
            if (width <= 0 || height <= 0)
            {
                return;
            }

            if (GridBrush != null)
            {
                Pen gridPen = new Pen(GridBrush, 1);
                gridPen.Freeze();
                for (int i = 1; i < 4; i++)
                {
                    double y = height * i / 4.0;
                    dc.DrawLine(gridPen, new Point(0, y), new Point(width, y));
                }
            }

            double[] primary = ToArray(Values);
            double[] secondary = ToArray(Values2);
            if (primary.Length < 2 && secondary.Length < 2)
            {
                return;
            }

            double max = AutoScale ? ComputeMax(primary, secondary) : Math.Max(1, MaxValue);
            double padding = StrokeThickness;

            if (Mode == ChartMode.Bars)
            {
                DrawBars(dc, primary, width, height, max, padding);
                return;
            }

            if (Fill != null && primary.Length >= 2)
            {
                dc.DrawGeometry(Fill, null, BuildArea(primary, width, height, max, padding));
            }

            if (primary.Length >= 2)
            {
                dc.DrawGeometry(null, CreatePen(Stroke, StrokeThickness), BuildLine(primary, width, height, max, padding));
            }

            if (secondary.Length >= 2)
            {
                dc.DrawGeometry(null, CreatePen(Stroke2, StrokeThickness), BuildLine(secondary, width, height, max, padding));
            }
        }

        private void DrawBars(DrawingContext dc, double[] values, double width, double height, double max, double padding)
        {
            if (values.Length == 0 || Stroke == null)
            {
                return;
            }

            double slot = width / values.Length;
            double barWidth = Math.Max(2, slot * 0.62);
            Brush brush = Fill ?? Stroke;

            for (int i = 0; i < values.Length; i++)
            {
                double value = Math.Clamp(values[i], 0, max);
                double barHeight = (height - padding * 2) * (value / max);
                if (barHeight < 1)
                {
                    barHeight = 1;
                }
                double x = i * slot + (slot - barWidth) / 2;
                double y = height - padding - barHeight;
                dc.DrawRoundedRectangle(brush, null, new Rect(x, y, barWidth, barHeight), 3, 3);
            }
        }

        private static Pen CreatePen(Brush? brush, double thickness)
        {
            Pen pen = new Pen(brush ?? Brushes.DodgerBlue, thickness)
            {
                LineJoin = PenLineJoin.Round,
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            pen.Freeze();
            return pen;
        }

        private static Point[] BuildPoints(double[] values, double width, double height, double max, double padding)
        {
            Point[] points = new Point[values.Length];
            double usableWidth = Math.Max(1, width - padding * 2);
            double usableHeight = Math.Max(1, height - padding * 2);
            double step = values.Length > 1 ? usableWidth / (values.Length - 1) : 0;

            for (int i = 0; i < values.Length; i++)
            {
                double value = Math.Clamp(values[i], 0, max);
                double x = padding + i * step;
                double y = padding + usableHeight - (value / max) * usableHeight;
                points[i] = new Point(x, y);
            }
            return points;
        }

        private static StreamGeometry BuildLine(double[] values, double width, double height, double max, double padding)
        {
            Point[] points = BuildPoints(values, width, height, max, padding);
            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext context = geometry.Open())
            {
                context.BeginFigure(points[0], false, false);
                for (int i = 1; i < points.Length; i++)
                {
                    context.LineTo(points[i], true, false);
                }
            }
            geometry.Freeze();
            return geometry;
        }

        private static StreamGeometry BuildArea(double[] values, double width, double height, double max, double padding)
        {
            Point[] points = BuildPoints(values, width, height, max, padding);
            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext context = geometry.Open())
            {
                context.BeginFigure(new Point(points[0].X, height), true, true);
                context.LineTo(points[0], true, false);
                for (int i = 1; i < points.Length; i++)
                {
                    context.LineTo(points[i], true, false);
                }
                context.LineTo(new Point(points[points.Length - 1].X, height), true, false);
            }
            geometry.Freeze();
            return geometry;
        }

        private static double ComputeMax(double[] primary, double[] secondary)
        {
            double max = 1;
            foreach (double value in primary)
            {
                if (value > max)
                {
                    max = value;
                }
            }
            foreach (double value in secondary)
            {
                if (value > max)
                {
                    max = value;
                }
            }
            return max * 1.15;
        }

        private static double[] ToArray(IEnumerable<double>? values)
        {
            if (values == null)
            {
                return Array.Empty<double>();
            }
            return values as double[] ?? values.ToArray();
        }
    }
}
