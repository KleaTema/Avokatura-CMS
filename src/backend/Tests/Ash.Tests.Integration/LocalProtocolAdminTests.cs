using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Ash.Tests.Integration.Infrastructure;
using MySql.Data.MySqlClient;
using Shouldly;

namespace Ash.Tests.Integration;

/// <summary>
/// Change request 10.12.2026 — "Protokoll Vendor" (LOCAL_PROTOCOL) in the user administration: only in a LOCAL office
/// (create, grant, moving the user, the users import), never together with "Protokoll Qendror" (PROTOCOL); the move to
/// another LOCAL office is allowed and audited.
/// </summary>
public class LocalProtocolAdminTests(MySqlFixture db) : IntegrationTest(db)
{
    private const string Admin = "admin@ash.local";
    private const string Users = "/api/identity/admin/users";
    private const string Import = "/api/identity/admin/imports/users";
    private const string OfficeMessage = "Protokolli Vendor caktohet vetëm në një Zyrë Vendore.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<object?> Scalar(string sql)
    {
        await using var connection = new MySqlConnection(Db.AppConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new MySqlCommand(sql, connection);
        var value = await command.ExecuteScalarAsync(Ct);
        return value is DBNull ? null : value;
    }

    private async Task<Guid> OfficePublicIdAsync(long id) =>
        Ash.SharedKernel.Ids.PublicId.FromBytes((byte[])(await Scalar($"SELECT public_id FROM offices WHERE id = {id}"))!);

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private static Task<HttpResponseMessage> Create(HttpClient admin, string email, Guid office, params string[] roles) =>
        admin.PostAsJsonAsync(Users, new { email, firstName = "Test", lastName = "Protokoll", officeId = office, institutionId = (Guid?)null, roles }, Ct);

    private static async Task ShouldFail(HttpResponseMessage response, string message)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync(Ct));
        (await response.Content.ReadAsStringAsync(Ct)).ShouldContain(message);
    }

    [Fact]
    public async Task The_role_is_named_and_holds_the_protocol_permissions_with_the_own_office_restriction()
    {
        (await Scalar("SELECT name FROM roles WHERE code = 'PROTOCOL'")).ShouldBe("Protokoll Qendror");
        (await Scalar("SELECT name FROM roles WHERE code = 'LOCAL_PROTOCOL'")).ShouldBe("Protokoll Vendor");
        (await Scalar("""
            SELECT GROUP_CONCAT(p.code ORDER BY p.code) FROM role_permissions rp JOIN roles r ON r.id = rp.role_id
              JOIN permissions p ON p.id = rp.permission_id WHERE r.code = 'LOCAL_PROTOCOL'
            """)).ShouldBe("case.create,case.edit_registration,case.link_previous,case.register_own_office_only,menu.cases,menu.dashboard,menu.notifications,menu.profile");
        (await Scalar("""
            SELECT COUNT(*) FROM role_permissions rp JOIN roles r ON r.id = rp.role_id JOIN permissions p ON p.id = rp.permission_id
             WHERE p.code = 'case.reroute_office' AND r.code <> 'PROTOCOL'
            """)).ShouldBe(0L);
    }

    [Fact]
    public async Task A_protokoll_vendor_needs_a_local_office_and_never_holds_both_roles()
    {
        await using var seed = await Seed.CreateAsync(Db.AppConnectionString);
        var vlore = await OfficePublicIdAsync(await seed.OfficeAsync("Zyra Vendore Vlorë", "LOCAL", $"V{seed.Suffix}"));
        var durres = await OfficePublicIdAsync(await seed.OfficeAsync("Zyra Vendore Durrës", "LOCAL", $"D{seed.Suffix}"));
        var central = await OfficePublicIdAsync(await seed.OfficeAsync("Zyra Qendrore", "CENTRAL", $"C{seed.Suffix}"));
        var representation = await OfficePublicIdAsync(await seed.OfficeAsync("Përfaqësimi", "REPRESENTATION", $"R{seed.Suffix}"));
        await using var factory = new AshApiFactory(Db);
        using var admin = factory.CreateClient().AsUser(Admin);

        // create: a central or representation office is refused, both protocol roles are refused
        await ShouldFail(await Create(admin, $"c-{seed.Suffix}@ash.test", central, "LOCAL_PROTOCOL"), OfficeMessage);
        await ShouldFail(await Create(admin, $"r-{seed.Suffix}@ash.test", representation, "LOCAL_PROTOCOL"), OfficeMessage);
        await ShouldFail(await Create(admin, $"b-{seed.Suffix}@ash.test", vlore, "LOCAL_PROTOCOL", "PROTOCOL"),
            "njëkohësisht Protokoll Qendror dhe Protokoll Vendor");

        // a Protokoll Vendor of Vlorë, also a lawyer (another role is fine)
        var created = await Create(admin, $"pv-{seed.Suffix}@ash.test", vlore, "LOCAL_PROTOCOL", "STATE_LAWYER");
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var user = (await Json(created)).GetProperty("publicId").GetGuid();

        // grant: PROTOCOL is refused while holding LOCAL_PROTOCOL
        await ShouldFail(await admin.PostAsJsonAsync($"{Users}/{user}/roles", new { role = "PROTOCOL" }, Ct),
            "njëkohësisht Protokoll Qendror dhe Protokoll Vendor");

        // moving: to the central office refused; to Durrës allowed and audited (ADMIN_CHANGE)
        object Body(Guid office) => new { email = $"pv-{seed.Suffix}@ash.test", firstName = "Test", lastName = "Protokoll", officeId = office, institutionId = (Guid?)null };
        await ShouldFail(await admin.PutAsJsonAsync($"{Users}/{user}", Body(central), Ct), OfficeMessage);
        (await admin.PutAsJsonAsync($"{Users}/{user}", Body(durres), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Scalar($"SELECT o.name FROM users u JOIN offices o ON o.id = u.office_id WHERE u.email = 'pv-{seed.Suffix}@ash.test'"))
            .ShouldBe("Zyra Vendore Durrës");

        // a user of the central office cannot be given LOCAL_PROTOCOL
        var centralUser = await Create(admin, $"cu-{seed.Suffix}@ash.test", central, "STATE_LAWYER");
        var centralId = (await Json(centralUser)).GetProperty("publicId").GetGuid();
        await ShouldFail(await admin.PostAsJsonAsync($"{Users}/{centralId}/roles", new { role = "LOCAL_PROTOCOL" }, Ct), OfficeMessage);
    }

    [Fact]
    public async Task Editing_an_office_user_moves_the_office_audited_and_never_moves_a_Kryetar()
    {
        await using var seed = await Seed.CreateAsync(Db.AppConnectionString);
        var vloreId = await seed.OfficeAsync("Zyra Vendore Vlorë", "LOCAL", $"V{seed.Suffix}");
        var vlore = await OfficePublicIdAsync(vloreId);
        var durres = await OfficePublicIdAsync(await seed.OfficeAsync("Zyra Vendore Durrës", "LOCAL", $"D{seed.Suffix}"));
        await using var factory = new AshApiFactory(Db);
        using var admin = factory.CreateClient().AsUser(Admin);
        object Body(string email, Guid office) => new { email, firstName = "Test", lastName = "Edit", officeId = office, institutionId = (Guid?)null };

        // a lawyer moves from Vlorë to Durrës: saved and audited (ADMIN_CHANGE, USER_UPDATED, old and new office)
        var email = $"ed-{seed.Suffix}@ash.test";
        var user = (await Json(await Create(admin, email, vlore, "STATE_LAWYER"))).GetProperty("publicId").GetGuid();
        (await admin.PutAsJsonAsync($"{Users}/{user}", Body(email, durres), Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var userId = Convert.ToInt64(await Scalar($"SELECT id FROM users WHERE email = '{email}'"));
        var sql = $"""
            SELECT COUNT(*) FROM ash_audit.audit_log WHERE action = 'ADMIN_CHANGE' AND entity_type = 'USER' AND entity_id = {userId}
               AND JSON_UNQUOTE(JSON_EXTRACT(details, '$.action')) = 'USER_UPDATED'
               AND JSON_EXTRACT(details, '$.old.Office') = {vloreId}
            """;
        var deadline = DateTime.UtcNow.AddSeconds(15);
        long count;
        while ((count = Convert.ToInt64(await AuditScalar(sql))) == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(100, Ct);
        }

        count.ShouldBe(1L);

        // the Kryetar of Vlorë is not moved (the existing block)
        var headEmail = $"hd-{seed.Suffix}@ash.test";
        var head = (await Json(await Create(admin, headEmail, vlore, "OFFICE_HEAD"))).GetProperty("publicId").GetGuid();
        await Scalar($"UPDATE offices SET head_user_id = (SELECT id FROM users WHERE email = '{headEmail}') WHERE id = {vloreId}");
        await ShouldFail(await admin.PutAsJsonAsync($"{Users}/{head}", Body(headEmail, durres), Ct), "Caktoni fillimisht një Kryetar tjetër");
        await Scalar($"UPDATE offices SET head_user_id = NULL WHERE id = {vloreId}");
    }

    private async Task<object?> AuditScalar(string sql)
    {
        await using var connection = new MySqlConnection(Db.AuditConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new MySqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(Ct);
    }

    [Fact]
    public async Task The_users_import_reports_a_missing_or_central_office_and_both_roles_on_the_row()
    {
        await using var seed = await Seed.CreateAsync(Db.AppConnectionString);
        var vloreCode = $"V{seed.Suffix}";
        await seed.OfficeAsync("Zyra Vendore Vlorë", "LOCAL", vloreCode);
        await using var factory = new AshApiFactory(Db);
        using var admin = factory.CreateClient().AsUser(Admin);

        var csv = $"""
            email,emri,mbiemri,zyra_kodi,institucioni,rolet,pozicioni,aktiv,perditeso
            ok-{seed.Suffix}@ash.test,Ok,Vendor,{vloreCode},,Protokoll Vendor,,,
            qendror-{seed.Suffix}@ash.test,Ne,Qender,TR,,LOCAL_PROTOCOL,,,
            dyja-{seed.Suffix}@ash.test,Te,Dyja,{vloreCode},,"PROTOCOL;LOCAL_PROTOCOL",,,
            pazyre-{seed.Suffix}@ash.test,Pa,Zyre,,,LOCAL_PROTOCOL,,,
            """;
        var response = await ImportFiles.Upload(admin, Import, "p.csv", Encoding.UTF8.GetBytes(csv), Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var rows = (await ImportFiles.Json(response, Ct)).GetProperty("rows").EnumerateArray().ToList();
        string Errors(JsonElement row) => string.Join(" | ", row.GetProperty("errors").EnumerateArray()
            .Select(e => $"{e.GetProperty("column").GetString()}: {e.GetProperty("message").GetString()}"));

        rows.Select(r => r.GetProperty("status").GetString()).ShouldBe(["NEW", "ERROR", "ERROR", "ERROR"], string.Join("\n", rows.Select(Errors)));
        Errors(rows[1]).ShouldBe($"zyra_kodi: {OfficeMessage}");
        Errors(rows[2]).ShouldContain("rolet: Një përdorues nuk mund të jetë njëkohësisht Protokoll Qendror dhe Protokoll Vendor.");
        Errors(rows[3]).ShouldContain("zyra_kodi");
    }
}
