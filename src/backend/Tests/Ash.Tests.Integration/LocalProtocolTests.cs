using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ash.SharedKernel.Ids;
using Ash.SharedKernel.Time;
using Ash.Tests.Integration.Infrastructure;
using MySql.Data.MySqlClient;
using Shouldly;

namespace Ash.Tests.Integration;

/// <summary>
/// Change request 10.12.2026 — "Protokoll Vendor" (LOCAL_PROTOCOL). CaseSeed's DR office (LOCAL) stands for Vlorë and
/// gets a Kryetar; TR (central) is the Tiranë office of kryetar@ash.local. The Protokoll Vendor sees what the Protokoll
/// Qendror sees, but registers and continues ONLY for its own office (the request's office is ignored, a court of
/// another office warns), never re-routes a returned case and never opens the full case page after assignment.
/// </summary>
public class LocalProtocolTests(MySqlFixture db) : IntegrationTest(db)
{
    private const string Protokoll = "protokoll@ash.local";
    private const string Kryetar = "kryetar@ash.local";
    private const string DurresFirstInstance = "Gjykata e Shkallës së Parë Durrës";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<object?> Scalar(string sql)
    {
        await using var connection = new MySqlConnection(Db.AppConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new MySqlCommand(sql, connection);
        var value = await command.ExecuteScalarAsync(Ct);
        return value is DBNull ? null : value;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private async Task<Guid> PublicIdOf(string table, long id) =>
        PublicId.FromBytes((byte[])(await Scalar($"SELECT public_id FROM {table} WHERE id = {id}"))!);

    private async Task<uint> RowVersion(long caseId) => Convert.ToUInt32(await Scalar($"SELECT row_version FROM cases WHERE id = {caseId}"));

    private async Task<long> Notified(string email, long caseId, string type, string contains = "") =>
        Convert.ToInt64(await Scalar($"""
            SELECT COUNT(*) FROM notifications n JOIN users u ON u.id = n.user_id
             WHERE u.email = '{email}' AND n.case_id = {caseId} AND n.notification_type = '{type}'
               AND n.body LIKE '%{contains}%'
            """));

    private sealed record World(CaseSeed Seed, string Vendor, string DrHead, int TiranaCourt, int DurresCourt, string DrName);

    /// <summary>DR (Vlorë) with a Kryetar and its court (Durrës first instance), Tiranë's court to TR, a Protokoll Vendor of DR.</summary>
    private async Task<World> WorldAsync(params string[] moreRoles)
    {
        var seed = await CaseSeed.CreateAsync(Db.AppConnectionString);
        var drHead = await seed.AddOfficeUserAsync("DrHead", seed.OfficeDrId, "OFFICE_HEAD");
        await Scalar($"UPDATE offices SET head_user_id = (SELECT id FROM users WHERE email = '{drHead}') WHERE id = {seed.OfficeDrId}");
        var drCode = (string)(await Scalar($"SELECT code FROM offices WHERE id = {seed.OfficeDrId}"))!;
        var durres = await OfficeCourtsTestData.MapAsync(Db.AppConnectionString, DurresFirstInstance, drCode);
        var tirana = await OfficeCourtsTestData.MapAsync(Db.AppConnectionString, OfficeCourtsTestData.FirstInstanceTirana);
        var vendor = await seed.AddOfficeUserAsync("Vendor", seed.OfficeDrId, "LOCAL_PROTOCOL");
        foreach (var role in moreRoles)
        {
            await Scalar($"INSERT INTO user_roles (user_id, role_id) SELECT u.id, r.id FROM users u, roles r WHERE u.email = '{vendor}' AND r.code = '{role}'");
        }

        var drName = (string)(await Scalar($"SELECT name FROM offices WHERE id = {seed.OfficeDrId}"))!;
        return new World(seed, vendor, drHead, tirana, durres, drName);
    }

    private async Task<Dictionary<string, object?>> Body(int courtId, Guid? officePublicId = null, string level = "FIRST_INSTANCE")
    {
        await using var seed = await Seed.CreateAsync(Db.AppConnectionString);
        var today = TiraneTime.Today(new SystemClock());
        return new Dictionary<string, object?>
        {
            ["summonsNumber"] = $"FL-V-{Guid.NewGuid():N}"[..18],
            ["actNumber"] = $"AKT-V-{Guid.NewGuid():N}"[..18],
            ["actDate"] = today.AddDays(-5).ToString("yyyy-MM-dd"),
            ["receivedDate"] = today.ToString("yyyy-MM-dd"),
            ["courtLevelCode"] = level,
            ["courtId"] = courtId,
            ["judgeId"] = await seed.JudgeAsync("Ilir", "Gjyqtari"),
            ["objectText"] = "Kërkesë për shpërblim dëmi",
            ["officePublicId"] = officePublicId,
            ["parties"] = new object[] { new { partyRoleCode = "PADITES", kind = "NATURAL", displayName = "Agim Hoxha" } },
        };
    }

    private async Task<(long Id, JsonElement Response)> RegisterAsync(AshApiFactory factory, string user, Dictionary<string, object?> body)
    {
        using var client = factory.CreateClient().AsUser(user);
        var response = await client.PostAsJsonAsync("/api/cases/register", body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var json = await Json(response);
        var code = json.GetProperty("caseCode").GetString()!;
        return (Convert.ToInt64(await Scalar($"SELECT id FROM cases WHERE case_code = '{code}'")), json);
    }

    private async Task<long> OfficeOf(long caseId) => Convert.ToInt64(await Scalar($"SELECT office_id FROM cases WHERE id = {caseId}"));

    private static List<string> WarningCodes(JsonElement response) =>
        response.GetProperty("warnings").EnumerateArray().Select(w => w.GetProperty("code").GetString()!).ToList();

    [Fact]
    public async Task A_forged_office_is_ignored_and_a_court_of_its_office_lands_in_the_own_office_without_a_warning()
    {
        var w = await WorldAsync();
        await using var _ = w.Seed;
        await using var factory = new AshApiFactory(Db);
        var tr = await PublicIdOf("offices", w.Seed.OfficeTrId);

        var (caseId, response) = await RegisterAsync(factory, w.Vendor, await Body(w.DurresCourt, officePublicId: tr));
        (await OfficeOf(caseId)).ShouldBe(w.Seed.OfficeDrId);
        WarningCodes(response).ShouldNotContain("office.other_court");
        (await Notified(w.DrHead, caseId, "CASE_REGISTERED")).ShouldBe(1L);
        (await Notified(Kryetar, caseId, "CASE_REGISTERED")).ShouldBe(0L);
    }

    [Fact]
    public async Task A_court_of_another_office_lands_in_the_own_office_with_the_warning_and_only_its_Kryetar_is_told()
    {
        var w = await WorldAsync();
        await using var _ = w.Seed;
        await using var factory = new AshApiFactory(Db);

        var (caseId, response) = await RegisterAsync(factory, w.Vendor, await Body(w.TiranaCourt));
        (await OfficeOf(caseId)).ShouldBe(w.Seed.OfficeDrId);
        var warning = response.GetProperty("warnings").EnumerateArray().Single(x => x.GetProperty("code").GetString() == "office.other_court");
        warning.GetProperty("message").GetString().ShouldBe(
            $"Kjo gjykatë mbulohet nga {await Scalar($"SELECT name FROM offices WHERE id = {w.Seed.OfficeTrId}")}. Çështja do të regjistrohet për {w.DrName}.");
        (await Notified(w.DrHead, caseId, "CASE_REGISTERED")).ShouldBe(1L);
        (await Notified(Kryetar, caseId, "CASE_REGISTERED")).ShouldBe(0L);

        // the form: the fixed office and the courts it covers
        using var client = factory.CreateClient().AsUser(w.Vendor);
        var offices = await client.GetFromJsonAsync<JsonElement>($"/api/cases/registration/offices?courtId={w.TiranaCourt}", Ct);
        offices.GetProperty("ownOffice").GetProperty("name").GetString().ShouldBe(w.DrName);
        offices.GetProperty("ownCourtIds").EnumerateArray().Select(c => c.GetInt32()).ShouldBe([w.DurresCourt]);
        using var central = factory.CreateClient().AsUser(Protokoll);
        (await central.GetFromJsonAsync<JsonElement>("/api/cases/registration/offices", Ct)).GetProperty("ownOffice").ValueKind
            .ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task The_restriction_wins_over_another_role_and_the_Protokoll_Qendror_still_chooses()
    {
        var w = await WorldAsync("STATE_LAWYER");
        await using var _ = w.Seed;
        await using var factory = new AshApiFactory(Db);
        var tr = await PublicIdOf("offices", w.Seed.OfficeTrId);

        // LOCAL_PROTOCOL + STATE_LAWYER: still only the own office
        var (vendorCase, _) = await RegisterAsync(factory, w.Vendor, await Body(w.TiranaCourt, officePublicId: tr));
        (await OfficeOf(vendorCase)).ShouldBe(w.Seed.OfficeDrId);

        // the Protokoll Qendror: no change — the court's office, or the one chosen
        var (centralCase, _) = await RegisterAsync(factory, Protokoll, await Body(w.DurresCourt));
        (await OfficeOf(centralCase)).ShouldBe(w.Seed.OfficeDrId);
        var (chosenCase, _) = await RegisterAsync(factory, Protokoll, await Body(w.DurresCourt, officePublicId: tr));
        (await OfficeOf(chosenCase)).ShouldBe(w.Seed.OfficeTrId);
    }

    [Fact]
    public async Task Continuing_a_dossier_of_another_office_lands_in_the_own_office()
    {
        var w = await WorldAsync();
        await using var _ = w.Seed;
        var tr = await w.Seed.AddOfficeCaseAsync(w.Seed.OfficeTrId, "trv");
        await Scalar($"""
            UPDATE cases SET lifecycle_status = 'CLOSED', closed_at = UTC_TIMESTAMP(3), closed_by = (SELECT id FROM users WHERE email = '{Kryetar}')
             WHERE id = {tr.Id};
            INSERT INTO case_decisions (case_id, result_id, is_final, decision_date, recorded_by)
            SELECT {tr.Id}, (SELECT MIN(id) FROM decision_results), 0, CURDATE(), id FROM users WHERE email = '{Kryetar}';
            """);
        var appeal = await OfficeCourtsTestData.MapAsync(Db.AppConnectionString, OfficeCourtsTestData.AppealTirana);
        await using var factory = new AshApiFactory(Db);
        using var client = factory.CreateClient().AsUser(w.Vendor);
        var previous = await PublicIdOf("cases", tr.Id);

        // the Tiranë dossier is visible at registration level
        var search = await client.GetFromJsonAsync<JsonElement>("/api/cases/registration-search?status=ALL&limit=100", Ct);
        search.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("caseCode").GetString()).ShouldContain(tr.Code);
        (await client.GetAsync($"/api/cases/{previous}/next-level/preview", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var body = await Body(appeal, officePublicId: await PublicIdOf("offices", w.Seed.OfficeTrId), level: "APPEAL");
        body.Remove("objectText");
        body.Remove("actDate");
        var response = await client.PostAsJsonAsync($"/api/cases/{previous}/next-level", body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var json = await Json(response);
        var next = Convert.ToInt64(await Scalar($"SELECT id FROM cases WHERE case_code = '{json.GetProperty("caseCode").GetString()}'"));
        (await OfficeOf(next)).ShouldBe(w.Seed.OfficeDrId);
        WarningCodes(json).ShouldContain("office.other_court");
        (await Notified(w.DrHead, next, "CASE_REGISTERED")).ShouldBe(1L);
        (await Notified(Kryetar, next, "CASE_REGISTERED")).ShouldBe(0L);
    }

    [Fact]
    public async Task Visibility_is_the_registration_level_the_own_lists_and_never_the_case_page_after_assignment()
    {
        var w = await WorldAsync();
        await using var _ = w.Seed;
        await using var factory = new AshApiFactory(Db);
        using var client = factory.CreateClient().AsUser(w.Vendor);
        var (own, _) = await RegisterAsync(factory, w.Vendor, await Body(w.DurresCourt));
        var ownCode = (string)(await Scalar($"SELECT case_code FROM cases WHERE id = {own}"))!;
        var ownId = await PublicIdOf("cases", own);

        // a Tiranë case: in the registration lookup, never the case page
        var trCode = (string)(await Scalar($"SELECT case_code FROM cases WHERE id = {w.Seed.ActiveCaseId}"))!;
        var search = await client.GetFromJsonAsync<JsonElement>("/api/cases/registration-search?status=ALL&limit=100", Ct);
        search.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("caseCode").GetString()).ShouldContain(trCode);
        (await client.GetAsync($"/api/cases/{await PublicIdOf("cases", w.Seed.ActiveCaseId)}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // own lists and dashboard: the own registrations
        var registered = await client.GetFromJsonAsync<JsonElement>("/api/cases?tab=registered&limit=100", Ct);
        registered.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("caseCode").GetString()).ShouldBe([ownCode]);
        var widgets = (await client.GetFromJsonAsync<JsonElement>("/api/dashboard", Ct)).GetProperty("widgets").EnumerateArray()
            .Select(x => x.GetProperty("code").GetString()).ToList();
        widgets.ShouldBe(["registeredToday", "registeredWaiting", "myRegistrations"]);

        // the own REGISTERED case opens with the desk's corrections but no office change
        var page = await client.GetFromJsonAsync<JsonElement>($"/api/cases/{ownId}", Ct);
        var permissions = page.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).ToList();
        permissions.ShouldContain("case.edit_registration");
        permissions.ShouldNotContain("case.change_office");
        // "Roli juaj": the registrar as Protokoll Vendor (the UI adds the user's office)
        page.GetProperty("myRoles").EnumerateArray().Select(r => r.GetString()).ShouldBe(["REGISTRAR_LOCAL"]);

        // assigned → no case page any more; the registration summary stays
        await Scalar($"""
            UPDATE cases SET lifecycle_status = 'ACTIVE' WHERE id = {own};
            INSERT INTO case_assignments (case_id, user_id, case_role, assigned_by)
            SELECT {own}, u.id, 'PRIMARY_LAWYER', u.id FROM users u WHERE u.email = '{w.DrHead}';
            """);
        (await client.GetAsync($"/api/cases/{ownId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.GetAsync($"/api/cases/{ownId}/registration-summary", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_returned_case_of_a_Protokoll_Vendor_is_re_routed_only_by_a_Protokoll_Qendror()
    {
        var w = await WorldAsync();
        await using var _ = w.Seed;
        await using var factory = new AshApiFactory(Db);
        var (caseId, _) = await RegisterAsync(factory, w.Vendor, await Body(w.TiranaCourt));
        var id = await PublicIdOf("cases", caseId);
        var code = (string)(await Scalar($"SELECT case_code FROM cases WHERE id = {caseId}"))!;
        var tr = await PublicIdOf("offices", w.Seed.OfficeTrId);

        using (var head = factory.CreateClient().AsUser(w.DrHead))
        {
            var returned = await head.PostAsJsonAsync($"/api/cases/{id}/return-to-registry",
                new { reason = "Gjykata i përket Tiranës", rowVersion = await RowVersion(caseId) }, Ct);
            returned.StatusCode.ShouldBe(HttpStatusCode.OK, await returned.Content.ReadAsStringAsync(Ct));
        }

        // the registrar is told for information, the Protokoll Qendror for the action
        // (the code is followed by its court, as in every case notification)
        (await Notified(w.Vendor, caseId, "ASSIGNMENT_RETURNED", $"Kryetari e ktheu çështjen {code} (")).ShouldBe(1L);
        (await Notified(w.Vendor, caseId, "ASSIGNMENT_RETURNED", "): Gjykata i përket Tiranës. Ridrejtimin e bën Protokolli Qendror.")).ShouldBe(1L);
        (await Notified(Protokoll, caseId, "ASSIGNMENT_RETURNED", "te Protokolli: Gjykata i përket Tiranës")).ShouldBe(1L);

        // the Protokoll Vendor cannot re-route it
        using (var vendor = factory.CreateClient().AsUser(w.Vendor))
        {
            var page = await vendor.GetFromJsonAsync<JsonElement>($"/api/cases/{id}", Ct);
            page.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).ShouldNotContain("case.change_office");
            (await vendor.PostAsJsonAsync($"/api/cases/{id}/office", new { officePublicId = tr, rowVersion = await RowVersion(caseId) }, Ct))
                .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        // the Protokoll Qendror finds it in "Për ridrejtim" (not in its own registrations) and re-routes it; the Tiranë
        // Kryetar receives it. The Protokoll Vendor has no such tab.
        using var central = factory.CreateClient().AsUser(Protokoll);
        async Task<List<string?>> Codes(HttpClient client, string tab) =>
            (await client.GetFromJsonAsync<JsonElement>($"/api/cases?tab={tab}&limit=100", Ct)).GetProperty("items")
            .EnumerateArray().Select(i => i.GetProperty("caseCode").GetString()).ToList();
        (await Codes(central, "reroute")).ShouldBe([code]);
        (await Codes(central, "registered")).ShouldNotContain(code);
        var tabs = (await central.GetFromJsonAsync<JsonElement>("/api/cases/tabs", Ct)).GetProperty("tabs").EnumerateArray()
            .ToDictionary(t => t.GetProperty("tab").GetString()!, t => t.GetProperty("count").GetInt32());
        tabs["reroute"].ShouldBe(1);
        using (var vendor = factory.CreateClient().AsUser(w.Vendor))
        {
            (await vendor.GetFromJsonAsync<JsonElement>("/api/cases/tabs", Ct)).GetProperty("tabs").EnumerateArray()
                .Select(t => t.GetProperty("tab").GetString()).ShouldNotContain("reroute");
            (await vendor.GetAsync("/api/cases?tab=reroute", Ct)).StatusCode.ShouldNotBe(HttpStatusCode.OK);
        }

        var moved = await central.PostAsJsonAsync($"/api/cases/{id}/office", new { officePublicId = tr, rowVersion = await RowVersion(caseId) }, Ct);
        moved.StatusCode.ShouldBe(HttpStatusCode.OK, await moved.Content.ReadAsStringAsync(Ct));
        (await OfficeOf(caseId)).ShouldBe(w.Seed.OfficeTrId);
        (await Notified(Kryetar, caseId, "CASE_REGISTERED")).ShouldBe(1L);

        // re-routed: the registrar and the returning Kryetar are each told once, never the re-routing user
        var trName = (string)(await Scalar($"SELECT name FROM offices WHERE id = {w.Seed.OfficeTrId}"))!;
        var rerouted = $"u ridrejtua nga Protokoll Dev te {trName}.";
        (await Notified(w.Vendor, caseId, "CASE_REROUTED", rerouted)).ShouldBe(1L);
        (await Notified(w.DrHead, caseId, "CASE_REROUTED", rerouted)).ShouldBe(1L);
        (await Notified(w.Vendor, caseId, "CASE_REROUTED")).ShouldBe(1L);
        (await Notified(w.DrHead, caseId, "CASE_REROUTED")).ShouldBe(1L);
        (await Notified(Protokoll, caseId, "CASE_REROUTED")).ShouldBe(0L);
        (await Notified(Kryetar, caseId, "CASE_REROUTED")).ShouldBe(0L);
        (await Scalar($"SELECT COUNT(*) FROM notifications n JOIN users u ON u.id = n.user_id WHERE u.email = '{Protokoll}' AND n.case_id = {caseId} AND n.notification_type <> 'ASSIGNMENT_RETURNED'"))
            .ShouldBe(0L);
        (await Notified(w.Vendor, caseId, "CASE_REROUTED", $"Çështja {code} (")).ShouldBe(1L);

        // the registrar still has it in "Të regjistruarat nga unë" (and opens it while REGISTERED), now in the new office
        using (var vendor = factory.CreateClient().AsUser(w.Vendor))
        {
            (await Codes(vendor, "registered")).ShouldContain(code);
            (await vendor.GetAsync($"/api/cases/{id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        (await OfficeOf(caseId)).ShouldBe(w.Seed.OfficeTrId);

        // re-routed: "Për ridrejtim" is empty again
        (await Codes(central, "reroute")).ShouldBeEmpty();
    }
}
