using Ash.SharedKernel.Time;
using Ash.Tests.Integration.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Ash.Tests.Integration;

/// <summary>
/// Task 046 acceptance with 50,000 cases — OPT-IN (category "Perf", explicit: never in the normal suite; seeding alone
/// takes a while). Run:
/// <c>dotnet test Tests/Ash.Tests.Integration --filter "Category=Perf" -- xUnit.Explicit=only</c>
/// </summary>
public class DashboardPerfTests(MySqlFixture db) : IntegrationTest(db)
{
    private sealed class FixedClock(DateTime now) : IClock
    {
        public DateTime UtcNow => now;
    }

    [Fact(Explicit = true, Timeout = 600_000)]
    [Trait("Category", "Perf")]
    public async Task Dashboard_answers_in_under_500_ms_for_kryetar_lawyer_and_monitor_with_50000_cases()
    {
        // 20 offices and hearings over a year, as a real installation spreads them (see DashboardSeed)
        var ids = await DashboardSeed.CreateAsync(Db.AppConnectionString, 50_000, DashboardTests.Now, offices: 20, spreadHearings: true);
        var factory = new AshApiFactory(Db, configureServices: services => services.AddSingleton<IClock>(new FixedClock(DashboardTests.Now)));
        await DashboardTiming.AssertFastAsync(factory, 50_000, TestContext.Current.TestOutputHelper, TestContext.Current.CancellationToken, ids.DrKryetarEmail);
    }

    /// <summary>The worst realistic case: the central office holds half of everything (25,000), one lawyer ~12,000.</summary>
    [Fact(Explicit = true, Timeout = 600_000)]
    [Trait("Category", "Perf")]
    public async Task Dashboard_answers_in_under_500_ms_with_50000_cases_concentrated_in_one_office()
    {
        var ids = await DashboardSeed.CreateAsync(Db.AppConnectionString, 50_000, DashboardTests.Now, offices: 2, spreadHearings: true);
        var factory = new AshApiFactory(Db, configureServices: services => services.AddSingleton<IClock>(new FixedClock(DashboardTests.Now)));
        await DashboardTiming.AssertFastAsync(factory, 50_000, TestContext.Current.TestOutputHelper, TestContext.Current.CancellationToken, ids.DrKryetarEmail);
    }

    /// <summary>
    /// The central head's dashboard per widget on the one-office seed (cold, 3 warm-ups + 10 runs; p50 / p95 per widget)
    /// and the statements of one cold load, slowest first, with the EXPLAIN of the slow ones. Reports only.
    /// </summary>
    [Fact(Explicit = true, Timeout = 900_000)]
    [Trait("Category", "Perf")]
    public async Task Dashboard_profile_of_the_central_head_per_widget_with_50000_cases_in_one_office()
    {
        var ct = TestContext.Current.CancellationToken;
        var output = TestContext.Current.TestOutputHelper;
        await DashboardSeed.CreateAsync(Db.AppConnectionString, 50_000, DashboardTests.Now, offices: 2, spreadHearings: true);
        var log = new PerfProbe.WidgetLog();
        await using var factory = new AshApiFactory(Db, configureServices: services =>
        {
            services.AddSingleton<IClock>(new FixedClock(DashboardTests.Now));
            PerfProbe.AddWidgetLog(services, log);
        }, environmentVariables: PerfProbe.WidgetLogSettings);
        using var central = factory.CreateClient().AsUser("kryetar@ash.local");

        var total = await PerfProbe.MeasureAsync(central, "/api/dashboard", ct, () =>
        {
            PerfProbe.ClearCache(factory.Services);
            log.Entries.Clear();
        });
        output?.WriteLine($"Central head, whole dashboard (cold): {total}");

        // per widget: the same 3 + 10 cold loads, each widget timed by the handler (its own scope and connection)
        var perWidget = new Dictionary<string, List<long>>();
        for (var i = 0; i < PerfProbe.Warmups + PerfProbe.Runs; i++)
        {
            PerfProbe.ClearCache(factory.Services);
            log.Entries.Clear();
            (await central.GetAsync("/api/dashboard", ct)).EnsureSuccessStatusCode();
            if (i < PerfProbe.Warmups)
            {
                continue;
            }

            foreach (var (code, ms) in log.Entries)
            {
                (perWidget.TryGetValue(code, out var list) ? list : perWidget[code] = []).Add(ms);
            }
        }

        output?.WriteLine("Per widget (cold; ms):");
        foreach (var (code, times) in perWidget.OrderByDescending(w => w.Value.Max()))
        {
            times.Sort();
            output?.WriteLine($"  {code,-26} p50 {PerfProbe.Percentile(times, 0.5),5}  p95 {PerfProbe.Percentile(times, 0.95),5}");
        }

        // the statements of one cold load, slowest first; EXPLAIN of those over 50 ms
        PerfProbe.ClearCache(factory.Services);
        var statements = await PerfProbe.CaptureAsync(Db.RootConnectionString, async () =>
            (await central.GetAsync("/api/dashboard", ct)).EnsureSuccessStatusCode(), ct);
        output?.WriteLine($"Statements of one cold load: {statements.Count}");
        foreach (var s in statements.OrderByDescending(s => s.Ms).Take(12))
        {
            output?.WriteLine($"  {s.Ms,8:F1} ms  rows examined {s.RowsExamined,8:N0}  {Flat(s.Sql, 160)}");
        }

        foreach (var s in statements.Where(s => s.Ms > 50).OrderByDescending(s => s.Ms))
        {
            output?.WriteLine($"EXPLAIN ({s.Ms:F1} ms):\n{s.Sql}");
            foreach (var line in await PerfProbe.ExplainAsync(Db.RootConnectionString, s.Sql, ct))
            {
                output?.WriteLine(line);
            }
        }
    }

    private static string Flat(string sql, int max)
    {
        var flat = string.Join(' ', sql.Split((char[])['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()));
        return flat.Length <= max ? flat : flat[..max] + "…";
    }
}
