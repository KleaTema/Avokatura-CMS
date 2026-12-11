using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ash.SharedKernel.Ids;
using Ash.Tests.Integration.Infrastructure;
using MySql.Data.MySqlClient;
using Shouldly;

namespace Ash.Tests.Integration;

/// <summary>
/// Change request 11.12.2026, block 2 — the assignment rule and the lock. The Kryetar i Zyrës Qendrore
/// (kryetar@ash.local, TR) assigns a TR lawyer to a DR case; the case stays DR's. The DR Kryetar then manages only the
/// DR lawyers of that case: no transfer, no revoking of the TR lawyer (403 assignment.central_only). The TR lawyer's
/// own "Ktheje çështjen" works and tells the one who assigned (and DR's Kryetar).
/// </summary>
public class CrossOfficeAssignmentTests(MySqlFixture db) : IntegrationTest(db)
{
    private const string CentralHead = "kryetar@ash.local";
    private const string Avokat1 = "avokat1@ash.local";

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

    private async Task<uint> RowVersion(long caseId) => Convert.ToUInt32(await Scalar($"SELECT row_version FROM cases WHERE id = {caseId}"));

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private static async Task<JsonElement> Page(HttpClient client, Guid c)
    {
        var response = await client.GetAsync($"/api/cases/{c}", Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await Json(response);
    }

    private static List<string> Strings(JsonElement page, string name) =>
        page.GetProperty(name).EnumerateArray().Select(x => x.GetString()!).ToList();

    private sealed record World(CaseSeed Seed, string DrHead, long CaseId, Guid Case);

    /// <summary>A REGISTERED DR case the central head assigns: avokat1 (TR) primary, optionally drlawyer (DR) secondary.</summary>
    private async Task<World> AssignedAsync(AshApiFactory factory, bool withDrSecondary)
    {
        var seed = await CaseSeed.CreateAsync(Db.AppConnectionString);
        var drHead = await seed.DrHeadAsync();
        if (withDrSecondary)
        {
            await seed.GrantRoleAsync("drlawyer", "SECONDARY_LAWYER");
        }

        var (caseId, _) = await seed.AddOfficeCaseAsync(seed.OfficeDrId, "XOFF");
        await Scalar($"UPDATE cases SET lifecycle_status = 'REGISTERED' WHERE id = {caseId}");
        var c = await PublicIdOf("cases", caseId);
        using var central = factory.CreateClient().AsUser(CentralHead);
        var response = await central.PostAsJsonAsync($"/api/cases/{c}/assignment", new
        {
            primaryUserPublicId = await PublicIdOf("users", seed.User("avokat1").Id),
            secondaryUserPublicId = withDrSecondary ? await PublicIdOf("users", seed.User("drlawyer").Id) : (Guid?)null,
            rowVersion = await RowVersion(caseId),
        }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return new World(seed, drHead, caseId, c);
    }

    [Fact]
    public async Task The_central_head_assigns_a_lawyer_of_another_office_and_the_case_keeps_its_office()
    {
        await using var factory = new AshApiFactory(Db);
        var w = await AssignedAsync(factory, withDrSecondary: false);
        await using var _ = w.Seed;

        Convert.ToInt64(await Scalar($"SELECT office_id FROM cases WHERE id = {w.CaseId}")).ShouldBe(w.Seed.OfficeDrId);
        using var lawyer = factory.CreateClient().AsUser(Avokat1);
        var page = await Page(lawyer, w.Case);
        Strings(page, "myRoles").ShouldContain("PRIMARY_LAWYER");
        Strings(page, "centrallyManagedRoles").ShouldBeEmpty();

        // the central head keeps every head action on it
        using var central = factory.CreateClient().AsUser(CentralHead);
        var centralPage = await Page(central, w.Case);
        Strings(centralPage, "permissions").ShouldContain("case.transfer");
        Strings(centralPage, "permissions").ShouldContain("assignment.revoke");
        Strings(centralPage, "centrallyManagedRoles").ShouldBeEmpty();
    }

    [Fact]
    public async Task The_local_head_cannot_transfer_or_revoke_the_lawyer_of_another_office()
    {
        await using var factory = new AshApiFactory(Db);
        var w = await AssignedAsync(factory, withDrSecondary: false);
        await using var _ = w.Seed;
        using var drHead = factory.CreateClient().AsUser(w.DrHead);

        var page = await Page(drHead, w.Case);
        Strings(page, "permissions").ShouldNotContain("case.transfer");
        Strings(page, "permissions").ShouldNotContain("assignment.revoke");
        Strings(page, "centrallyManagedRoles").ShouldBe(["PRIMARY_LAWYER"]);

        var rowVersion = await RowVersion(w.CaseId);
        (await drHead.PostAsJsonAsync($"/api/cases/{w.Case}/assignment/primary/revoke", new { reason = "Jo", rowVersion }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await drHead.PostAsJsonAsync($"/api/cases/{w.Case}/transfer",
                new { newPrimaryUserPublicId = await PublicIdOf("users", w.Seed.User("drlawyer").Id), rowVersion }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await RowVersion(w.CaseId)).ShouldBe(rowVersion);
    }

    [Fact]
    public async Task On_a_mixed_team_the_local_head_revokes_the_own_lawyer_only()
    {
        await using var factory = new AshApiFactory(Db);
        var w = await AssignedAsync(factory, withDrSecondary: true);
        await using var _ = w.Seed;
        using var drHead = factory.CreateClient().AsUser(w.DrHead);

        var page = await Page(drHead, w.Case);
        Strings(page, "permissions").ShouldContain("assignment.revoke");
        Strings(page, "permissions").ShouldNotContain("case.transfer");
        Strings(page, "centrallyManagedRoles").ShouldBe(["PRIMARY_LAWYER"]);

        var primary = await drHead.PostAsJsonAsync($"/api/cases/{w.Case}/assignment/primary/revoke",
            new { reason = "Jo", rowVersion = await RowVersion(w.CaseId) }, Ct);
        primary.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await Json(primary)).GetProperty("code").GetString().ShouldBe("assignment.central_only");

        (await drHead.PostAsJsonAsync($"/api/cases/{w.Case}/assignment/secondary/revoke",
                new { reason = "Ngarkesë", rowVersion = await RowVersion(w.CaseId) }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        // the central head revokes the TR lawyer
        using var central = factory.CreateClient().AsUser(CentralHead);
        (await central.PostAsJsonAsync($"/api/cases/{w.Case}/assignment/primary/revoke",
                new { reason = "Rishpërndarje", rowVersion = await RowVersion(w.CaseId) }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        Convert.ToInt64(await Scalar($"SELECT office_id FROM cases WHERE id = {w.CaseId}")).ShouldBe(w.Seed.OfficeDrId);
    }

    [Fact]
    public async Task The_external_lawyer_returns_the_case_and_the_assigner_and_the_owning_head_are_told()
    {
        await using var factory = new AshApiFactory(Db);
        var w = await AssignedAsync(factory, withDrSecondary: false);
        await using var _ = w.Seed;
        using var lawyer = factory.CreateClient().AsUser(Avokat1);

        (await lawyer.PostAsJsonAsync($"/api/cases/{w.Case}/assignment/return",
                new { reason = "Konflikt interesi", rowVersion = await RowVersion(w.CaseId) }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        async Task<long> Told(string email) => Convert.ToInt64(await Scalar($"""
            SELECT COUNT(*) FROM notifications n JOIN users u ON u.id = n.user_id
             WHERE u.email = '{email}' AND n.case_id = {w.CaseId} AND n.notification_type = 'ASSIGNMENT_RETURNED'
            """));
        (await Told(CentralHead)).ShouldBe(1L);
        (await Told(w.DrHead)).ShouldBe(1L);
        (await Told(Avokat1)).ShouldBe(0L);
        (await Scalar($"SELECT lifecycle_status FROM cases WHERE id = {w.CaseId}")).ShouldBe("REGISTERED");
    }
}
