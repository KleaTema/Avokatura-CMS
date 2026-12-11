using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ash.SharedKernel.Ids;
using Ash.Tests.Integration.Infrastructure;
using MySql.Data.MySqlClient;
using Shouldly;

namespace Ash.Tests.Integration;

/// <summary>
/// Change request 11.12.2026, block 1 — the access model and the pickers. kryetar@ash.local is the OFFICE_HEAD of TR
/// (CENTRAL): the "Kryetar i Zyrës Qendrore". CaseSeed's DR office is LOCAL and gets its own Kryetar here.
/// </summary>
public class CrossOfficeAccessTests(MySqlFixture db) : IntegrationTest(db)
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

    private async Task<long> UserId(string email) => Convert.ToInt64(await Scalar($"SELECT id FROM users WHERE email = '{email}'"));

    private static async Task<JsonElement> Get(HttpClient client, string url)
    {
        var response = await client.GetAsync(url, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, $"{url}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private sealed record World(CaseSeed Seed, string DrHead, string DrLawyer, long DrCaseId, Guid DrCase, long TrCaseId, Guid TrCase);

    private async Task<World> WorldAsync()
    {
        var seed = await CaseSeed.CreateAsync(Db.AppConnectionString);
        var drHead = await seed.DrHeadAsync();
        var drLawyer = await seed.AddOfficeUserAsync("DrLawyer", seed.OfficeDrId, "STATE_LAWYER");
        var (drCaseId, _) = await seed.AddOfficeCaseAsync(seed.OfficeDrId, "DR");
        await Scalar($"UPDATE cases SET lifecycle_status = 'REGISTERED' WHERE id = {drCaseId}");
        var (trCaseId, _) = await seed.AddOfficeCaseAsync(seed.OfficeTrId, "TR");
        await Scalar($"UPDATE cases SET lifecycle_status = 'REGISTERED' WHERE id = {trCaseId}");
        return new World(seed, drHead, drLawyer, drCaseId, await PublicIdOf("cases", drCaseId), trCaseId, await PublicIdOf("cases", trCaseId));
    }

    [Fact]
    public async Task The_central_head_opens_any_office_case_with_head_rights_and_the_role_Kryetar_i_Zyres_Qendrore()
    {
        var w = await WorldAsync();
        await using var _ = w.Seed;
        await using var factory = new AshApiFactory(Db);
        using var central = factory.CreateClient().AsUser(CentralHead);

        var page = await Get(central, $"/api/cases/{w.DrCase}");
        page.GetProperty("myRoles").EnumerateArray().Select(r => r.GetString()).ShouldContain("CENTRAL_HEAD");
        var permissions = page.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).ToList();
        permissions.ShouldContain("case.assign_lawyer");
        permissions.ShouldContain("case.return_to_registry");
    }

    [Fact]
    public async Task The_local_head_gets_404_on_another_office_case_and_its_picker_offers_only_the_own_lawyers()
    {
        var w = await WorldAsync();
        await using var _ = w.Seed;
        await using var factory = new AshApiFactory(Db);
        using var drHead = factory.CreateClient().AsUser(w.DrHead);

        (await drHead.GetAsync($"/api/cases/{w.TrCase}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await drHead.GetAsync($"/api/cases/{w.TrCase}/assignable-lawyers", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var picker = (await Get(drHead, $"/api/cases/{w.DrCase}/assignable-lawyers")).EnumerateArray().ToList();
        var drName = (string)(await Scalar($"SELECT name FROM offices WHERE id = {w.Seed.OfficeDrId}"))!;
        picker.ShouldNotBeEmpty();
        picker.ShouldAllBe(l => l.GetProperty("officeName").GetString() == drName);
        picker.Select(l => l.GetProperty("publicId").GetGuid())
            .ShouldNotContain(await PublicIdOf("users", w.Seed.User("avokat1").Id), "a TR lawyer is never offered to DR's head");
    }

    [Fact]
    public async Task The_central_head_picker_offers_every_State_Lawyer_with_the_own_office()
    {
        var w = await WorldAsync();
        await using var _ = w.Seed;
        await using var factory = new AshApiFactory(Db);
        using var central = factory.CreateClient().AsUser(CentralHead);

        var picker = (await Get(central, $"/api/cases/{w.DrCase}/assignable-lawyers")).EnumerateArray().ToList();
        var byId = picker.ToDictionary(l => l.GetProperty("publicId").GetGuid());
        var trName = (string)(await Scalar($"SELECT name FROM offices WHERE id = {w.Seed.OfficeTrId}"))!;
        var drName = (string)(await Scalar($"SELECT name FROM offices WHERE id = {w.Seed.OfficeDrId}"))!;
        byId[await PublicIdOf("users", w.Seed.User("avokat1").Id)].GetProperty("officeName").GetString().ShouldBe(trName);
        byId[await PublicIdOf("users", await UserId(w.DrLawyer))].GetProperty("officeName").GetString().ShouldBe(drName);
    }

    [Fact]
    public async Task The_central_head_keeps_the_own_office_tabs_starts_there_and_gets_Te_gjitha_with_the_office_filter()
    {
        var w = await WorldAsync();
        await using var _ = w.Seed;
        await using var factory = new AshApiFactory(Db);
        using var central = factory.CreateClient().AsUser(CentralHead);

        var tabs = await Get(central, "/api/cases/tabs");
        var codes = tabs.GetProperty("tabs").EnumerateArray().Select(t => t.GetProperty("tab").GetString()).ToList();
        codes.ShouldContain("unassigned");
        codes.ShouldContain("office");
        codes.ShouldContain("closed");
        codes.ShouldContain("all");
        tabs.GetProperty("defaultTab").GetString().ShouldBeOneOf("unassigned", "office");

        var dr = await PublicIdOf("offices", w.Seed.OfficeDrId);
        var drCode = (string)(await Scalar($"SELECT case_code FROM cases WHERE id = {w.DrCaseId}"))!;
        var all = await Get(central, $"/api/cases?tab=all&officeId={dr}&limit=100");
        all.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("caseCode").GetString()).ShouldContain(drCode);
        var office = await Get(central, "/api/cases?tab=office&limit=100&status=ALL");
        office.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("caseCode").GetString()).ShouldNotContain(drCode);
    }

    [Fact]
    public async Task An_external_primary_has_full_case_role_rights_and_brings_the_assistants_of_the_own_office()
    {
        var w = await WorldAsync();
        await using var _ = w.Seed;
        // avokat1 (TR) is the primary of a DR case
        await Scalar($"UPDATE cases SET lifecycle_status = 'ACTIVE' WHERE id = {w.DrCaseId}");
        await Scalar($"""
            INSERT INTO case_assignments (case_id, user_id, case_role, assigned_by)
            VALUES ({w.DrCaseId}, {w.Seed.User("avokat1").Id}, 'PRIMARY_LAWYER', {w.Seed.User("kryetar").Id})
            """);
        var drAssistant = await w.Seed.AddOfficeUserAsync("DrAssistant", w.Seed.OfficeDrId, "LEGAL_ASSISTANT");
        await using var factory = new AshApiFactory(Db);
        using var lawyer = factory.CreateClient().AsUser("avokat1@ash.local");

        var page = await Get(lawyer, $"/api/cases/{w.DrCase}");
        page.GetProperty("myRoles").EnumerateArray().Select(r => r.GetString()).ShouldContain("PRIMARY_LAWYER");
        var permissions = page.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).ToList();
        permissions.ShouldContain("assistant.manage");
        permissions.ShouldContain("document.upload");

        var assistants = (await Get(lawyer, $"/api/cases/{w.DrCase}/assignable-assistants")).EnumerateArray()
            .Select(a => a.GetProperty("publicId").GetGuid()).ToList();
        assistants.ShouldNotContain(await PublicIdOf("users", await UserId(drAssistant)));
        var trAssistant = await w.Seed.AddOfficeUserAsync("TrAssistant", w.Seed.OfficeTrId, "LEGAL_ASSISTANT");
        assistants = (await Get(lawyer, $"/api/cases/{w.DrCase}/assignable-assistants")).EnumerateArray()
            .Select(a => a.GetProperty("publicId").GetGuid()).ToList();
        assistants.ShouldContain(await PublicIdOf("users", await UserId(trAssistant)));
    }

    [Fact]
    public async Task The_admin_user_list_marks_only_the_central_office_head()
    {
        var w = await WorldAsync();
        await using var _ = w.Seed;
        await using var factory = new AshApiFactory(Db);
        using var admin = factory.CreateClient().AsUser("admin@ash.local");

        async Task<bool> Flag(string email) =>
            (await Get(admin, $"/api/identity/admin/users?q={Uri.EscapeDataString(email)}&limit=5")).GetProperty("items")
            .EnumerateArray().Single(u => u.GetProperty("email").GetString() == email).GetProperty("isCentralHead").GetBoolean();

        (await Flag(CentralHead)).ShouldBeTrue();
        (await Flag(w.DrHead)).ShouldBeFalse();
        (await Flag("avokat1@ash.local")).ShouldBeFalse();
    }
    [Fact]
    public async Task Changing_the_central_office_head_takes_the_country_wide_rights_away_at_once()
    {
        var w = await WorldAsync();
        await using var _ = w.Seed;
        await using var factory = new AshApiFactory(Db);
        using var central = factory.CreateClient().AsUser(CentralHead);
        using var admin = factory.CreateClient().AsUser("admin@ash.local");
        var tr = await PublicIdOf("offices", w.Seed.OfficeTrId);
        var oldHead = await PublicIdOf("users", w.Seed.User("kryetar").Id);
        var newHeadEmail = await w.Seed.AddOfficeUserAsync("NewTrHead", w.Seed.OfficeTrId, "OFFICE_HEAD");
        var newHead = await PublicIdOf("users", await UserId(newHeadEmail));

        (await central.GetAsync($"/api/cases/{w.DrCase}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK); // cached now
        try
        {
            (await admin.PutAsJsonAsync($"/api/identity/admin/offices/{tr}/head", new { userPublicId = newHead }, Ct))
                .StatusCode.ShouldBe(HttpStatusCode.OK);

            // the very next request: no longer the Kryetar i Zyrës Qendrore (still OFFICE_HEAD of TR, not its head)
            (await central.GetAsync($"/api/cases/{w.DrCase}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
            using var successor = factory.CreateClient().AsUser(newHeadEmail);
            (await successor.GetAsync($"/api/cases/{w.DrCase}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        }
        finally
        {
            (await admin.PutAsJsonAsync($"/api/identity/admin/offices/{tr}/head", new { userPublicId = oldHead }, Ct))
                .StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        (await central.GetAsync($"/api/cases/{w.DrCase}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Changing_the_office_type_makes_or_unmakes_the_central_head_at_once()
    {
        var w = await WorldAsync();
        await using var _ = w.Seed;
        await using var factory = new AshApiFactory(Db);
        using var drHead = factory.CreateClient().AsUser(w.DrHead);
        using var admin = factory.CreateClient().AsUser("admin@ash.local");
        var dr = await PublicIdOf("offices", w.Seed.OfficeDrId);
        var drName = (string)(await Scalar($"SELECT name FROM offices WHERE id = {w.Seed.OfficeDrId}"))!;

        (await drHead.GetAsync($"/api/cases/{w.TrCase}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound); // cached now
        (await admin.PutAsJsonAsync($"/api/identity/admin/offices/{dr}", new { name = drName, officeType = "CENTRAL", parentOfficeId = (Guid?)null }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await drHead.GetAsync($"/api/cases/{w.TrCase}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await admin.PutAsJsonAsync($"/api/identity/admin/offices/{dr}", new { name = drName, officeType = "LOCAL", parentOfficeId = (Guid?)null }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await drHead.GetAsync($"/api/cases/{w.TrCase}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
