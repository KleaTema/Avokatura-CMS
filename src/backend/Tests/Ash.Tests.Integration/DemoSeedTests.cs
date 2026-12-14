using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ash.DemoSeed;
using Ash.Infrastructure.Jobs;
using Ash.SharedKernel.Time;
using Ash.Tests.Integration.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using MySql.Data.MySqlClient;
using Shouldly;

namespace Ash.Tests.Integration;

/// <summary>
/// The dev-only demo seed (src/backend/Tools/Ash.DemoSeed): on an empty database it makes the presentation's data
/// through the API only — the expected counts, a history on every case, every bell at 0, an audit chain that verifies;
/// and it refuses to run outside Development, off localhost or on a database that has cases.
/// </summary>
public class DemoSeedTests(MySqlFixture db, RustFsFixture rustfs) : IntegrationTest(db), IClassFixture<RustFsFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The reset between tests keeps users and their roles: the seed's grant of STATE_LAWYER to kryetar@ would leak into
    /// every later test (the Kryetar suddenly a lawyer in the pickers and the filters). Taken back here.
    /// </summary>
    public override async ValueTask DisposeAsync()
    {
        await using var connection = new MySqlConnection(Db.AppConnectionString);
        await connection.OpenAsync();
        await using var command = new MySqlCommand("""
            DELETE ur FROM user_roles ur
              JOIN users u ON u.id = ur.user_id
              JOIN roles r ON r.id = ur.role_id
             WHERE u.email = 'kryetar@ash.local' AND r.code = 'STATE_LAWYER'
            """, connection);
        await command.ExecuteNonQueryAsync();
        await base.DisposeAsync();
    }

    private async Task<long> Count(string sql)
    {
        await using var connection = new MySqlConnection(Db.RootConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new MySqlCommand($"SELECT COUNT(*) {sql}", connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync(Ct));
    }

    [Fact]
    public async Task On_an_empty_database_the_seed_makes_the_presentation_data_and_the_audit_chain_verifies()
    {
        (await Count("FROM ash_core.cases")).ShouldBe(0L);
        (await DemoSeedGuard.EmptyAsync(Db.AppConnectionString)).ShouldBeNull();

        var clock = new DemoClock();
        await using var factory = new AshApiFactory(Db, storage: rustfs.Options,
            configureServices: services => DemoSeedServices.Configure(services, clock));
        var result = await DemoSeedProgram.SeedAsync(factory, clock, TextWriter.Null);

        // 17 first registrations (10 TR, 7 DR) + the continued X/2
        result.Cases.Count.ShouldBe(18);
        (await Count("FROM ash_core.cases")).ShouldBe(18L);
        (await Count("FROM ash_core.cases c JOIN ash_core.offices o ON o.id = c.office_id WHERE o.code = 'TR'")).ShouldBe(11L);
        (await Count("FROM ash_core.cases c JOIN ash_core.offices o ON o.id = c.office_id WHERE o.code = 'DR'")).ShouldBe(7L);
        // change request 10.12.2026: the two Protokoll Vendor users, each in its LOCAL office; protokoll@ stays central
        foreach (var (email, office) in new[] { ("protokoll.vl@ash.local", "VL"), ("protokoll.dr@ash.local", "DR") })
        {
            (await Count($"""
                FROM ash_core.users u JOIN ash_core.offices o ON o.id = u.office_id
                  JOIN ash_core.user_roles ur ON ur.user_id = u.id JOIN ash_core.roles r ON r.id = ur.role_id
                 WHERE u.email = '{email}' AND o.code = '{office}' AND o.office_type = 'LOCAL' AND r.code = 'LOCAL_PROTOCOL'
                """)).ShouldBe(1L, email);
        }

        (await Count("""
            FROM ash_core.office_courts oc JOIN ash_core.offices o ON o.id = oc.office_id JOIN ash_core.courts c ON c.id = oc.court_id
             WHERE o.code = 'VL' AND c.name = 'Gjykata e Shkallës së Parë Vlorë' AND oc.is_active = 1 AND o.head_user_id IS NOT NULL
            """)).ShouldBe(1L);
        (await Count("""
            FROM ash_core.users u JOIN ash_core.user_roles ur ON ur.user_id = u.id JOIN ash_core.roles r ON r.id = ur.role_id
             WHERE u.email = 'protokoll@ash.local' AND r.code IN ('PROTOCOL', 'LOCAL_PROTOCOL')
            """)).ShouldBe(1L);
        (await Count("FROM ash_core.cases WHERE lifecycle_status = 'CLOSED'")).ShouldBe(3L);
        (await Count("FROM ash_core.cases WHERE lifecycle_status = 'REGISTERED'")).ShouldBe(2L);
        (await Count("FROM ash_core.dossiers WHERE archived_at IS NOT NULL")).ShouldBe(1L);
        (await Count("FROM ash_core.cases WHERE level_seq = 2")).ShouldBe(1L);
        (await Count("FROM ash_core.case_institutions WHERE link_mode = 'DELEGATED' AND ended_at IS NULL")).ShouldBe(1L);
        (await Count("FROM ash_core.case_assignments WHERE case_role = 'LEGAL_ASSISTANT' AND ended_at IS NULL")).ShouldBe(2L);
        (await Count("FROM ash_core.case_assignments WHERE case_role = 'INSTITUTION_JURIST' AND ended_at IS NULL")).ShouldBe(1L);
        (await Count("FROM ash_core.case_decisions")).ShouldBe(3L);
        (await Count("FROM ash_core.documents WHERE scan_status = 'CLEAN'")).ShouldBe(await Count("FROM ash_core.documents"));
        (await Count("FROM ash_core.documents WHERE content_type LIKE '%wordprocessingml%'")).ShouldBe(1L);

        // registrations spread over Aug–Nov 2026 on the controlled clock
        (await Count("FROM ash_core.cases WHERE registered_at < '2026-09-01'")).ShouldBeGreaterThan(0L);
        (await Count("FROM ash_core.dossiers WHERE opened_at < '2026-09-01'")).ShouldBeGreaterThan(0L); // a column default: SET TIMESTAMP
        (await Count("FROM ash_core.case_hearings WHERE DATE(created_at) = UTC_DATE()")).ShouldBe(0L); // upcoming ones: planned yesterday

        // every case has history; every bell starts at 0; no statistics year frozen
        (await Count("FROM ash_core.cases c WHERE NOT EXISTS (SELECT 1 FROM ash_core.case_history_events h WHERE h.case_id = c.id)")).ShouldBe(0L);
        (await Count("FROM ash_core.notifications")).ShouldBeGreaterThan(0L);
        (await Count("FROM ash_core.notifications WHERE read_at IS NULL")).ShouldBe(0L);
        (await Count("FROM ash_core.statistics_snapshot_cases")).ShouldBe(0L);

        // the prepared cases of the live demo
        var byLabel = result.Cases.ToDictionary(c => c.Label);
        byLabel["E"].Primary.ShouldBe("avokat1@ash.local");
        byLabel["F"].Primary.ShouldBe("avokat1@ash.local");
        byLabel["D"].Office.ShouldBe("DR");
        byLabel["X/2"].Code.ShouldEndWith("/2");
        DemoSeedTable.Render(result).ShouldContain(byLabel["DELEGATED"].Code);

        // change request 11.12.2026: XO — a Durrës case the central head gave to a Tiranë lawyer; kryetar.dr was told
        byLabel["XO"].Office.ShouldBe("DR");
        byLabel["XO"].Primary.ShouldBe("avokat2@ash.local");
        (await Count("""
            FROM ash_core.notifications n JOIN ash_core.users u ON u.id = n.user_id
             WHERE n.notification_type = 'CROSS_OFFICE_ASSIGNED' AND u.email = 'kryetar.dr@ash.local'
            """)).ShouldBe(1L);
        // avokat.mv moved Durrës → Tiranë and carries the two Durrës cases (the cases keep their office)
        (await Count("""
            FROM ash_core.case_assignments a JOIN ash_core.users u ON u.id = a.user_id JOIN ash_core.offices uo ON uo.id = u.office_id
              JOIN ash_core.cases c ON c.id = a.case_id JOIN ash_core.offices co ON co.id = c.office_id
             WHERE u.email = 'avokat.mv@ash.local' AND uo.code = 'TR' AND co.code = 'DR'
               AND a.case_role = 'PRIMARY_LAWYER' AND a.ended_at IS NULL
            """)).ShouldBe(2L);

        // the audit chain: the digests of every day, then verify = ok
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var runner = scope.ServiceProvider.GetRequiredService<JobRunner>();
            (await runner.RunAsync("audit-digest", result.FinishedUtc.AddDays(1), Ct)).ShouldBe(JobOutcome.Succeeded);
        }

        using var admin = factory.CreateClient().AsUser("admin@ash.local");
        var from = TiraneTime.DateOf(result.StartedUtc);
        var to = TiraneTime.DateOf(result.FinishedUtc);
        var verify = await admin.GetAsync($"/api/admin/audit/verify?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}", Ct);
        verify.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await verify.Content.ReadFromJsonAsync<JsonElement>(Ct);
        body.GetProperty("ok").GetBoolean().ShouldBeTrue(body.ToString());
    }

    [Fact]
    public async Task The_seed_refuses_outside_Development_off_localhost_and_on_a_database_with_cases()
    {
        foreach (var environment in new[] { "Production", "Staging", null })
        {
            var output = new StringWriter();
            (await DemoSeedProgram.RunAsync(environment, output)).ShouldBe(1);
            output.ToString().ShouldContain("ASPNETCORE_ENVIRONMENT=Development");
        }

        DemoSeedGuard.Connection("Server=db.ash.gov.al;Database=ash_core;User=x;Password=y").ShouldNotBeNull();
        DemoSeedGuard.Connection("Server=localhost;Database=ash_core;User=x;Password=y").ShouldBeNull();

        await using var seed = await CaseSeed.CreateAsync(Db.AppConnectionString);
        (await DemoSeedGuard.EmptyAsync(Db.AppConnectionString)).ShouldNotBeNull().ShouldContain(DemoSeedProgram.EmptyDatabaseHint);
    }
}
