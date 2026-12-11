using System.Net;
using System.Net.Http.Json;
using Ash.SharedKernel.Ids;
using Ash.Tests.Integration.Infrastructure;
using MySql.Data.MySqlClient;
using Shouldly;

namespace Ash.Tests.Integration;

/// <summary>
/// Change request 11.12.2026, block 7 — when the Kryetar i Zyrës Qendrore places a lawyer of ANOTHER office on a case
/// (assignment or transfer), the owning office's Kryetar gets CROSS_OFFICE_ASSIGNED: "Kryetari i Zyrës Qendrore caktoi
/// {avokati} ({zyra e avokatit}) në çështjen {kodi}." — one per such lawyer; nothing for the case office's own lawyers,
/// nor when a local Kryetar assigns.
/// </summary>
public class CrossOfficeNotificationTests(MySqlFixture db) : IntegrationTest(db)
{
    private const string Type = "CROSS_OFFICE_ASSIGNED";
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

    /// <summary>The bodies of the CROSS_OFFICE_ASSIGNED notifications of a case, per recipient e-mail.</summary>
    private async Task<List<string>> Bodies(long caseId, string email)
    {
        await using var connection = new MySqlConnection(Db.AppConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new MySqlCommand($"""
            SELECT n.body FROM notifications n JOIN users u ON u.id = n.user_id
             WHERE n.case_id = {caseId} AND n.notification_type = '{Type}' AND u.email = @e ORDER BY n.id
            """, connection);
        command.Parameters.AddWithValue("@e", email);
        var bodies = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            bodies.Add(reader.GetString(0));
        }

        return bodies;
    }

    private async Task<int> CountAll(long caseId) =>
        Convert.ToInt32(await Scalar($"SELECT COUNT(*) FROM notifications WHERE case_id = {caseId} AND notification_type = '{Type}'"));

    private async Task<(long Id, Guid Public, string Code)> RegisteredDrCaseAsync(CaseSeed seed)
    {
        var (id, code) = await seed.AddOfficeCaseAsync(seed.OfficeDrId, "NOTE");
        await Scalar($"UPDATE cases SET lifecycle_status = 'REGISTERED' WHERE id = {id}");
        return (id, await PublicIdOf("cases", id), code);
    }

    private async Task AssignAsync(HttpClient client, (long Id, Guid Public, string Code) c, long primary, long? secondary = null)
    {
        var response = await client.PostAsJsonAsync($"/api/cases/{c.Public}/assignment", new
        {
            primaryUserPublicId = await PublicIdOf("users", primary),
            secondaryUserPublicId = secondary is { } s ? await PublicIdOf("users", s) : (Guid?)null,
            rowVersion = await RowVersion(c.Id),
        }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task<string> Expected(CaseSeed seed, string lawyerKey, long officeId, string code)
    {
        var name = (string)(await Scalar($"SELECT CONCAT(first_name, ' ', last_name) FROM users WHERE id = {seed.User(lawyerKey).Id}"))!;
        var office = (string)(await Scalar($"SELECT name FROM offices WHERE id = {officeId}"))!;
        return $"Kryetari i Zyrës Qendrore caktoi {name} ({office}) në çështjen {code}.";
    }

    [Fact]
    public async Task The_owning_head_is_told_once_per_lawyer_of_another_office_on_an_assignment()
    {
        await using var seed = await CaseSeed.CreateAsync(Db.AppConnectionString);
        var drHead = await seed.DrHeadAsync();
        await seed.GrantRoleAsync("drlawyer", "SECONDARY_LAWYER");
        var c = await RegisteredDrCaseAsync(seed);
        await using var factory = new AshApiFactory(Db);
        using var central = factory.CreateClient().AsUser("kryetar@ash.local");

        // avokat1 (TR) primary + drlawyer (DR) secondary: one notification, about avokat1 only
        await AssignAsync(central, c, seed.User("avokat1").Id, seed.User("drlawyer").Id);

        (await Bodies(c.Id, drHead)).ShouldBe([await Expected(seed, "avokat1", seed.OfficeTrId, c.Code)]);
        (await CountAll(c.Id)).ShouldBe(1); // nobody else: not the central head, not the lawyers
    }

    [Fact]
    public async Task The_own_offices_lawyer_or_a_local_head_sends_nothing()
    {
        await using var seed = await CaseSeed.CreateAsync(Db.AppConnectionString);
        var drHead = await seed.DrHeadAsync();
        await using var factory = new AshApiFactory(Db);

        // the central head assigns DR's own lawyer to a DR case
        var byCentral = await RegisteredDrCaseAsync(seed);
        using (var central = factory.CreateClient().AsUser("kryetar@ash.local"))
        {
            await AssignAsync(central, byCentral, seed.User("drlawyer").Id);
        }

        (await CountAll(byCentral.Id)).ShouldBe(0);

        // the DR Kryetar assigns their own lawyer
        var byLocal = await RegisteredDrCaseAsync(seed);
        using (var local = factory.CreateClient().AsUser(drHead))
        {
            await AssignAsync(local, byLocal, seed.User("drlawyer").Id);
        }

        (await CountAll(byLocal.Id)).ShouldBe(0);
    }

    [Fact]
    public async Task A_transfer_by_the_central_head_to_another_offices_lawyer_tells_the_owning_head()
    {
        await using var seed = await CaseSeed.CreateAsync(Db.AppConnectionString);
        var drHead = await seed.DrHeadAsync();
        var c = await RegisteredDrCaseAsync(seed);
        await using var factory = new AshApiFactory(Db);
        using var central = factory.CreateClient().AsUser("kryetar@ash.local");
        await AssignAsync(central, c, seed.User("drlawyer").Id);
        (await CountAll(c.Id)).ShouldBe(0);

        var response = await central.PostAsJsonAsync($"/api/cases/{c.Public}/transfer", new
        {
            newPrimaryUserPublicId = await PublicIdOf("users", seed.User("avokat1").Id),
            reason = "Ngarkesa e zyrës",
            rowVersion = await RowVersion(c.Id),
        }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));

        (await Bodies(c.Id, drHead)).ShouldBe([await Expected(seed, "avokat1", seed.OfficeTrId, c.Code)]);
    }
}
