using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ash.SharedKernel.Ids;
using Ash.Tests.Integration.Infrastructure;
using MySql.Data.MySqlClient;
using Shouldly;

namespace Ash.Tests.Integration;

/// <summary>
/// Client feedback 26.11.2026, item 7: a level closed with "Ankimuar" / "Rekursuar" and not continued yet stays CLOSED
/// in the data but is listed in the OPEN tab of every role that had it ("Ankimuar — në pritje të shkallës tjetër"),
/// and the Protokoll continues it from the row. "Formë e prerë", the archive or the continuation move it to
/// "Të mbyllura" (the continued one with "Vazhduar në …/N").
/// </summary>
public class AwaitingNextLevelTests(MySqlFixture db) : IntegrationTest(db)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Each role's open tab, the tab of the closed ones being "closed" for all of them.</summary>
    private static readonly (string User, string OpenTab)[] Roles =
    [
        ("protokoll@ash.local", "registered"),
        ("avokat1@ash.local", "mine"),
        ("avokat2@ash.local", "mine"),
        ("ndihmes@ash.local", "mine"),
        ("kryetar@ash.local", "office"),
        ("monitor@ash.local", "all"),
    ];

    private async Task Sql(string sql)
    {
        await using var connection = new MySqlConnection(Db.AppConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new MySqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private async Task<object?> Scalar(string sql)
    {
        await using var connection = new MySqlConnection(Db.AppConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new MySqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(Ct);
    }

    /// <summary>The seed's ACTIVE case closed with a decision: appealed / recursed / final as given.</summary>
    private Task CloseAsync(long caseId, bool appealed, bool recursed = false, bool final = false) => Sql($"""
        UPDATE cases SET lifecycle_status = 'CLOSED', closed_at = UTC_TIMESTAMP(3), next_hearing_at = NULL,
               closed_by = (SELECT id FROM users WHERE email = 'avokat1@ash.local')
         WHERE id = {caseId};
        INSERT INTO case_decisions (case_id, result_id, is_appealed, is_recursed, is_final, decision_date, recorded_by)
        SELECT {caseId}, (SELECT id FROM decision_results WHERE code = 'HUMBUR'), {(appealed ? 1 : 0)}, {(recursed ? 1 : 0)},
               {(final ? 1 : 0)}, CURDATE(), id FROM users WHERE email = 'avokat1@ash.local';
        """);

    private static async Task<JsonElement?> Row(HttpClient client, string tab, string code, string? status = null)
    {
        var response = await client.GetAsync($"/api/cases?tab={tab}&limit=100" + (status is null ? "" : $"&status={status}"), Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var items = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("items").EnumerateArray();
        return items.Where(i => i.GetProperty("caseCode").GetString() == code).Select(i => (JsonElement?)i).FirstOrDefault();
    }

    private async Task<string> CodeOf(long caseId) => (string)(await Scalar($"SELECT case_code FROM cases WHERE id = {caseId}"))!;

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Appealed_or_recursed_and_not_continued_is_in_the_open_tab_of_every_role_with_the_chip(bool appealed, bool recursed)
    {
        await using var seed = await CaseSeed.CreateAsync(Db.AppConnectionString);
        await CloseAsync(seed.ActiveCaseId, appealed, recursed);
        var code = await CodeOf(seed.ActiveCaseId);
        await using var factory = new AshApiFactory(Db);

        foreach (var (user, openTab) in Roles)
        {
            using var client = factory.CreateClient().AsUser(user);
            var row = (await Row(client, openTab, code)).ShouldNotBeNull($"{user}: {openTab}");
            row.GetProperty("status").GetString().ShouldBe("CLOSED"); // the level stays CLOSED in the data
            row.GetProperty("awaitingNextLevel").GetBoolean().ShouldBeTrue();
            (await Row(client, openTab, code, "AWAITING_NEXT")).ShouldNotBeNull($"{user}: the status filter");
            (await Row(client, openTab, code, "ACTIVE")).ShouldBeNull();
            (await Row(client, "closed", code)).ShouldBeNull($"{user}: not in Të mbyllura");
        }

        // the status filter offers the new placement (real values only)
        using var lawyer = factory.CreateClient().AsUser("avokat1@ash.local");
        var filters = await (await lawyer.GetAsync("/api/filters/cases?tab=mine", Ct)).Content.ReadAsStringAsync(Ct);
        filters.ShouldContain("AWAITING_NEXT");
        filters.ShouldContain("Ankimuar — në pritje të shkallës tjetër");
    }

    [Fact]
    public async Task Final_goes_to_Te_mbyllura()
    {
        await using var seed = await CaseSeed.CreateAsync(Db.AppConnectionString);
        await CloseAsync(seed.ActiveCaseId, appealed: false, final: true);
        var code = await CodeOf(seed.ActiveCaseId);
        await using var factory = new AshApiFactory(Db);

        foreach (var (user, openTab) in Roles)
        {
            using var client = factory.CreateClient().AsUser(user);
            (await Row(client, openTab, code)).ShouldBeNull($"{user}: {openTab}");
            var closed = (await Row(client, "closed", code)).ShouldNotBeNull($"{user}: closed");
            closed.GetProperty("awaitingNextLevel").GetBoolean().ShouldBeFalse();
        }
    }

    [Fact]
    public async Task Archived_goes_to_Te_mbyllura()
    {
        await using var seed = await CaseSeed.CreateAsync(Db.AppConnectionString);
        await CloseAsync(seed.ActiveCaseId, appealed: true);
        await Sql($"UPDATE dossiers SET archived_at = UTC_TIMESTAMP(3), archived_by = (SELECT id FROM users WHERE email = 'avokat1@ash.local') WHERE id = {seed.ActiveDossierId}");
        var code = await CodeOf(seed.ActiveCaseId);
        await using var factory = new AshApiFactory(Db);

        using var client = factory.CreateClient().AsUser("avokat1@ash.local");
        (await Row(client, "mine", code)).ShouldBeNull();
        (await Row(client, "closed", code)).ShouldNotBeNull().GetProperty("isArchived").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Continued_goes_to_Te_mbyllura_with_the_next_levels_code()
    {
        await using var seed = await CaseSeed.CreateAsync(Db.AppConnectionString);
        await CloseAsync(seed.ActiveCaseId, appealed: true);
        var code = await CodeOf(seed.ActiveCaseId);
        await using var factory = new AshApiFactory(Db);

        // the Protokoll continues it through the API (the next-level registration)
        using var protokoll = factory.CreateClient().AsUser("protokoll@ash.local");
        var publicId = PublicId.FromBytes((byte[])(await Scalar($"SELECT public_id FROM cases WHERE id = {seed.ActiveCaseId}"))!);
        var appeal = Convert.ToInt64(await Scalar("SELECT id FROM court_levels WHERE code = 'APPEAL'"));
        var court = Convert.ToInt64(await Scalar(
            $"SELECT id FROM courts WHERE court_level_id = {appeal} AND name = 'Gjykata e Apelit Tiranë'"));
        var judge = Convert.ToInt64(await Scalar($"SELECT MIN(id) FROM judges WHERE court_id = {court}"));
        var office = PublicId.FromBytes((byte[])(await Scalar($"SELECT public_id FROM offices WHERE id = {seed.OfficeTrId}"))!);
        var created = await protokoll.PostAsJsonAsync($"/api/cases/{publicId}/next-level", new
        {
            summonsNumber = "FL-A-1", actNumber = "A-1/2026", actDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-2),
            receivedDate = DateOnly.FromDateTime(DateTime.UtcNow), courtLevelCode = "APPEAL", courtId = court, judgeId = judge, officePublicId = office,
            firstHearing = new { at = DateTime.UtcNow.AddDays(10).ToString("yyyy-MM-ddTHH:mm:ssZ"), hearingTypeCode = "PERGATITORE" },
        }, Ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var nextCode = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("caseCode").GetString()!;

        using var lawyer = factory.CreateClient().AsUser("avokat1@ash.local");
        (await Row(lawyer, "mine", code)).ShouldBeNull();
        var closed = (await Row(lawyer, "closed", code)).ShouldNotBeNull();
        closed.GetProperty("awaitingNextLevel").GetBoolean().ShouldBeFalse();
        closed.GetProperty("continuedToCode").GetString().ShouldBe(nextCode);
        nextCode.ShouldEndWith("/2");
    }

    [Fact]
    public async Task The_Protokoll_continues_from_the_row()
    {
        await using var seed = await CaseSeed.CreateAsync(Db.AppConnectionString);
        await CloseAsync(seed.ActiveCaseId, appealed: true);
        var code = await CodeOf(seed.ActiveCaseId);
        await using var factory = new AshApiFactory(Db);

        using var protokoll = factory.CreateClient().AsUser("protokoll@ash.local");
        var row = (await Row(protokoll, "registered", code)).ShouldNotBeNull();
        row.GetProperty("awaitingNextLevel").GetBoolean().ShouldBeTrue();
        // the row's "Vazhdo në shkallën e radhës" opens the next-level form of this case: its preview answers
        var preview = await protokoll.GetAsync($"/api/cases/{row.GetProperty("publicId").GetGuid()}/next-level/preview", Ct);
        preview.StatusCode.ShouldBe(HttpStatusCode.OK, await preview.Content.ReadAsStringAsync(Ct));
        (await protokoll.GetFromJsonAsync<JsonElement>("/api/identity/me", Ct)).GetProperty("permissions")
            .EnumerateArray().Select(p => p.GetString()).ShouldContain("case.link_previous");
    }
}
