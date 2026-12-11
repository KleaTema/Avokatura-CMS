using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ash.SharedKernel.Ids;
using Ash.Tests.Integration.Infrastructure;
using MySql.Data.MySqlClient;
using Shouldly;

namespace Ash.Tests.Integration;

/// <summary>
/// Change request 11.12.2026, block 4 — the workload drill-down. A Durrës lawyer is the primary of a Tiranë case (moved,
/// or assigned by the Kryetar i Zyrës Qendrore): Durrës's Kryetar sees it only as "carried" in "Ngarkesa e avokatëve"
/// and in the summary (code, owning office, court, role) — the case page is 404. The number always equals the rows;
/// the bar itself (the office's own cases) still equals its list.
/// </summary>
public class CarriedWorkloadTests(MySqlFixture db) : IntegrationTest(db)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<object?> Scalar(string sql)
    {
        await using var connection = new MySqlConnection(Db.AppConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new MySqlCommand(sql, connection);
        var value = await command.ExecuteScalarAsync(Ct);
        return value is DBNull ? null : value;
    }

    private async Task<Guid> PublicIdOf(string table, long id) =>
        PublicId.FromBytes((byte[])(await Scalar($"SELECT public_id FROM {table} WHERE id = {id}"))!);

    private static async Task<JsonElement> Get(HttpClient client, string url)
    {
        var response = await client.GetAsync(url, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, $"{url}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task The_local_head_sees_the_carried_cases_as_a_number_and_a_summary_but_not_the_case()
    {
        await using var s = await CaseSeed.CreateAsync(Db.AppConnectionString);
        var drLawyer = s.User("drlawyer").Id;
        var (trCase, trCode) = await s.AddOfficeCaseAsync(s.OfficeTrId, "CARRIED", primaryUserId: drLawyer);
        var (closedCase, _) = await s.AddOfficeCaseAsync(s.OfficeTrId, "CARRIEDX", primaryUserId: drLawyer);
        await Scalar($"UPDATE cases SET lifecycle_status = 'CLOSED', closed_at = UTC_TIMESTAMP() WHERE id = {closedCase}");
        await s.AddOfficeCaseAsync(s.OfficeDrId, "OWN", primaryUserId: drLawyer);
        await using var factory = new AshApiFactory(Db);
        using var drHead = factory.CreateClient().AsUser(await s.DrHeadAsync());
        var lawyerPublic = await PublicIdOf("users", drLawyer);

        var workload = (await Get(drHead, "/api/dashboard")).GetProperty("widgets").EnumerateArray()
            .Single(w => w.GetProperty("code").GetString() == "officeWorkload");
        var bar = workload.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("label").GetString() == "Dr Lawyer");
        bar.GetProperty("value").GetInt64().ShouldBe(1); // the office's own case only — the bar equals its list
        bar.GetProperty("carried").GetInt64().ShouldBe(1); // the open Tiranë case, not the closed one
        bar.GetProperty("carriedLawyerId").GetGuid().ShouldBe(lawyerPublic);

        var rows = (await Get(drHead, $"/api/dashboard/workload/{lawyerPublic}/carried")).EnumerateArray().ToList();
        rows.Count.ShouldBe(1);
        rows[0].GetProperty("caseCode").GetString().ShouldBe(trCode);
        rows[0].GetProperty("officeName").GetString().ShouldBe((string)(await Scalar($"SELECT name FROM offices WHERE id = {s.OfficeTrId}"))!);
        rows[0].GetProperty("courtName").GetString().ShouldBe("Gjykata e Shkallës së Parë Tiranë");
        rows[0].GetProperty("role").GetString().ShouldBe("PRIMARY_LAWYER");
        rows[0].TryGetProperty("publicId", out _).ShouldBeFalse(); // a summary: nothing to open

        (await drHead.GetAsync($"/api/cases/{await PublicIdOf("cases", trCase)}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_summary_is_only_for_the_head_of_the_lawyers_office()
    {
        await using var s = await CaseSeed.CreateAsync(Db.AppConnectionString);
        await using var factory = new AshApiFactory(Db);
        var avokat1 = await PublicIdOf("users", s.User("avokat1").Id);
        var drLawyer = await PublicIdOf("users", s.User("drlawyer").Id);

        using var drHead = factory.CreateClient().AsUser(await s.DrHeadAsync());
        (await drHead.GetAsync($"/api/dashboard/workload/{avokat1}/carried", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using var lawyer = factory.CreateClient().AsUser("avokat1@ash.local");
        (await lawyer.GetAsync($"/api/dashboard/workload/{avokat1}/carried", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await drHead.GetAsync($"/api/dashboard/workload/{drLawyer}/carried", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
