namespace PcMonitor.Infrastructure
{
    /// <summary>Fixed-size rolling buffer that snapshots to a plain array for chart binding.</summary>
    public sealed class RingBuffer
    {
        private readonly double[] _values;
        private double[]? _snapshot;
        private int _next;
        private int _count;

        public RingBuffer(int capacity)
        {
            if (capacity < 2)
            {
                capacity = 2;
            }
            _values = new double[capacity];
        }

        public int Capacity => _values.Length;

        public void Add(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                value = 0;
            }

            _values[_next] = value;
            _next = (_next + 1) % _values.Length;
            if (_count < _values.Length)
            {
                _count++;
            }
            _snapshot = null;
        }

        public void Clear()
        {
            Array.Clear(_values, 0, _values.Length);
            _next = 0;
            _count = 0;
            _snapshot = null;
        }

        public double[] ToArray()
        {
            // Chart bindings read the same snapshot until a new sample arrives.
            // SetProperty then sees an unchanged reference and does not force a
            // WPF re-render between graph samples.
            if (_snapshot != null)
            {
                return _snapshot;
            }

            double[] result = new double[_count];
            int start = (_next - _count + _values.Length) % _values.Length;
            for (int i = 0; i < _count; i++)
            {
                result[i] = _values[(start + i) % _values.Length];
            }
            _snapshot = result;
            return result;
        }
    }
}
