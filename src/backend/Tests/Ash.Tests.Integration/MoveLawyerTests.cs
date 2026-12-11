using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ash.SharedKernel.Ids;
using Ash.Tests.Integration.Infrastructure;
using MySql.Data.MySqlClient;
using Shouldly;

namespace Ash.Tests.Integration;

/// <summary>
/// Change request 11.12.2026, block 3 — moving a lawyer to another office (admin "Ndrysho" → "Zyra"). The lawyer keeps
/// every assignment and the access that comes with it; the cases keep their office. From then on the old office's
/// Kryetar no longer manages that lawyer's assignments (the lock of block 2), the new office's Kryetar does not open
/// the carried cases (404), and the pickers follow the lawyer's new office.
/// </summary>
public class MoveLawyerTests(MySqlFixture db) : IntegrationTest(db)
{
    private const string CentralHead = "kryetar@ash.local";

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

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    /// <summary>The admin moves the user to the office (same name and e-mail).</summary>
    private async Task MoveAsync(AshApiFactory factory, long userId, long officeId)
    {
        var email = (string)(await Scalar($"SELECT email FROM users WHERE id = {userId}"))!;
        var first = (string)(await Scalar($"SELECT first_name FROM users WHERE id = {userId}"))!;
        var last = (string)(await Scalar($"SELECT last_name FROM users WHERE id = {userId}"))!;
        using var admin = factory.CreateClient().AsUser("admin@ash.local");
        var response = await admin.PutAsJsonAsync($"/api/identity/admin/users/{await PublicIdOf("users", userId)}", new
        {
            email, firstName = first, lastName = last, officeId = await PublicIdOf("offices", officeId), institutionId = (Guid?)null,
        }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task<long> CurrentAssignments(long userId) =>
        Convert.ToInt64(await Scalar($"SELECT COUNT(*) FROM case_assignments WHERE user_id = {userId} AND ended_at IS NULL"));

    [Fact]
    public async Task A_lawyer_moved_Durres_to_Tirane_keeps_the_assignment_and_access_and_Durres_head_loses_the_management()
    {
        await using var s = await CaseSeed.CreateAsync(Db.AppConnectionString);
        var drLawyerId = s.User("drlawyer").Id;
        var (caseId, code) = await s.AddOfficeCaseAsync(s.OfficeDrId, "MOVE", primaryUserId: drLawyerId);
        var (otherId, _) = await s.AddOfficeCaseAsync(s.OfficeDrId, "MOVE2");
        await Scalar($"UPDATE cases SET lifecycle_status = 'REGISTERED' WHERE id = {otherId}");
        var drHeadEmail = await s.DrHeadAsync();
        await using var factory = new AshApiFactory(Db);
        var before = await CurrentAssignments(drLawyerId);
        var c = await PublicIdOf("cases", caseId);

        await MoveAsync(factory, drLawyerId, s.OfficeTrId);

        // nothing ended, the case stays DR's
        (await CurrentAssignments(drLawyerId)).ShouldBe(before);
        Convert.ToInt64(await Scalar($"SELECT office_id FROM cases WHERE id = {caseId}")).ShouldBe(s.OfficeDrId);
        var drLawyerEmail = (string)(await Scalar($"SELECT email FROM users WHERE id = {drLawyerId}"))!;
        using var lawyer = factory.CreateClient().AsUser(drLawyerEmail);
        (await lawyer.GetAsync($"/api/cases/{c}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var mine = await Json(await lawyer.GetAsync("/api/cases?tab=mine&limit=100", Ct));
        mine.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("caseCode").GetString()).ShouldContain(code);

        // Durrës's Kryetar still sees the case (own office) but no longer manages that lawyer
        using var drHead = factory.CreateClient().AsUser(drHeadEmail);
        var page = await Json(await drHead.GetAsync($"/api/cases/{c}", Ct));
        page.GetProperty("centrallyManagedRoles").EnumerateArray().Select(r => r.GetString()).ShouldBe(["PRIMARY_LAWYER"]);
        page.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).ShouldNotContain("case.transfer");
        var lawyerPublic = await PublicIdOf("users", drLawyerId);
        (await Json(await drHead.GetAsync($"/api/cases/{await PublicIdOf("cases", otherId)}/assignable-lawyers", Ct)))
            .EnumerateArray().Select(l => l.GetProperty("publicId").GetGuid()).ShouldNotContain(lawyerPublic);

        // the central head manages it, and offers the lawyer under the new office
        using var central = factory.CreateClient().AsUser(CentralHead);
        var centralPage = await Json(await central.GetAsync($"/api/cases/{c}", Ct));
        centralPage.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).ShouldContain("case.transfer");
        var trName = (string)(await Scalar($"SELECT name FROM offices WHERE id = {s.OfficeTrId}"))!;
        (await Json(await central.GetAsync($"/api/cases/{await PublicIdOf("cases", otherId)}/assignable-lawyers", Ct)))
            .EnumerateArray().Single(l => l.GetProperty("publicId").GetGuid() == lawyerPublic)
            .GetProperty("officeName").GetString().ShouldBe(trName);
    }

    [Fact]
    public async Task A_lawyer_moved_Tirane_to_Durres_carries_the_cases_and_Durres_head_gets_404_on_them()
    {
        await using var s = await CaseSeed.CreateAsync(Db.AppConnectionString);
        var mover = await s.AddOfficeUserAsync("Mover", s.OfficeTrId, "STATE_LAWYER");
        var moverId = Convert.ToInt64(await Scalar($"SELECT id FROM users WHERE email = '{mover}'"));
        var (caseId, _) = await s.AddOfficeCaseAsync(s.OfficeTrId, "CARRY", primaryUserId: moverId);
        var drHeadEmail = await s.DrHeadAsync();
        await using var factory = new AshApiFactory(Db);
        var c = await PublicIdOf("cases", caseId);

        await MoveAsync(factory, moverId, s.OfficeDrId);

        (await CurrentAssignments(moverId)).ShouldBe(1L);
        Convert.ToInt64(await Scalar($"SELECT office_id FROM cases WHERE id = {caseId}")).ShouldBe(s.OfficeTrId);
        using var lawyer = factory.CreateClient().AsUser(mover);
        (await lawyer.GetAsync($"/api/cases/{c}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        using var drHead = factory.CreateClient().AsUser(drHeadEmail);
        (await drHead.GetAsync($"/api/cases/{c}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
