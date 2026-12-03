using PcMonitor.Infrastructure;
using PcMonitor.Models;
using Xunit;

namespace PcMonitor.Tests
{
    public sealed class FormatTests
    {
        private static void Use(SpeedDisplayMode mode)
        {
            Format.Mode = mode;
            Format.ResetSpeedUnits();
        }

        [Fact]
        public void DefaultSettings_UseAutomaticSpeedMode()
        {
            Assert.Equal(SpeedDisplayMode.Automatic, new AppSettings().SpeedDisplayMode);
        }

        [Theory]
        [InlineData(1, 0.001)]
        [InlineData(250, 0.25)]
        [InlineData(1_000, 1)]
        [InlineData(2_500, 2.5)]
        [InlineData(10_000, 10)]
        public void KBpsToMBps_DividesByThousand(double kilobytes, double expected)
        {
            Assert.Equal(expected, Format.KBpsToMBps(kilobytes), 10);
        }

        [Theory]
        [InlineData(0.001, 1)]
        [InlineData(0.25, 250)]
        [InlineData(1, 1_000)]
        [InlineData(2.5, 2_500)]
        public void MBpsToKBps_MultipliesByThousand(double megabytes, double expected)
        {
            Assert.Equal(expected, Format.MBpsToKBps(megabytes), 10);
        }

        [Fact]
        public void BytesToKBps_UsesDecimalKilobytes()
        {
            Assert.Equal(250.0, Format.BytesToKBps(250_000), 10);
            Assert.Equal(1_000.0, Format.BytesToKBps(1_000_000), 10);
        }

        [Fact]
        public void BytesToMBps_UsesDecimalMegabytes()
        {
            Assert.Equal(1.0, Format.BytesToMBps(1_000_000), 10);
            Assert.Equal(2.5, Format.BytesToMBps(2_500_000), 10);
        }

        [Fact]
        public void UnitRoundTrip_PreservesValue()
        {
            Assert.Equal(12.34, Format.MBpsToKBps(Format.KBpsToMBps(12.34)), 10);
            Assert.Equal(12.34, Format.KBpsToMBps(Format.MBpsToKBps(12.34)), 10);
        }

        [Theory]
        [InlineData(250_000, "250 KB/s")]
        [InlineData(750_000, "750 KB/s")]
        [InlineData(999_000, "999 KB/s")]
        [InlineData(1_000_000, "1.00 MB/s")]
        [InlineData(2_500_000, "2.50 MB/s")]
        [InlineData(10_000_000, "10.00 MB/s")]
        public void Automatic_UsesTheSpecifiedDownloadExamples(double bytesPerSecond, string expected)
        {
            Use(SpeedDisplayMode.Automatic);
            Assert.Equal(expected, Format.Speed(bytesPerSecond, SpeedChannel.Download));
        }

        [Theory]
        [InlineData(500_000, "500 KB/s")]
        [InlineData(1_500_000, "1.50 MB/s")]
        [InlineData(5_000_000, "5.00 MB/s")]
        public void Automatic_UsesTheSpecifiedUploadExamples(double bytesPerSecond, string expected)
        {
            Use(SpeedDisplayMode.Automatic);
            Assert.Equal(expected, Format.Speed(bytesPerSecond, SpeedChannel.Upload));
        }

        [Fact]
        public void Automatic_DownloadAndUploadSwitchIndependently()
        {
            Use(SpeedDisplayMode.Automatic);

            string download = Format.Speed(5_250_000, SpeedChannel.Download);
            string upload = Format.Speed(450_000, SpeedChannel.Upload);

            Assert.Equal("5.25 MB/s", download);
            Assert.Equal("450 KB/s", upload);
            Assert.Equal("\u2193 5.25 MB/s | \u2191 450 KB/s", "\u2193 " + download + " | \u2191 " + upload);
        }

        [Fact]
        public void Automatic_HysteresisPreventsFlickerAroundThreshold()
        {
            Use(SpeedDisplayMode.Automatic);

            Assert.Equal("1.10 MB/s", Format.Speed(1_100_000, SpeedChannel.Download));
            // Above 950 KB/s: stay in MB/s even though it is below 1,000 KB/s.
            Assert.Equal("0.96 MB/s", Format.Speed(960_000, SpeedChannel.Download));
            // Clearly below the band: switch back to KB/s.
            Assert.Equal("940 KB/s", Format.Speed(940_000, SpeedChannel.Download));
        }

        [Fact]
        public void Automatic_HysteresisIsIndependentPerDirection()
        {
            Use(SpeedDisplayMode.Automatic);

            Assert.Equal("1.20 MB/s", Format.Speed(1_200_000, SpeedChannel.Download));
            // Upload has never entered MB/s, so the same 960 KB/s value is KB/s.
            Assert.Equal("960 KB/s", Format.Speed(960_000, SpeedChannel.Upload));
            Assert.Equal("1.00 MB/s", Format.Speed(1_000_000, SpeedChannel.Upload));
        }

        [Fact]
        public void SwitchingMode_ResetsHysteresis()
        {
            Use(SpeedDisplayMode.Automatic);
            Assert.Equal("1.10 MB/s", Format.Speed(1_100_000, SpeedChannel.Download));

            Format.Mode = SpeedDisplayMode.Kilobytes;
            Format.Mode = SpeedDisplayMode.Automatic;

            // A fresh automatic state starts in KB/s until the threshold is crossed.
            Assert.Equal("960 KB/s", Format.Speed(960_000, SpeedChannel.Download));
        }

        [Fact]
        public void AlwaysKilobytes_NeverSwitchesToMegabytes()
        {
            Use(SpeedDisplayMode.Kilobytes);

            Assert.Equal("250 KB/s", Format.Speed(250_000, SpeedChannel.Download));
            Assert.Equal("10000 KB/s", Format.Speed(10_000_000, SpeedChannel.Download));
        }

        [Fact]
        public void AlwaysMegabytes_NeverSwitchesToKilobytes()
        {
            Use(SpeedDisplayMode.Megabytes);

            Assert.Equal("0.25 MB/s", Format.Speed(250_000, SpeedChannel.Download));
            Assert.Equal("10.00 MB/s", Format.Speed(10_000_000, SpeedChannel.Download));
        }

        [Fact]
        public void CompactSpeed_UsesTheSelectedAutomaticUnit()
        {
            Use(SpeedDisplayMode.Automatic);

            Assert.Equal("850K", Format.CompactSpeed(850_000, SpeedChannel.Download));
            Assert.Equal("2.50M", Format.CompactSpeed(2_500_000, SpeedChannel.Download));
            Assert.Equal("450K", Format.CompactSpeed(450_000, SpeedChannel.Upload));
            Assert.Equal("0", Format.CompactSpeed(0, SpeedChannel.Download));
        }

        [Fact]
        public void SpeedValueAndUnitFollowTheResolvedUnit()
        {
            Use(SpeedDisplayMode.Automatic);

            Assert.Equal(500.0, Format.SpeedValue(500_000), 10);
            Assert.Equal("KB/s", Format.SpeedUnitFor(500_000));

            Assert.Equal(2.5, Format.SpeedValue(2_500_000), 10);
            Assert.Equal("MB/s", Format.SpeedUnitFor(2_500_000));
        }

        [Fact]
        public void DataRate_IsNotAffectedByInternetSpeedMode()
        {
            Use(SpeedDisplayMode.Megabytes);
            Assert.Equal("1.0 MB/s", Format.DataRate(1_000_000));

            Use(SpeedDisplayMode.Kilobytes);
            Assert.Equal("1.0 MB/s", Format.DataRate(1_000_000));
        }

        [Fact]
        public void AlwaysMegabits_ConvertsBytesToBits()
        {
            Use(SpeedDisplayMode.Megabits);

            Assert.Equal("10.00 Mbps", Format.Speed(1_250_000, SpeedChannel.Download));
            Assert.Equal("80.00 Mbps", Format.Speed(10_000_000, SpeedChannel.Upload));
            Assert.Equal("10.00Mb", Format.CompactSpeed(1_250_000, SpeedChannel.Download));
        }

        [Fact]
        public void SpeedValueAndUnitSupportMegabits()
        {
            Use(SpeedDisplayMode.Megabits);

            Assert.Equal(10.0, Format.SpeedValue(1_250_000), 10);
            Assert.Equal("Mbps", Format.SpeedUnitFor(1_250_000));
        }
    }
}
