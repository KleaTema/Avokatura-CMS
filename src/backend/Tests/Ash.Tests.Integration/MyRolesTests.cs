using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ash.SharedKernel.Ids;
using Ash.Tests.Integration.Infrastructure;
using MySql.Data.MySqlClient;
using Shouldly;

namespace Ash.Tests.Integration;

/// <summary>
/// Client feedback 26.11.2026, item 6 — "Roli juaj" in the case header: myRoles of GET /api/cases/{id}, from
/// CaseAccessService (no logic in the UI): the case roles first, then the access basis. One check per role, and the
/// combined Kryetar + primary lawyer.
/// </summary>
public class MyRolesTests(MySqlFixture db) : IntegrationTest(db)
{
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

    private static async Task<List<string>> MyRoles(AshApiFactory factory, string user, Guid caseId)
    {
        using var client = factory.CreateClient().AsUser(user);
        var response = await client.GetAsync($"/api/cases/{caseId}", Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, $"{user}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("myRoles").EnumerateArray()
            .Select(r => r.GetString()!).ToList();
    }

    [Fact]
    public async Task Every_role_sees_its_own_role_in_the_case()
    {
        await using var seed = await CaseSeed.CreateAsync(Db.AppConnectionString);
        var active = await PublicIdOf("cases", seed.ActiveCaseId);
        var registered = await PublicIdOf("cases", seed.RegisteredCaseId);
        await using var factory = new AshApiFactory(Db);

        (await MyRoles(factory, "avokat1@ash.local", active)).ShouldBe(["PRIMARY_LAWYER"]);
        (await MyRoles(factory, "avokat2@ash.local", active)).ShouldBe(["SECONDARY_LAWYER"]);
        (await MyRoles(factory, "ndihmes@ash.local", active)).ShouldBe(["LEGAL_ASSISTANT"]);
        (await MyRoles(factory, "jurist@ash.local", active)).ShouldBe(["INSTITUTION_JURIST"]);
        (await MyRoles(factory, "institucion@ash.local", active)).ShouldBe(["INSTITUTION_MONITORING"]);
        (await MyRoles(factory, "kryetar@ash.local", active)).ShouldBe(["OFFICE_HEAD"]);
        (await MyRoles(factory, "monitor@ash.local", active)).ShouldBe(["MONITOR"]);
        (await MyRoles(factory, "admin@ash.local", active)).ShouldContain("ADMIN");
        (await MyRoles(factory, "protokoll@ash.local", registered)).ShouldBe(["REGISTRAR"]);
    }

    [Fact]
    public async Task The_delegated_institution_the_supervising_Kryetar_and_an_earlier_level()
    {
        await using var seed = await CaseSeed.CreateAsync(Db.AppConnectionString);
        var caseId = seed.ActiveCaseId;
        var active = await PublicIdOf("cases", caseId);
        await using var factory = new AshApiFactory(Db);

        // delegated: "Institucioni me delegim"
        using (var primary = factory.CreateClient().AsUser("avokat1@ash.local"))
        {
            var ministry = await PublicIdOf("institutions", seed.User("institucion").InstitutionId!.Value);
            var rowVersion = Convert.ToUInt32(await Scalar($"SELECT row_version FROM cases WHERE id = {caseId}"));
            (await primary.PostAsJsonAsync($"/api/cases/{active}/delegate",
                new { institutionPublicId = ministry, mode = "DELEGIM", rowVersion }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        (await MyRoles(factory, "delegim@ash.local", active)).ShouldBe(["INSTITUTION_DELEGATED"]);

        // the case under another office's Kryetar's supervision
        var drHead = await seed.AddOfficeUserAsync("DrHead", seed.OfficeDrId, "OFFICE_HEAD");
        await Scalar($"""
            INSERT INTO supervisions (head_user_id, kind, case_id, created_by)
            SELECT u.id, 'CASE', {caseId}, (SELECT id FROM users WHERE email = 'monitor@ash.local') FROM users u WHERE u.email = '{drHead}'
            """);
        (await MyRoles(factory, drHead, active)).ShouldBe(["SUPERVISING_HEAD"]);

        // an earlier level seen through a later one: read only
        var dossier = seed.ActiveDossierId;
        await Scalar($"""
            INSERT INTO cases (dossier_id, level_seq, case_code, office_id, summons_number, act_number, received_date,
                               court_level_id, court_id, object_text, lifecycle_status, registered_by, previous_case_id)
            SELECT dossier_id, 2, CONCAT(case_code, '-2'), office_id, 'FL-2', 'AKT-2', CURDATE(), court_level_id, court_id,
                   object_text, 'ACTIVE', registered_by, id FROM cases WHERE id = {caseId}
            """);
        var drLawyer = (string)(await Scalar($"SELECT email FROM users WHERE id = {seed.User("drlawyer").Id}"))!;
        await Scalar($"""
            INSERT INTO case_assignments (case_id, user_id, case_role, assigned_by)
            SELECT c.id, {seed.User("drlawyer").Id}, 'PRIMARY_LAWYER', (SELECT id FROM users WHERE email = 'kryetar@ash.local')
              FROM cases c WHERE c.dossier_id = {dossier} AND c.level_seq = 2
            """);
        (await MyRoles(factory, drLawyer, active)).ShouldBe(["EARLIER_LEVEL"]);
    }

    [Fact]
    public async Task The_Kryetar_who_is_also_the_primary_sees_both_case_role_first()
    {
        await using var seed = await CaseSeed.CreateAsync(Db.AppConnectionString);
        var caseId = seed.ActiveCaseId;
        await Scalar($"""
            UPDATE case_assignments SET ended_at = UTC_TIMESTAMP(3), end_reason = 'TRANSFERRED'
             WHERE case_id = {caseId} AND case_role = 'PRIMARY_LAWYER' AND ended_at IS NULL;
            INSERT INTO case_assignments (case_id, user_id, case_role, assigned_by)
            SELECT {caseId}, id, 'PRIMARY_LAWYER', id FROM users WHERE email = 'kryetar@ash.local'
            """);
        await using var factory = new AshApiFactory(Db);

        (await MyRoles(factory, "kryetar@ash.local", await PublicIdOf("cases", caseId))).ShouldBe(["PRIMARY_LAWYER", "OFFICE_HEAD"]);
    }
}
