using System.Windows;

namespace PcMonitor.Services
{
    public static class ThemeManager
    {
        public static void Apply(string theme)
        {
            string name = string.Equals(theme, "Light", StringComparison.OrdinalIgnoreCase)
                ? "Light"
                : "Dark";

            var dictionary = new ResourceDictionary
            {
                Source = new Uri($"Themes/{name}.xaml", UriKind.Relative)
            };

            var application = Application.Current;
            if (application == null)
            {
                return;
            }

            var merged = application.Resources.MergedDictionaries;
            if (merged.Count > 0)
            {
                merged[0] = dictionary;
            }
            else
            {
                merged.Add(dictionary);
            }
        }
    }
}
