using System.Diagnostics;
using System.Globalization;
using PcMonitor.Infrastructure;
using PcMonitor.Models;

namespace PcMonitor.Services
{
    /// <summary>
    /// Single owner of GPU sampling. One background loop polls nvidia-smi and
    /// publishes an immutable snapshot; UI consumers only read <see cref="Latest"/>.
    /// Repeated failures back off exponentially, so a machine without nvidia-smi
    /// does not create a process every tick for the lifetime of the app.
    /// </summary>
    public sealed class GpuMonitoringService : IDisposable
    {
        public const int DefaultIntervalMs = 5000;
        public const int MinIntervalMs = 1000;
        private const int MaxBackoffMs = 60000;
        private const int ProcessTimeoutMs = 3000;

        private readonly object _gate = new object();
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();

        private Task? _loop;
        private CancellationTokenSource? _delay;
        private GpuSnapshot _latest = new GpuSnapshot();
        private int _intervalMs = DefaultIntervalMs;
        private int _failures;
        private bool _errorLogged;
        private bool _disposed;

        public GpuSnapshot Latest
        {
            get
            {
                lock (_gate)
                {
                    return _latest;
                }
            }
        }

        public void Start(int intervalMs)
        {
            lock (_gate)
            {
                if (_disposed || _loop != null)
                {
                    return;
                }

                _intervalMs = NormalizeInterval(intervalMs);
                _loop = Task.Run(() => LoopAsync(_stop.Token));
            }
        }

        public void SetInterval(int intervalMs)
        {
            int normalized = NormalizeInterval(intervalMs);
            lock (_gate)
            {
                if (_disposed || _intervalMs == normalized)
                {
                    return;
                }

                _intervalMs = normalized;
                // Wake the sleep so the next sample uses the new cadence promptly.
                _delay?.Cancel();
            }
        }

        private async Task LoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await PollCoreAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    LogOnce("GPU monitoring loop failed.", ex);
                }

                int delay;
                lock (_gate)
                {
                    int interval = _intervalMs;
                    if (_failures > 0)
                    {
                        int multiplier = 1 << Math.Min(4, _failures - 1);
                        delay = Math.Min(MaxBackoffMs, interval * multiplier);
                    }
                    else
                    {
                        delay = interval;
                    }
                }

                CancellationTokenSource wait;
                lock (_gate)
                {
                    if (_disposed || token.IsCancellationRequested)
                    {
                        break;
                    }
                    wait = CancellationTokenSource.CreateLinkedTokenSource(token);
                    _delay = wait;
                }

                try
                {
                    await Task.Delay(delay, wait.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    if (token.IsCancellationRequested)
                    {
                        break;
                    }
                }
                finally
                {
                    lock (_gate)
                    {
                        if (ReferenceEquals(_delay, wait))
                        {
                            _delay = null;
                        }
                    }
                    wait.Dispose();
                }
            }
        }

        private async Task PollCoreAsync(CancellationToken token)
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            Process? process = null;
            try
            {
                ProcessStartInfo info = new ProcessStartInfo
                {
                    FileName = "nvidia-smi",
                    Arguments = "--query-gpu=name,utilization.gpu,memory.used,memory.total,temperature.gpu,clocks.current.graphics --format=csv,noheader,nounits",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                process = new Process { StartInfo = info };
                if (!process.Start())
                {
                    throw new InvalidOperationException("nvidia-smi did not start.");
                }

                using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(ProcessTimeoutMs);

                Task<string> stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
                Task<string> stderr = process.StandardError.ReadToEndAsync(timeout.Token);
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                string output = await stdout.ConfigureAwait(false);
                _ = await stderr.ConfigureAwait(false);

                if (process.ExitCode != 0)
                {
                    throw new InvalidOperationException("nvidia-smi exited with code " + process.ExitCode + ".");
                }

                ParseAndPublish(output);
                MarkSuccess();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // Application is shutting down; keep the last snapshot.
            }
            catch (OperationCanceledException)
            {
                MarkFailure("GPU sampling timed out.");
            }
            catch (Exception ex)
            {
                MarkFailure("nvidia-smi is unavailable; GPU metrics will show as n/a.", ex);
            }
            finally
            {
                if (process != null)
                {
                    try
                    {
                        if (!process.HasExited)
                        {
                            process.Kill();
                        }
                    }
                    catch
                    {
                    }

                    // Process.Dispose does not close the redirected pipe readers.
                    // Without this, each poll leaves ~3 handles alive until the
                    // finalizer thread runs, producing avoidable handle churn.
                    try
                    {
                        process.StandardOutput.Dispose();
                    }
                    catch
                    {
                    }
                    try
                    {
                        process.StandardError.Dispose();
                    }
                    catch
                    {
                    }

                    process.Dispose();
                }
            }
        }

        private void ParseAndPublish(string output)
        {
            string? line = output
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(value => value.Trim())
                .FirstOrDefault(value => value.Length > 0);

            if (string.IsNullOrEmpty(line))
            {
                MarkFailure("nvidia-smi returned no GPU data.");
                return;
            }

            string[] parts = line.Split(',');
            if (parts.Length < 6)
            {
                MarkFailure("nvidia-smi returned an unexpected GPU data format.");
                return;
            }

            int offset = parts.Length - 5;
            string name = string.Join(",", parts.Take(offset)).Trim();
            double util = ParseDouble(parts[offset]);
            double used = ParseDouble(parts[offset + 1]);
            double total = ParseDouble(parts[offset + 2]);
            double temp = ParseDouble(parts[offset + 3]);
            double clock = ParseDouble(parts[offset + 4]);

            lock (_gate)
            {
                GpuSnapshot previous = _latest;
                _latest = new GpuSnapshot
                {
                    Available = true,
                    Name = string.IsNullOrWhiteSpace(name) ? previous.Name : name,
                    UtilizationPercent = Math.Clamp(util, 0, 100),
                    MemoryUsedMb = used,
                    MemoryTotalMb = total,
                    TemperatureC = temp,
                    ClockMhz = clock,
                    UpdatedAt = DateTime.Now
                };
            }
        }

        private void MarkSuccess()
        {
            lock (_gate)
            {
                _failures = 0;
                if (_errorLogged)
                {
                    _errorLogged = false;
                    Log.Info("GPU monitoring recovered.");
                }
            }
        }

        private void MarkFailure(string message, Exception? exception = null)
        {
            lock (_gate)
            {
                _failures = Math.Min(16, _failures + 1);
                _latest = new GpuSnapshot
                {
                    Available = false,
                    Name = _latest.Name,
                    UpdatedAt = DateTime.Now
                };
            }

            if (!_errorLogged)
            {
                _errorLogged = true;
                if (exception == null)
                {
                    Log.Info(message);
                }
                else
                {
                    Log.Error(message, exception);
                }
            }
        }

        private void LogOnce(string message, Exception exception)
        {
            lock (_gate)
            {
                if (_errorLogged)
                {
                    return;
                }
                _errorLogged = true;
            }
            Log.Error(message, exception);
        }

        private static int NormalizeInterval(int intervalMs)
        {
            return Math.Max(MinIntervalMs, intervalMs);
        }

        private static double ParseDouble(string text)
        {
            return double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
                ? value
                : 0;
        }

        public void Dispose()
        {
            Task? loop;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
                _delay?.Cancel();
                loop = _loop;
            }

            try
            {
                _stop.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            // The loop owns linked tokens created from this source; disposing it
            // only after the loop has finished avoids a shutdown race.
            if (loop == null)
            {
                _stop.Dispose();
            }
            else
            {
                loop.ContinueWith(
                    _ =>
                    {
                        try
                        {
                            _stop.Dispose();
                        }
                        catch
                        {
                        }
                    },
                    TaskScheduler.Default);
            }
        }
    }
}
