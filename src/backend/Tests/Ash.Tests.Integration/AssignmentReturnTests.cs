using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ash.SharedKernel.Ids;
using Ash.Tests.Integration.Infrastructure;
using MySql.Data.MySqlClient;
using Shouldly;

namespace Ash.Tests.Integration;

/// <summary>
/// Client feedback 26.11.2026, item 1 — undo / return an assignment, with a reason, at every step:
/// a) the office Kryetar returns a REGISTERED case to the Protokoll, who corrects the office (the new Kryetar is told);
/// b) / c) the Kryetar revokes the primary / the secondary, the lawyer returns it;
/// d) the primary removes the assistant (reason required), the assistant returns it;
/// e) the primary cancels the delegation (reason required), "Institucioni me delegim" returns it.
/// Each: the allowed actor, the forbidden ones, the notifications (never to oneself), the list placement afterwards.
/// </summary>
public class AssignmentReturnTests(MySqlFixture db) : IntegrationTest(db)
{
    private const string Kryetar = "kryetar@ash.local";
    private const string Primary = "avokat1@ash.local";
    private const string Secondary = "avokat2@ash.local";
    private const string Assistant = "ndihmes@ash.local";
    private const string Protokoll = "protokoll@ash.local";
    private const string Monitor = "monitor@ash.local";
    private const string Delegate = "delegim@ash.local";
    private const string InstitutionUser = "institucion@ash.local";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<object?> Scalar(string sql)
    {
        await using var connection = new MySqlConnection(Db.AppConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new MySqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(Ct);
    }

    private async Task<Guid> PublicIdOf(string table, long id) =>
        PublicId.FromBytes((byte[])(await Scalar($"SELECT public_id FROM {table} WHERE id = {id}"))!);

    private async Task<uint> RowVersion(long caseId) => Convert.ToUInt32(await Scalar($"SELECT row_version FROM cases WHERE id = {caseId}"));

    private async Task<string> Status(long caseId) => (string)(await Scalar($"SELECT lifecycle_status FROM cases WHERE id = {caseId}"))!;

    /// <summary>The notifications of one type a user got about the case whose body contains the text.</summary>
    private async Task<long> Notified(string email, long caseId, string type, string contains = "") =>
        Convert.ToInt64(await Scalar($"""
            SELECT COUNT(*) FROM notifications n JOIN users u ON u.id = n.user_id
             WHERE u.email = '{email}' AND n.case_id = {caseId} AND n.notification_type = '{type}'
               AND n.body LIKE '%{contains}%'
            """));

    private async Task<HttpResponseMessage> Post(AshApiFactory factory, string user, string path, object body)
    {
        using var client = factory.CreateClient().AsUser(user);
        return await client.PostAsJsonAsync(path, body, Ct);
    }

    private async Task<HttpResponseMessage> Undo(AshApiFactory factory, string user, Guid caseId, long caseRowId, string action,
        string reason = "Ngarkesë e madhe pune") =>
        await Post(factory, user, $"/api/cases/{caseId}/{action}", new { reason, rowVersion = await RowVersion(caseRowId) });

    private static async Task<List<string>> Codes(AshApiFactory factory, string user, string tab)
    {
        using var client = factory.CreateClient().AsUser(user);
        var body = await client.GetFromJsonAsync<JsonElement>($"/api/cases?tab={tab}&limit=100", Ct);
        return body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("caseCode").GetString()!).ToList();
    }

    private static async Task<List<string>> Permissions(AshApiFactory factory, string user, Guid caseId)
    {
        using var client = factory.CreateClient().AsUser(user);
        var response = await client.GetAsync($"/api/cases/{caseId}", Ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return [];
        }

        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("permissions").EnumerateArray()
            .Select(p => p.GetString()!).ToList();
    }

    private async Task<string> CodeOf(long caseId) => (string)(await Scalar($"SELECT case_code FROM cases WHERE id = {caseId}"))!;

    private async Task<(string Reason, string? Note)> Ended(long caseId, string email, string role) =>
        await Scalar($"""
            SELECT CONCAT(a.end_reason, '|', IFNULL(a.end_note, '')) FROM case_assignments a JOIN users u ON u.id = a.user_id
             WHERE a.case_id = {caseId} AND u.email = '{email}' AND a.case_role = '{role}' AND a.ended_at IS NOT NULL
             ORDER BY a.id DESC LIMIT 1
            """) is string s ? (s.Split('|')[0], s.Split('|')[1]) : (string.Empty, null);

    // ---------------------------------------------------------------- shared rules

    [Fact]
    public async Task The_reason_is_required_and_a_stale_row_version_or_a_closed_level_is_409()
    {
        await using var seed = await CaseSeed.CreateAsync(Db.AppConnectionString);
        var id = await PublicIdOf("cases", seed.ActiveCaseId);
        await using var factory = new AshApiFactory(Db);

        foreach (var reason in new[] { "", "   ", new string('a', 501) })
        {
            var response = await Undo(factory, Kryetar, id, seed.ActiveCaseId, "assignment/primary/revoke", reason);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await response.Content.ReadAsStringAsync(Ct)).ShouldContain("\"reason\"");
        }

        var stale = await Post(factory, Kryetar, $"/api/cases/{id}/assignment/primary/revoke",
            new { reason = "Gabim", rowVersion = await RowVersion(seed.ActiveCaseId) + 1 });
        stale.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        await Scalar($"UPDATE cases SET lifecycle_status = 'CLOSED', closed_at = UTC_TIMESTAMP(3) WHERE id = {seed.ActiveCaseId}");
        (await Undo(factory, Kryetar, id, seed.ActiveCaseId, "assignment/primary/revoke")).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await Undo(factory, Primary, id, seed.ActiveCaseId, "assignment/return")).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await Permissions(factory, Primary, id)).ShouldNotContain("assignment.return");
        (await Permissions(factory, Kryetar, id)).ShouldNotContain("assignment.revoke");
    }

    // ---------------------------------------------------------------- a) office routing

    [Fact]
    public async Task A_the_Kryetar_returns_the_case_to_the_Protokoll_who_corrects_the_office_and_the_new_Kryetar_is_told()
    {
        await using var seed = await CaseSeed.CreateAsync(Db.AppConnectionString);
        var caseRow = seed.RegisteredCaseId;
        var id = await PublicIdOf("cases", caseRow);
        var code = await CodeOf(caseRow);
        var drHead = await seed.AddOfficeUserAsync("DrHead", seed.OfficeDrId, "OFFICE_HEAD");
        await Scalar($"UPDATE offices SET head_user_id = (SELECT id FROM users WHERE email = '{drHead}') WHERE id = {seed.OfficeDrId}");
        await using var factory = new AshApiFactory(Db);

        (await Permissions(factory, Kryetar, id)).ShouldContain("case.return_to_registry");
        foreach (var other in new[] { Protokoll, Monitor })
        {
            (await Undo(factory, other, id, caseRow, "return-to-registry")).StatusCode.ShouldBe(HttpStatusCode.Forbidden, other);
        }

        (await Undo(factory, Primary, id, caseRow, "return-to-registry")).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var returned = await Undo(factory, Kryetar, id, caseRow, "return-to-registry", "Gjykata i përket zyrës së Durrësit");
        returned.StatusCode.ShouldBe(HttpStatusCode.OK, await returned.Content.ReadAsStringAsync(Ct));
        (await Notified(Protokoll, caseRow, "ASSIGNMENT_RETURNED", "Gjykata i përket zyrës së Durrësit")).ShouldBe(1L);
        (await Notified(Kryetar, caseRow, "ASSIGNMENT_RETURNED")).ShouldBe(0L); // never oneself
        (await Scalar($"SELECT COUNT(*) FROM case_history_events WHERE case_id = {caseRow} AND event_type = 'RETURNED_TO_REGISTRY'"))
            .ShouldBe(1L);

        // placement: out of the Kryetar's "Pa avokat" (nobody assigns it meanwhile); the Protokoll sees it with the reason
        (await Codes(factory, Kryetar, "unassigned")).ShouldNotContain(code);
        (await Permissions(factory, Kryetar, id)).ShouldNotContain("case.assign_lawyer");
        (await Codes(factory, Protokoll, "registered")).ShouldContain(code);
        using (var protokoll = factory.CreateClient().AsUser(Protokoll))
        {
            var page = await protokoll.GetFromJsonAsync<JsonElement>($"/api/cases/{id}", Ct);
            page.GetProperty("returnedToRegistry").GetProperty("reason").GetString().ShouldBe("Gjykata i përket zyrës së Durrësit");
            page.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).ShouldContain("case.change_office");
        }

        // the Protokoll corrects the office: only it, only to another active office with a Kryetar
        var dr = await PublicIdOf("offices", seed.OfficeDrId);
        var tr = await PublicIdOf("offices", seed.OfficeTrId);
        (await Post(factory, Kryetar, $"/api/cases/{id}/office", new { officePublicId = dr, rowVersion = await RowVersion(caseRow) }))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await Post(factory, Protokoll, $"/api/cases/{id}/office", new { officePublicId = tr, rowVersion = await RowVersion(caseRow) }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var moved = await Post(factory, Protokoll, $"/api/cases/{id}/office", new { officePublicId = dr, rowVersion = await RowVersion(caseRow) });
        moved.StatusCode.ShouldBe(HttpStatusCode.OK, await moved.Content.ReadAsStringAsync(Ct));

        Convert.ToInt64(await Scalar($"SELECT office_id FROM cases WHERE id = {caseRow}")).ShouldBe(seed.OfficeDrId);
        (await Scalar($"SELECT returned_to_registry_at FROM cases WHERE id = {caseRow}")).ShouldBe(DBNull.Value);
        (await Notified(drHead, caseRow, "CASE_REGISTERED")).ShouldBe(1L);
        (await Codes(factory, drHead, "unassigned")).ShouldContain(code);
        (await Codes(factory, Kryetar, "office")).ShouldNotContain(code);
        (await Scalar($"SELECT COUNT(*) FROM case_history_events WHERE case_id = {caseRow} AND event_type = 'OFFICE_CHANGED'"))
            .ShouldBe(1L);
    }

    // ---------------------------------------------------------------- b) the primary

    [Fact]
    public async Task B_the_Kryetar_revokes_the_primary_the_case_is_without_a_lawyer_and_the_team_stays_until_a_new_primary()
    {
        await using var seed = await CaseSeed.CreateAsync(Db.AppConnectionString);
        var caseRow = seed.ActiveCaseId;
        var id = await PublicIdOf("cases", caseRow);
        var code = await CodeOf(caseRow);
        await using var factory = new AshApiFactory(Db);

        (await Undo(factory, Secondary, id, caseRow, "assignment/primary/revoke")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await Undo(factory, Monitor, id, caseRow, "assignment/primary/revoke")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await Undo(factory, Primary, id, caseRow, "assignment/primary/revoke")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var revoked = await Undo(factory, Kryetar, id, caseRow, "assignment/primary/revoke", "Konflikt interesi");
        revoked.StatusCode.ShouldBe(HttpStatusCode.OK, await revoked.Content.ReadAsStringAsync(Ct));
        (await Status(caseRow)).ShouldBe("REGISTERED");
        (await Ended(caseRow, Primary, "PRIMARY_LAWYER")).ShouldBe(("REVOKED", "Konflikt interesi"));
        (await Notified(Primary, caseRow, "ASSIGNMENT_REVOKED", "Kryetari anuloi caktimin tuaj")).ShouldBe(1L);
        (await Notified(Primary, caseRow, "ASSIGNMENT_REVOKED", "Konflikt interesi")).ShouldBe(1L);
        (await Notified(Kryetar, caseRow, "ASSIGNMENT_REVOKED")).ShouldBe(0L);
        (await Scalar($"SELECT COUNT(*) FROM case_history_events WHERE case_id = {caseRow} AND event_type = 'ASSIGNMENT_REVOKED'"))
            .ShouldBe(1L);

        // "Pa avokat"; the secondary and the assistant stay
        (await Codes(factory, Kryetar, "unassigned")).ShouldContain(code);
        (await Codes(factory, Primary, "mine")).ShouldNotContain(code);
        (await Codes(factory, Secondary, "mine")).ShouldContain(code);
        (await Codes(factory, Assistant, "mine")).ShouldContain(code);

        // a new primary: the secondary is kept (none, or the same one, in the request)
        var avokat1 = await PublicIdOf("users", seed.User("avokat1").Id);
        var assigned = await Post(factory, Kryetar, $"/api/cases/{id}/assignment",
            new { primaryUserPublicId = avokat1, rowVersion = await RowVersion(caseRow) });
        assigned.StatusCode.ShouldBe(HttpStatusCode.OK, await assigned.Content.ReadAsStringAsync(Ct));
        (await Status(caseRow)).ShouldBe("ACTIVE");
        (await Scalar($"SELECT COUNT(*) FROM case_assignments WHERE case_id = {caseRow} AND ended_at IS NULL AND case_role = 'SECONDARY_LAWYER'"))
            .ShouldBe(1L);
    }

    [Fact]
    public async Task B_the_primary_returns_the_case_and_the_assigner_and_the_Kryetar_are_told()
    {
        await using var seed = await CaseSeed.CreateAsync(Db.AppConnectionString);
        var caseRow = seed.ActiveCaseId;
        var id = await PublicIdOf("cases", caseRow);
        var code = await CodeOf(caseRow);
        await using var factory = new AshApiFactory(Db);

        (await Permissions(factory, Primary, id)).ShouldContain("assignment.return");
        (await Permissions(factory, Monitor, id)).ShouldNotContain("assignment.return");
        (await Undo(factory, Monitor, id, caseRow, "assignment/return")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var returned = await Undo(factory, Primary, id, caseRow, "assignment/return", "Jam në pushim mjekësor");
        returned.StatusCode.ShouldBe(HttpStatusCode.OK, await returned.Content.ReadAsStringAsync(Ct));
        (await Status(caseRow)).ShouldBe("REGISTERED");
        (await Ended(caseRow, Primary, "PRIMARY_LAWYER")).ShouldBe(("RETURNED", "Jam në pushim mjekësor"));
        // the assigner IS the office's Kryetar here: one notification, "{emri} e ktheu çështjen {kodi}: {arsye}"
        (await Notified(Kryetar, caseRow, "ASSIGNMENT_RETURNED", "e ktheu çështjen")).ShouldBe(1L);
        (await Notified(Kryetar, caseRow, "ASSIGNMENT_RETURNED", "Jam në pushim mjekësor")).ShouldBe(1L);
        (await Notified(Primary, caseRow, "ASSIGNMENT_RETURNED")).ShouldBe(0L);
        (await Codes(factory, Kryetar, "unassigned")).ShouldContain(code);
        (await Codes(factory, Primary, "mine")).ShouldNotContain(code);
    }

    // ---------------------------------------------------------------- c) the secondary

    [Fact]
    public async Task C_the_secondary_is_revoked_or_returned_and_the_case_keeps_its_primary()
    {
        await using var seed = await CaseSeed.CreateAsync(Db.AppConnectionString);
        var caseRow = seed.ActiveCaseId;
        var id = await PublicIdOf("cases", caseRow);
        var code = await CodeOf(caseRow);
        await using var factory = new AshApiFactory(Db);

        (await Undo(factory, Primary, id, caseRow, "assignment/secondary/revoke")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var revoked = await Undo(factory, Kryetar, id, caseRow, "assignment/secondary/revoke", "Riorganizim");
        revoked.StatusCode.ShouldBe(HttpStatusCode.OK, await revoked.Content.ReadAsStringAsync(Ct));
        (await Status(caseRow)).ShouldBe("ACTIVE");
        (await Ended(caseRow, Secondary, "SECONDARY_LAWYER")).ShouldBe(("REVOKED", "Riorganizim"));
        (await Notified(Secondary, caseRow, "ASSIGNMENT_REVOKED", "Riorganizim")).ShouldBe(1L);
        (await Codes(factory, Secondary, "mine")).ShouldNotContain(code);
        (await Codes(factory, Primary, "mine")).ShouldContain(code);
        // nothing left to revoke in that slot
        (await Undo(factory, Kryetar, id, caseRow, "assignment/secondary/revoke")).StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task C_the_secondary_returns_the_case()
    {
        await using var seed = await CaseSeed.CreateAsync(Db.AppConnectionString);
        var caseRow = seed.ActiveCaseId;
        var id = await PublicIdOf("cases", caseRow);
        await using var factory = new AshApiFactory(Db);

        var returned = await Undo(factory, Secondary, id, caseRow, "assignment/return", "Nuk kam kohë");
        returned.StatusCode.ShouldBe(HttpStatusCode.OK, await returned.Content.ReadAsStringAsync(Ct));
        (await Status(caseRow)).ShouldBe("ACTIVE");
        (await Ended(caseRow, Secondary, "SECONDARY_LAWYER")).ShouldBe(("RETURNED", "Nuk kam kohë"));
        (await Notified(Kryetar, caseRow, "ASSIGNMENT_RETURNED", "Nuk kam kohë")).ShouldBe(1L);
        (await Notified(Secondary, caseRow, "ASSIGNMENT_RETURNED")).ShouldBe(0L);
    }

    // ---------------------------------------------------------------- d) the assistant

    [Fact]
    public async Task D_the_primary_removes_the_assistant_with_a_reason_and_the_assistant_can_return_it()
    {
        await using var seed = await CaseSeed.CreateAsync(Db.AppConnectionString);
        var caseRow = seed.ActiveCaseId;
        var id = await PublicIdOf("cases", caseRow);
        var code = await CodeOf(caseRow);
        var ndihmes = await PublicIdOf("users", seed.User("ndihmes").Id);
        await using var factory = new AshApiFactory(Db);
        using var primary = factory.CreateClient().AsUser(Primary);

        // the reason is now required for the removal
        (await primary.DeleteAsync($"/api/cases/{id}/assistants/{ndihmes}?rowVersion={await RowVersion(caseRow)}", Ct))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using (var secondary = factory.CreateClient().AsUser(Secondary))
        {
            (await secondary.DeleteAsync($"/api/cases/{id}/assistants/{ndihmes}?rowVersion={await RowVersion(caseRow)}&reason=x", Ct))
                .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        // the assistant returns it
        var returned = await Undo(factory, Assistant, id, caseRow, "assignment/return", "Kalova në një zyrë tjetër");
        returned.StatusCode.ShouldBe(HttpStatusCode.OK, await returned.Content.ReadAsStringAsync(Ct));
        (await Ended(caseRow, Assistant, "LEGAL_ASSISTANT")).ShouldBe(("RETURNED", "Kalova në një zyrë tjetër"));
        (await Notified(Kryetar, caseRow, "ASSIGNMENT_RETURNED", "Kalova në një zyrë tjetër")).ShouldBe(1L); // the seed's assigner
        (await Codes(factory, Assistant, "mine")).ShouldNotContain(code);

        // added again by the primary, then removed with a reason (REVOKED)
        var added = await primary.PostAsJsonAsync($"/api/cases/{id}/assistants", new { userPublicId = ndihmes, rowVersion = await RowVersion(caseRow) }, Ct);
        added.StatusCode.ShouldBe(HttpStatusCode.OK, await added.Content.ReadAsStringAsync(Ct));
        var removed = await primary.DeleteAsync(
            $"/api/cases/{id}/assistants/{ndihmes}?rowVersion={await RowVersion(caseRow)}&reason={Uri.EscapeDataString("Mbyllet faza e provave")}", Ct);
        removed.StatusCode.ShouldBe(HttpStatusCode.OK, await removed.Content.ReadAsStringAsync(Ct));
        (await Ended(caseRow, Assistant, "LEGAL_ASSISTANT")).ShouldBe(("REVOKED", "Mbyllet faza e provave"));
        (await Notified(Assistant, caseRow, "ASSISTANT_REMOVED", "Mbyllet faza e provave")).ShouldBe(1L);
    }

    // ---------------------------------------------------------------- e) the delegation

    [Fact]
    public async Task E_the_primary_cancels_the_delegation_with_a_reason_or_the_institution_returns_it()
    {
        await using var seed = await CaseSeed.CreateAsync(Db.AppConnectionString);
        var caseRow = seed.ActiveCaseId;
        var id = await PublicIdOf("cases", caseRow);
        var ministry = await PublicIdOf("institutions", seed.User("institucion").InstitutionId!.Value);
        await using var factory = new AshApiFactory(Db);

        async Task DelegateAsync()
        {
            var delegated = await Post(factory, Primary, $"/api/cases/{id}/delegate",
                new { institutionPublicId = ministry, mode = "DELEGIM", rowVersion = await RowVersion(caseRow) });
            delegated.StatusCode.ShouldBe(HttpStatusCode.OK, await delegated.Content.ReadAsStringAsync(Ct));
        }

        await DelegateAsync();
        (await Permissions(factory, Delegate, id)).ShouldContain("delegation.return");
        (await Undo(factory, InstitutionUser, id, caseRow, "delegation/return")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await Undo(factory, Secondary, id, caseRow, "delegation/return")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var returned = await Undo(factory, Delegate, id, caseRow, "delegation/return", "Nuk kemi kapacitet");
        returned.StatusCode.ShouldBe(HttpStatusCode.OK, await returned.Content.ReadAsStringAsync(Ct));
        (await Scalar($"SELECT CONCAT(end_reason, '|', end_note) FROM case_institutions WHERE case_id = {caseRow} AND link_mode = 'DELEGATED'"))
            .ShouldBe("RETURNED|Nuk kemi kapacitet");
        (await Scalar($"SELECT COUNT(*) FROM case_institutions WHERE case_id = {caseRow} AND link_mode = 'MONITORING' AND ended_at IS NULL"))
            .ShouldBe(1L);
        (await Notified(Primary, caseRow, "ASSIGNMENT_RETURNED", "e ktheu delegimin")).ShouldBe(1L);
        (await Notified(Kryetar, caseRow, "ASSIGNMENT_RETURNED", "Nuk kemi kapacitet")).ShouldBe(1L);
        (await Notified(Delegate, caseRow, "ASSIGNMENT_RETURNED")).ShouldBe(0L);
        (await Permissions(factory, Delegate, id)).ShouldNotContain("delegation.return");

        // the lawyer's cancel needs its reason now (REVOKED, the reason on the link and in the institution's notification)
        await DelegateAsync();
        (await Post(factory, Primary, $"/api/cases/{id}/undelegate", new { rowVersion = await RowVersion(caseRow) }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var cancelled = await Undo(factory, Primary, id, caseRow, "undelegate", "Institucioni nuk u përgjigj");
        cancelled.StatusCode.ShouldBe(HttpStatusCode.OK, await cancelled.Content.ReadAsStringAsync(Ct));
        (await Scalar($"""
            SELECT CONCAT(end_reason, '|', end_note) FROM case_institutions
             WHERE case_id = {caseRow} AND link_mode = 'DELEGATED' ORDER BY id DESC LIMIT 1
            """)).ShouldBe("REVOKED|Institucioni nuk u përgjigj");
        (await Notified(Delegate, caseRow, "CASE_UNDELEGATED", "Institucioni nuk u përgjigj")).ShouldBe(1L);
    }
}
