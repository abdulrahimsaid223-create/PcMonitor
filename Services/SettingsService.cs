using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using PcMonitor.Infrastructure;
using PcMonitor.Models;

namespace PcMonitor.Services
{
    public sealed class SettingsService
    {
        private static readonly JsonSerializerOptions Options = CreateOptions();

        private static JsonSerializerOptions CreateOptions()
        {
            JsonSerializerOptions options = new JsonSerializerOptions
            {
                WriteIndented = true
            };
            options.Converters.Add(new JsonStringEnumConverter());
            return options;
        }

        private readonly object _gate = new object();
        private AppSettings _current = new AppSettings();

        public AppSettings Current => _current;

        public void Load()
        {
            lock (_gate)
            {
                try
                {
                    if (File.Exists(AppPaths.SettingsPath))
                    {
                        string json = File.ReadAllText(AppPaths.SettingsPath);
                        AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(json, Options);
                        if (loaded != null)
                        {
                            using (JsonDocument document = JsonDocument.Parse(json))
                            {
                                bool hasMode = document.RootElement.TryGetProperty(
                                    nameof(AppSettings.SpeedDisplayMode), out _);

                                // Older builds stored "Units": "Mbps", "MB/s" or
                                // "KB/s". Keep those choices when no newer mode
                                // exists; anything else starts automatic.
                                if (!hasMode &&
                                    document.RootElement.TryGetProperty("Units", out JsonElement legacy) &&
                                    legacy.ValueKind == JsonValueKind.String)
                                {
                                    string? units = legacy.GetString();
                                    if (string.Equals(units, "Mbps", StringComparison.OrdinalIgnoreCase))
                                    {
                                        loaded.SpeedDisplayMode = SpeedDisplayMode.Megabits;
                                    }
                                    else if (string.Equals(units, "MB/s", StringComparison.OrdinalIgnoreCase))
                                    {
                                        loaded.SpeedDisplayMode = SpeedDisplayMode.Megabytes;
                                    }
                                    else if (string.Equals(units, "KB/s", StringComparison.OrdinalIgnoreCase))
                                    {
                                        loaded.SpeedDisplayMode = SpeedDisplayMode.Kilobytes;
                                    }
                                }
                            }

                            _current = loaded;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.Error("Failed to load settings; using defaults.", ex);
                    _current = new AppSettings();
                }

                if (_current.Alerts == null)
                {
                    _current.Alerts = new AlertSettings();
                }
                if (string.IsNullOrWhiteSpace(_current.Theme))
                {
                    _current.Theme = "Dark";
                }
                if (_current.RefreshIntervalMs < 250)
                {
                    _current.RefreshIntervalMs = 1000;
                }
                if (_current.ProcessSampleIntervalMs < 500)
                {
                    _current.ProcessSampleIntervalMs = 2000;
                }
                if (_current.GpuIntervalMs < 1000)
                {
                    _current.GpuIntervalMs = 5000;
                }
                if (_current.GraphIntervalMs < 500)
                {
                    _current.GraphIntervalMs = 2000;
                }
                if (_current.TaskbarUpdateMs < 250)
                {
                    _current.TaskbarUpdateMs = 1000;
                }
            }
        }

        public void Save()
        {
            lock (_gate)
            {
                try
                {
                    string json = JsonSerializer.Serialize(_current, Options);
                    string temp = AppPaths.SettingsPath + ".tmp";
                    File.WriteAllText(temp, json);
                    File.Copy(temp, AppPaths.SettingsPath, true);
                    File.Delete(temp);
                }
                catch (Exception ex)
                {
                    Log.Error("Failed to save settings.", ex);
                }
            }
        }
    }
}
