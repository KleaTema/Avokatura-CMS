using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using MySql.Data.MySqlClient;
using Shouldly;

namespace Ash.Tests.Integration.Infrastructure;

/// <summary>
/// The perf tests' measuring rules (change request 11.12.2026): never one request — <see cref="Warmups"/> warm-up
/// requests, then <see cref="Runs"/> measured; p50 and p95 (nearest rank: with 10 runs p95 is the slowest). A threshold
/// applies to p95. Optionally the app's memory cache is emptied before every request (a COLD dashboard each time).
/// </summary>
public static class PerfProbe
{
    public const int Warmups = 3;
    public const int Runs = 10;

    public sealed record Timing(long P50, long P95, int? Total)
    {
        public override string ToString() =>
            $"p50 {P50,5} ms  p95 {P95,5} ms" + (Total is { } t ? $"  (total {t:N0})" : string.Empty);
    }

    public static long Percentile(IReadOnlyList<long> sorted, double p) =>
        sorted[Math.Clamp((int)Math.Ceiling(p * sorted.Count) - 1, 0, sorted.Count - 1)];

    /// <summary>Empties the app's IMemoryCache (dashboard widgets, resolved users stay re-resolvable).</summary>
    public static void ClearCache(IServiceProvider services)
    {
        if (services.GetRequiredService<IMemoryCache>() is MemoryCache memory)
        {
            memory.Compact(1.0);
        }
    }

    public static async Task<Timing> MeasureAsync(HttpClient client, string url, CancellationToken ct, Action? beforeEach = null)
    {
        for (var i = 0; i < Warmups; i++)
        {
            beforeEach?.Invoke();
            (await client.GetAsync(url, ct)).StatusCode.ShouldBe(HttpStatusCode.OK, url);
        }

        var times = new List<long>();
        int? total = null;
        for (var i = 0; i < Runs; i++)
        {
            beforeEach?.Invoke();
            var watch = Stopwatch.StartNew();
            var response = await client.GetAsync(url, ct);
            watch.Stop();
            response.StatusCode.ShouldBe(HttpStatusCode.OK, url);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            total = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("total", out var t) && t.ValueKind == JsonValueKind.Number
                ? t.GetInt32()
                : null;
            times.Add(watch.ElapsedMilliseconds);
        }

        times.Sort();
        return new Timing(Percentile(times, 0.50), Percentile(times, 0.95), total);
    }

    // ---------------------------------------------------------------- per-widget times (the handler's debug log)

    /// <summary>
    /// Collects "Dashboard widget {Code} in {Elapsed} ms." from DashboardHandler: a Serilog sink in DI (the API reads
    /// sinks from DI) — register with <see cref="AddWidgetLog"/> and start the factory with <see cref="WidgetLogSettings"/>
    /// (the handler logs it at Debug).
    /// </summary>
    public sealed class WidgetLog : Serilog.Core.ILogEventSink
    {
        public ConcurrentBag<(string Code, long Ms)> Entries { get; } = [];

        public void Emit(Serilog.Events.LogEvent logEvent)
        {
            if (logEvent.Properties.TryGetValue("Code", out var code) && logEvent.Properties.TryGetValue("Elapsed", out var elapsed)
                && logEvent.MessageTemplate.Text.StartsWith("Dashboard widget", StringComparison.Ordinal))
            {
                Entries.Add((code.ToString().Trim('"'), long.Parse(elapsed.ToString(), System.Globalization.CultureInfo.InvariantCulture)));
            }
        }
    }

    public static void AddWidgetLog(IServiceCollection services, WidgetLog log) =>
        services.AddSingleton<Serilog.Core.ILogEventSink>(log);

    /// <summary>The handler's Debug lines on (Serilog's per-namespace override).</summary>
    public static readonly IReadOnlyDictionary<string, string?> WidgetLogSettings = new Dictionary<string, string?>
    {
        ["Serilog__MinimumLevel__Override__Ash.Modules.Cases.Application.Dashboard"] = "Debug",
    };

    // ---------------------------------------------------------------- statements (MySQL slow log, long_query_time 0)

    public sealed record Statement(string Sql, double Ms, long RowsExamined);

    /// <summary>Every statement the action sends (slow log as a table, long_query_time = 0, fresh connections).</summary>
    public static async Task<List<Statement>> CaptureAsync(string rootConnectionString, Func<Task> action, CancellationToken ct)
    {
        await using var root = new MySqlConnection(rootConnectionString);
        await root.OpenAsync(ct);
        await ExecAsync(root, "SET GLOBAL log_output = 'TABLE'; SET GLOBAL long_query_time = 0; TRUNCATE TABLE mysql.slow_log; SET GLOBAL slow_query_log = 1;", ct);
        MySqlConnection.ClearAllPools(); // long_query_time is read when a connection opens
        try
        {
            await action();
        }
        finally
        {
            await ExecAsync(root, "SET GLOBAL slow_query_log = 0; SET GLOBAL long_query_time = 10;", ct);
            MySqlConnection.ClearAllPools();
        }

        var statements = new List<Statement>();
        await using var read = new MySqlCommand("""
            SELECT CONVERT(sql_text USING utf8mb4), TIME_TO_SEC(query_time) * 1000 + MICROSECOND(query_time) / 1000, rows_examined
              FROM mysql.slow_log WHERE db = 'ash_core' AND CONVERT(sql_text USING utf8mb4) LIKE 'SELECT%'
            """, root);
        await using var reader = await read.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            statements.Add(new Statement(reader.GetString(0), Convert.ToDouble(reader.GetValue(1)), Convert.ToInt64(reader.GetValue(2))));
        }

        return statements;
    }

    /// <summary>The EXPLAIN (traditional, one line per table) of a captured statement.</summary>
    public static async Task<List<string>> ExplainAsync(string rootConnectionString, string sql, CancellationToken ct)
    {
        await using var root = new MySqlConnection(rootConnectionString);
        await root.OpenAsync(ct);
        await root.ChangeDatabaseAsync("ash_core", ct);
        await using var explain = new MySqlCommand($"EXPLAIN {sql}", root);
        await using var reader = await explain.ExecuteReaderAsync(ct);
        var lines = new List<string>();
        string[] keep = ["id", "select_type", "table", "type", "key", "rows", "filtered", "Extra"];
        while (await reader.ReadAsync(ct))
        {
            lines.Add("    " + string.Join(" | ", keep.Select(k =>
            {
                var i = reader.GetOrdinal(k);
                return $"{k}={(reader.IsDBNull(i) ? "NULL" : reader.GetValue(i))}";
            })));
        }

        return lines;
    }

    private static async Task ExecAsync(MySqlConnection connection, string sql, CancellationToken ct)
    {
        await using var command = new MySqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(ct);
    }
}
