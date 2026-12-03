using PcMonitor.Models;
using Xunit;

namespace PcMonitor.Tests
{
    public sealed class SettingsTests
    {
        [Fact]
        public void Defaults_UseIndependentSamplingIntervals()
        {
            AppSettings settings = new AppSettings();

            Assert.Equal(1000, settings.RefreshIntervalMs);
            Assert.Equal(5000, settings.GpuIntervalMs);
            Assert.Equal(2000, settings.GraphIntervalMs);
            Assert.Equal(2000, settings.ProcessSampleIntervalMs);
        }

        [Fact]
        public void AllSpeedDisplayModesAreAvailable()
        {
            Assert.True(System.Enum.IsDefined(typeof(SpeedDisplayMode), SpeedDisplayMode.Automatic));
            Assert.True(System.Enum.IsDefined(typeof(SpeedDisplayMode), SpeedDisplayMode.Kilobytes));
            Assert.True(System.Enum.IsDefined(typeof(SpeedDisplayMode), SpeedDisplayMode.Megabytes));
            Assert.True(System.Enum.IsDefined(typeof(SpeedDisplayMode), SpeedDisplayMode.Megabits));
        }
    }
}
