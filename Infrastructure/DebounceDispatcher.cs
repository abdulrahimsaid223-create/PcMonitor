using System.Windows.Threading;

namespace PcMonitor.Infrastructure
{
    /// <summary>
    /// Coalesces rapid "something changed" notifications into a single delayed
    /// dispatcher callback. Used for settings saves and other UI-driven work
    /// that should not rewrite files or reapply themes on every keystroke.
    /// </summary>
    public sealed class DebounceDispatcher
    {
        private readonly DispatcherTimer _timer;
        private Action _action = () => { };

        public DebounceDispatcher(TimeSpan delay)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = delay
            };
            _timer.Tick += (_, _) =>
            {
                _timer.Stop();
                Action action = _action;
                _action = () => { };
                action();
            };
        }

        public void Debounce(Action action)
        {
            _action = action ?? (() => { });
            _timer.Stop();
            _timer.Start();
        }

        public void Cancel()
        {
            _timer.Stop();
            _action = () => { };
        }
    }
}
