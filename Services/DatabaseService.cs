using Microsoft.Data.Sqlite;
using PcMonitor.Infrastructure;
using PcMonitor.Models;

namespace PcMonitor.Services
{
    /// <summary>
    /// SQLite persistence for long-term history. One connection, serialized behind a lock,
    /// WAL journal so short reads never block the sampling loop.
    /// </summary>
    public sealed class DatabaseService : IDisposable
    {
        private const int TrafficRetentionDays = 90;
        private const int HardwareRetentionDays = 120;

        private readonly object _gate = new object();
        private readonly SqliteConnection _connection;
        private bool _disposed;

        public DatabaseService()
        {
            string connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = AppPaths.DatabasePath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Shared
            }.ToString();

            _connection = new SqliteConnection(connectionString);
            _connection.Open();

            Execute("PRAGMA journal_mode=WAL;");
            Execute("PRAGMA synchronous=NORMAL;");
            Execute("PRAGMA temp_store=MEMORY;");
            Execute("PRAGMA busy_timeout=4000;");

            Execute(@"CREATE TABLE IF NOT EXISTS traffic(
                        ts INTEGER NOT NULL,
                        down INTEGER NOT NULL,
                        up INTEGER NOT NULL);");
            Execute("CREATE INDEX IF NOT EXISTS ix_traffic_ts ON traffic(ts);");

            Execute(@"CREATE TABLE IF NOT EXISTS process_traffic(
                        minute_ts INTEGER NOT NULL,
                        process_name TEXT NOT NULL,
                        display_name TEXT NOT NULL DEFAULT '',
                        down INTEGER NOT NULL,
                        up INTEGER NOT NULL,
                        PRIMARY KEY(minute_ts, process_name));");
            Execute("CREATE INDEX IF NOT EXISTS ix_process_traffic_time ON process_traffic(minute_ts);");
            Execute("CREATE INDEX IF NOT EXISTS ix_process_traffic_name ON process_traffic(process_name);");

            Execute(@"CREATE TABLE IF NOT EXISTS hardware_minute(
                        minute_ts INTEGER PRIMARY KEY,
                        cpu REAL NOT NULL,
                        ram REAL NOT NULL,
                        gpu REAL NOT NULL,
                        disk REAL NOT NULL,
                        down REAL NOT NULL,
                        up REAL NOT NULL);");

            Execute(@"CREATE TABLE IF NOT EXISTS daily_usage(
                        day TEXT PRIMARY KEY,
                        down INTEGER NOT NULL,
                        up INTEGER NOT NULL);");
        }

        private void Execute(string sql)
        {
            lock (_gate)
            {
                using SqliteCommand command = _connection.CreateCommand();
                command.CommandText = sql;
                command.ExecuteNonQuery();
            }
        }

        public void InsertTraffic(long timestamp, long down, long up)
        {
            if (down <= 0 && up <= 0)
            {
                return;
            }

            lock (_gate)
            {
                using SqliteCommand command = _connection.CreateCommand();
                command.CommandText = "INSERT INTO traffic(ts, down, up) VALUES($ts, $down, $up);";
                command.Parameters.AddWithValue("$ts", timestamp);
                command.Parameters.AddWithValue("$down", down);
                command.Parameters.AddWithValue("$up", up);
                command.ExecuteNonQuery();
            }
        }

        public void AddDailyUsage(DateTime day, long down, long up)
        {
            if (down <= 0 && up <= 0)
            {
                return;
            }

            lock (_gate)
            {
                using SqliteCommand command = _connection.CreateCommand();
                command.CommandText = @"INSERT INTO daily_usage(day, down, up) VALUES($day, $down, $up)
                                        ON CONFLICT(day) DO UPDATE SET
                                            down = down + excluded.down,
                                            up = up + excluded.up;";
                command.Parameters.AddWithValue("$day", day.ToString("yyyy-MM-dd"));
                command.Parameters.AddWithValue("$down", down);
                command.Parameters.AddWithValue("$up", up);
                command.ExecuteNonQuery();
            }
        }

        public void AddProcessTraffic(long minuteTimestamp, IReadOnlyList<ProcessTrafficDelta> deltas)
        {
            if (deltas.Count == 0)
            {
                return;
            }

            lock (_gate)
            {
                using SqliteTransaction transaction = _connection.BeginTransaction();
                using SqliteCommand command = _connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = @"INSERT INTO process_traffic(minute_ts, process_name, display_name, down, up)
                                        VALUES($ts, $name, $display, $down, $up)
                                        ON CONFLICT(minute_ts, process_name) DO UPDATE SET
                                            down = down + excluded.down,
                                            up = up + excluded.up;";

                SqliteParameter ts = command.Parameters.Add("$ts", SqliteType.Integer);
                SqliteParameter name = command.Parameters.Add("$name", SqliteType.Text);
                SqliteParameter display = command.Parameters.Add("$display", SqliteType.Text);
                SqliteParameter down = command.Parameters.Add("$down", SqliteType.Integer);
                SqliteParameter up = command.Parameters.Add("$up", SqliteType.Integer);
                ts.Value = minuteTimestamp;

                foreach (ProcessTrafficDelta delta in deltas)
                {
                    if (delta.DownBytes <= 0 && delta.UpBytes <= 0)
                    {
                        continue;
                    }
                    name.Value = delta.ProcessName;
                    display.Value = delta.DisplayName ?? delta.ProcessName;
                    down.Value = delta.DownBytes;
                    up.Value = delta.UpBytes;
                    command.ExecuteNonQuery();
                }

                transaction.Commit();
            }
        }

        public void AddHardwareMinute(long minuteTimestamp, double cpu, double ram, double gpu, double disk, double downBps, double upBps)
        {
            lock (_gate)
            {
                using SqliteCommand command = _connection.CreateCommand();
                command.CommandText = @"INSERT INTO hardware_minute(minute_ts, cpu, ram, gpu, disk, down, up)
                                        VALUES($ts, $cpu, $ram, $gpu, $disk, $down, $up)
                                        ON CONFLICT(minute_ts) DO UPDATE SET
                                            cpu = (cpu + excluded.cpu) / 2.0,
                                            ram = (ram + excluded.ram) / 2.0,
                                            gpu = (gpu + excluded.gpu) / 2.0,
                                            disk = (disk + excluded.disk) / 2.0,
                                            down = (down + excluded.down) / 2.0,
                                            up = (up + excluded.up) / 2.0;";
                command.Parameters.AddWithValue("$ts", minuteTimestamp);
                command.Parameters.AddWithValue("$cpu", cpu);
                command.Parameters.AddWithValue("$ram", ram);
                command.Parameters.AddWithValue("$gpu", gpu);
                command.Parameters.AddWithValue("$disk", disk);
                command.Parameters.AddWithValue("$down", downBps);
                command.Parameters.AddWithValue("$up", upBps);
                command.ExecuteNonQuery();
            }
        }

        public UsageTotals GetTotals()
        {
            List<(DateTime Day, long Down, long Up)> rows = new List<(DateTime, long, long)>();

            lock (_gate)
            {
                using SqliteCommand command = _connection.CreateCommand();
                command.CommandText = "SELECT day, down, up FROM daily_usage ORDER BY day;";
                using SqliteDataReader reader = command.ExecuteReader();
                while (reader.Read())
                {
                    if (DateTime.TryParse(reader.GetString(0), out DateTime day))
                    {
                        rows.Add((day.Date, reader.GetInt64(1), reader.GetInt64(2)));
                    }
                }
            }

            DateTime today = DateTime.Today;
            DateTime weekStart = today.AddDays(-6);
            DateTime monthStart = new DateTime(today.Year, today.Month, 1);

            UsageTotals totals = new UsageTotals();
            foreach ((DateTime day, long down, long up) in rows)
            {
                if (day == today)
                {
                    totals.TodayDown += down;
                    totals.TodayUp += up;
                }
                if (day >= weekStart)
                {
                    totals.WeekDown += down;
                    totals.WeekUp += up;
                }
                if (day >= monthStart)
                {
                    totals.MonthDown += down;
                    totals.MonthUp += up;
                }
                totals.AllDown += down;
                totals.AllUp += up;
            }

            return totals;
        }

        public List<ProcessTotal> GetProcessTotals(long sinceTimestamp, int limit = 500)
        {
            List<ProcessTotal> result = new List<ProcessTotal>();

            lock (_gate)
            {
                using SqliteCommand command = _connection.CreateCommand();
                command.CommandText = @"SELECT process_name, COALESCE(MAX(display_name), ''), SUM(down), SUM(up)
                                        FROM process_traffic
                                        WHERE minute_ts >= $since
                                        GROUP BY process_name
                                        ORDER BY SUM(down) + SUM(up) DESC
                                        LIMIT $limit;";
                command.Parameters.AddWithValue("$since", sinceTimestamp);
                command.Parameters.AddWithValue("$limit", limit);

                using SqliteDataReader reader = command.ExecuteReader();
                while (reader.Read())
                {
                    result.Add(new ProcessTotal
                    {
                        ProcessName = reader.GetString(0),
                        DisplayName = reader.IsDBNull(1) ? reader.GetString(0) : reader.GetString(1),
                        Down = reader.GetInt64(2),
                        Up = reader.GetInt64(3)
                    });
                }
            }

            return result;
        }

        public List<DailyUsage> GetProcessDailyUsage(string processName, int days)
        {
            List<DailyUsage> result = new List<DailyUsage>();
            DateTime from = DateTime.Today.AddDays(-(Math.Max(1, days) - 1));
            long since = new DateTimeOffset(from).ToUnixTimeSeconds();

            lock (_gate)
            {
                using SqliteCommand command = _connection.CreateCommand();
                command.CommandText = @"SELECT strftime('%Y-%m-%d', minute_ts, 'unixepoch', 'localtime') AS day,
                                               SUM(down), SUM(up)
                                        FROM process_traffic
                                        WHERE process_name = $name AND minute_ts >= $since
                                        GROUP BY day
                                        ORDER BY day;";
                command.Parameters.AddWithValue("$name", processName);
                command.Parameters.AddWithValue("$since", since);

                using SqliteDataReader reader = command.ExecuteReader();
                while (reader.Read())
                {
                    if (DateTime.TryParse(reader.GetString(0), out DateTime day))
                    {
                        result.Add(new DailyUsage
                        {
                            Date = day.Date,
                            Down = reader.GetInt64(1),
                            Up = reader.GetInt64(2)
                        });
                    }
                }
            }

            return result;
        }

        public List<DailyUsage> GetDailyUsage(int days)
        {
            List<DailyUsage> result = new List<DailyUsage>();
            DateTime from = DateTime.Today.AddDays(-(Math.Max(1, days) - 1));

            lock (_gate)
            {
                using SqliteCommand command = _connection.CreateCommand();
                command.CommandText = "SELECT day, down, up FROM daily_usage WHERE day >= $from ORDER BY day;";
                command.Parameters.AddWithValue("$from", from.ToString("yyyy-MM-dd"));

                using SqliteDataReader reader = command.ExecuteReader();
                while (reader.Read())
                {
                    if (DateTime.TryParse(reader.GetString(0), out DateTime day))
                    {
                        result.Add(new DailyUsage
                        {
                            Date = day.Date,
                            Down = reader.GetInt64(1),
                            Up = reader.GetInt64(2)
                        });
                    }
                }
            }

            return result;
        }

        public List<HistoryPoint> GetHardwareHistory(int minutes)
        {
            List<HistoryPoint> result = new List<HistoryPoint>();
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            long since = now - Math.Max(5, minutes) * 60L;

            lock (_gate)
            {
                using SqliteCommand command = _connection.CreateCommand();
                command.CommandText = @"SELECT minute_ts, cpu, ram, gpu, disk, down, up
                                        FROM hardware_minute
                                        WHERE minute_ts >= $since
                                        ORDER BY minute_ts;";
                command.Parameters.AddWithValue("$since", since);

                using SqliteDataReader reader = command.ExecuteReader();
                while (reader.Read())
                {
                    result.Add(new HistoryPoint
                    {
                        Timestamp = DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(0)).LocalDateTime,
                        Cpu = reader.GetDouble(1),
                        Ram = reader.GetDouble(2),
                        Gpu = reader.GetDouble(3),
                        Disk = reader.GetDouble(4),
                        DownBps = reader.GetDouble(5),
                        UpBps = reader.GetDouble(6)
                    });
                }
            }

            return result;
        }

        public void ResetAll()
        {
            lock (_gate)
            {
                using SqliteTransaction transaction = _connection.BeginTransaction();
                foreach (string table in new[] { "traffic", "process_traffic", "hardware_minute", "daily_usage" })
                {
                    using SqliteCommand command = _connection.CreateCommand();
                    command.Transaction = transaction;
                    command.CommandText = "DELETE FROM " + table + ";";
                    command.ExecuteNonQuery();
                }
                transaction.Commit();
            }
        }

        public void ResetProcessHistory()
        {
            Execute("DELETE FROM process_traffic;");
        }

        public void Prune()
        {
            long trafficCutoff = DateTimeOffset.UtcNow.AddDays(-TrafficRetentionDays).ToUnixTimeSeconds();
            long hardwareCutoff = DateTimeOffset.UtcNow.AddDays(-HardwareRetentionDays).ToUnixTimeSeconds();

            lock (_gate)
            {
                using SqliteCommand command = _connection.CreateCommand();
                command.CommandText = "DELETE FROM traffic WHERE ts < $traffic; DELETE FROM hardware_minute WHERE minute_ts < $hardware;";
                command.Parameters.AddWithValue("$traffic", trafficCutoff);
                command.Parameters.AddWithValue("$hardware", hardwareCutoff);
                command.ExecuteNonQuery();
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            lock (_gate)
            {
                _connection.Dispose();
            }
        }
    }
}
