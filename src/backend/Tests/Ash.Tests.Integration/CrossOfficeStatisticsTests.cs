using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ash.Tests.Integration.Infrastructure;
using MySql.Data.MySqlClient;
using Shouldly;

namespace Ash.Tests.Integration;

/// <summary>
/// Change request 11.12.2026, block 6 — statistics and reports across offices ("Zyra = zyra pronare e çështjes"):
/// <list type="bullet">
/// <item>a LOCAL Kryetar's reports and statistics are the cases OWNED by the own office, whatever the lawyer's office;</item>
/// <item>a lawyer filter gives that lawyer's numbers within that office only;</item>
/// <item>a lawyer's full numbers (every office): the lawyer and the Kryetar i Zyrës Qendrore;</item>
/// <item>every drill-down row is a case the reader can open, and the total equals the rows.</item>
/// </list>
/// Setup: DR case X with avokat1 (TR) as primary (a cross-office assignment), TR case Y with drlawyer (DR) as primary,
/// and the seed's TR case (avokat1 primary). kryetar@ is the central head; <see cref="CaseSeed.DrHeadAsync"/> the DR head.
/// </summary>
public class CrossOfficeStatisticsTests(MySqlFixture db) : IntegrationTest(db)
{
    private const string Builder = "/api/reports/builder";
    private const string Stats = "/api/reports/statistics";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static int Year => DateTime.UtcNow.Year;

    private sealed record Setup(CaseSeed Seed, string X, string Y, string TrActive, Guid Avokat1, Guid DrLawyer, Guid Dr, Guid Tr, string DrHead);

    private async Task<object?> Scalar(string sql)
    {
        await using var connection = new MySqlConnection(Db.AppConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new MySqlCommand(sql, connection);
        var value = await command.ExecuteScalarAsync(Ct);
        return value is DBNull ? null : value;
    }

    private async Task<Guid> PublicIdOf(string table, long id) =>
        Ash.SharedKernel.Ids.PublicId.FromBytes((byte[])(await Scalar($"SELECT public_id FROM {table} WHERE id = {id}"))!);

    private static string F(object filters) => Uri.EscapeDataString(JsonSerializer.Serialize(filters));

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task<List<(string Code, bool CanOpen)>> ReportRows(HttpClient client, object? filters = null)
    {
        var page = await Json(await client.GetAsync($"{Builder}/active?limit=100&filters={F(filters ?? new { })}", Ct));
        return page.GetProperty("page").GetProperty("items").EnumerateArray()
            .Select(i => (i.GetProperty("caseCode").GetString()!, i.GetProperty("canOpen").GetBoolean())).ToList();
    }

    /// <summary>The cases behind "total" (registered in the year): the codes, and every row's link; checks total = rows.</summary>
    private static async Task<List<(string Code, bool CanOpen)>> DrillTotal(HttpClient client, string query)
    {
        var page = await Json(await client.GetAsync($"{Stats}/cases?year={Year}&measure=total&limit=100{query}", Ct));
        var rows = page.GetProperty("items").EnumerateArray()
            .Select(i => (i.GetProperty("caseCode").GetString()!, i.GetProperty("canOpen").GetBoolean())).ToList();
        page.GetProperty("total").GetInt32().ShouldBe(rows.Count);
        return rows;
    }

    private async Task<Setup> SetupAsync()
    {
        var s = await CaseSeed.CreateAsync(Db.AppConnectionString);
        var (_, x) = await s.AddOfficeCaseAsync(s.OfficeDrId, "XDR", s.User("avokat1").Id);
        var (_, y) = await s.AddOfficeCaseAsync(s.OfficeTrId, "YTR", s.User("drlawyer").Id);
        var trActive = (string)(await Scalar($"SELECT case_code FROM cases WHERE id = {s.ActiveCaseId}"))!;
        return new Setup(s, x, y, trActive,
            await PublicIdOf("users", s.User("avokat1").Id), await PublicIdOf("users", s.User("drlawyer").Id),
            await PublicIdOf("offices", s.OfficeDrId), await PublicIdOf("offices", s.OfficeTrId), await s.DrHeadAsync());
    }

    [Fact]
    public async Task A_local_Kryetars_reports_are_the_cases_owned_by_the_office_whatever_the_lawyers_office()
    {
        var t = await SetupAsync();
        await using var seed = t.Seed;
        await using var factory = new AshApiFactory(Db);
        using var drHead = factory.CreateClient().AsUser(t.DrHead);

        var rows = await ReportRows(drHead);
        var codes = rows.Select(r => r.Code).ToList();
        codes.ShouldContain(t.X); // DR's case, a TR lawyer on it
        codes.ShouldNotContain(t.Y); // TR's case, DR's lawyer on it
        codes.ShouldNotContain(t.TrActive);
        rows.ShouldAllBe(r => r.CanOpen);

        // the lawyer filter: avokat1 (TR) within DR = X only; drlawyer (DR) within DR = nothing (Y is TR's)
        (await ReportRows(drHead, new { lawyer = t.Avokat1.ToString() })).Select(r => r.Code).ShouldBe([t.X]);
        (await ReportRows(drHead, new { lawyer = t.DrLawyer.ToString() })).Select(r => r.Code).ShouldNotContain(t.Y);

        // the central head: every office
        using var central = factory.CreateClient().AsUser("kryetar@ash.local");
        var all = (await ReportRows(central)).Select(r => r.Code).ToList();
        all.ShouldContain(t.X);
        all.ShouldContain(t.Y);
        all.ShouldContain(t.TrActive);
    }

    [Fact]
    public async Task A_local_Kryetars_statistics_are_the_own_office_and_every_drill_down_row_opens()
    {
        var t = await SetupAsync();
        await using var seed = t.Seed;
        await using var factory = new AshApiFactory(Db);
        using var drHead = factory.CreateClient().AsUser(t.DrHead);

        // another office → 403; the own office or none → the own office's cases
        (await drHead.GetAsync($"{Stats}?year={Year}&officeId={t.Tr}", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var own = await DrillTotal(drHead, string.Empty);
        own.Select(r => r.Code).ShouldContain(t.X);
        own.Select(r => r.Code).ShouldNotContain(t.Y);
        own.ShouldAllBe(r => r.CanOpen); // the count = the cases the reader opens from it

        // a lawyer of another office: their numbers within DR only
        (await DrillTotal(drHead, $"&lawyerId={t.Avokat1}")).Select(r => r.Code).ShouldBe([t.X]);
        (await DrillTotal(drHead, $"&lawyerId={t.DrLawyer}")).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_lawyers_full_numbers_are_for_the_lawyer_and_the_central_head()
    {
        var t = await SetupAsync();
        await using var seed = t.Seed;
        await using var factory = new AshApiFactory(Db);

        // avokat1 himself: both offices' cases (X in DR, the TR case)
        using var lawyer = factory.CreateClient().AsUser("avokat1@ash.local");
        var mine = (await DrillTotal(lawyer, string.Empty)).Select(r => r.Code).ToList();
        mine.ShouldContain(t.X);
        mine.ShouldContain(t.TrActive);

        // the central head, filtered by avokat1: the same full set
        using var central = factory.CreateClient().AsUser("kryetar@ash.local");
        var full = await DrillTotal(central, $"&lawyerId={t.Avokat1}");
        full.Select(r => r.Code).ShouldBe(mine, ignoreOrder: true);
        full.ShouldAllBe(r => r.CanOpen);
        (await central.GetAsync($"{Stats}?year={Year}&officeId={t.Dr}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        // the DR head, filtered by avokat1: only DR's part — never the TR case
        using var drHead = factory.CreateClient().AsUser(t.DrHead);
        (await DrillTotal(drHead, $"&lawyerId={t.Avokat1}")).Select(r => r.Code).ShouldNotContain(t.TrActive);
    }
}
