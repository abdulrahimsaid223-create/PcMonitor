using System.Windows;
using System.Windows.Input;
using PcMonitor.Infrastructure;

namespace PcMonitor.Views
{
    public partial class FloatingWidget : Window
    {
        public FloatingWidget()
        {
            InitializeComponent();
        }

        public event Action? HideRequested;

        private void OnDrag(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
            {
                return;
            }

            try
            {
                DragMove();
            }
            catch (InvalidOperationException)
            {
                // Mouse released before the drag started; nothing to do.
            }
        }

        private void OnHide(object sender, RoutedEventArgs e)
        {
            HideRequested?.Invoke();
        }
    }
}
