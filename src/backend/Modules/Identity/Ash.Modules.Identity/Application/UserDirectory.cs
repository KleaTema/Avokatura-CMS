using Ash.Modules.Identity.Contracts;
using Ash.Modules.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ash.Modules.Identity.Application;

public sealed class UserDirectory(IdentityDbContext db) : IUserDirectory
{
    public async Task<UserSummary?> GetUser(Guid publicId, CancellationToken ct = default)
    {
        var rows = await Summaries().Where(x => x.User.PublicId == publicId).ToListAsync(ct);
        return rows.Select(ToSummary).SingleOrDefault();
    }

    public async Task<IReadOnlyDictionary<long, Guid>> GetPublicIdsAsync(IReadOnlyCollection<long> userIds, CancellationToken ct = default)
    {
        if (userIds.Count == 0)
        {
            return new Dictionary<long, Guid>();
        }

        var ids = userIds.Select(id => (uint)id).ToList();
        return await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .ToDictionaryAsync(u => (long)u.Id, u => u.PublicId, ct);
    }

    public async Task<IReadOnlyDictionary<Guid, long>> GetIdsAsync(IReadOnlyCollection<Guid> publicIds, CancellationToken ct = default)
    {
        if (publicIds.Count == 0)
        {
            return new Dictionary<Guid, long>();
        }

        var ids = publicIds.ToList();
        return await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.PublicId))
            .ToDictionaryAsync(u => u.PublicId, u => (long)u.Id, ct);
    }

    public async Task<IReadOnlyDictionary<long, string>> GetNamesAsync(IReadOnlyCollection<long> userIds, CancellationToken ct = default)
    {
        if (userIds.Count == 0)
        {
            return new Dictionary<long, string>();
        }

        var ids = userIds.Select(id => (uint)id).ToList();
        return await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .ToDictionaryAsync(u => (long)u.Id, u => u.FirstName + " " + u.LastName, ct);
    }

    public async Task<IReadOnlyDictionary<long, UserRef>> GetRefsAsync(IReadOnlyCollection<long> userIds, CancellationToken ct = default)
    {
        if (userIds.Count == 0)
        {
            return new Dictionary<long, UserRef>();
        }

        var ids = userIds.Select(id => (uint)id).Distinct().ToList();
        var rows = await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.PublicId, u.FirstName, u.LastName, u.InstitutionId })
            .ToListAsync(ct);
        return rows.ToDictionary(u => (long)u.Id,
            u => new UserRef(u.PublicId, u.FirstName + " " + u.LastName, u.InstitutionId is { } i ? i : null));
    }

    public async Task<IReadOnlyDictionary<long, long>> GetOfficeIdsAsync(IReadOnlyCollection<long> userIds, CancellationToken ct = default)
    {
        if (userIds.Count == 0)
        {
            return new Dictionary<long, long>();
        }

        var ids = userIds.Select(id => (uint)id).Distinct().ToList();
        var rows = await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id) && u.OfficeId != null)
            .Select(u => new { u.Id, u.OfficeId })
            .ToListAsync(ct);
        return rows.ToDictionary(u => (long)u.Id, u => (long)u.OfficeId!.Value);
    }

    public async Task<IReadOnlyList<UserState>> GetStatesAsync(
        IReadOnlyCollection<long> userIds, IReadOnlyCollection<Guid> publicIds, CancellationToken ct = default)
    {
        if (userIds.Count == 0 && publicIds.Count == 0)
        {
            return [];
        }

        var ids = userIds.Select(id => (uint)id).Distinct().ToList();
        var publics = publicIds.Distinct().ToList();
        var rows = await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id) || publics.Contains(u.PublicId))
            .Select(u => new { u.Id, u.PublicId, u.FirstName, u.LastName, u.IsActive })
            .ToListAsync(ct);
        return rows.Select(u => new UserState(u.Id, u.PublicId, u.FirstName + " " + u.LastName, u.IsActive)).ToList();
    }

    public async Task<IReadOnlyList<OfficeUser>> GetOfficeUsersByRoleAsync(long officeId, string roleCode, CancellationToken ct = default)
    {
        var office = (ushort)officeId;
        var rows = await (
                from u in db.Users.AsNoTracking()
                where u.IsActive && u.OfficeId == office
                where db.UserRoles.Any(ur => ur.UserId == u.Id
                                             && db.Roles.Any(r => r.Id == ur.RoleId && r.Code == roleCode))
                select new { u.Id, u.PublicId, u.FirstName, u.LastName })
            .ToListAsync(ct);
        return rows.Select(u => new OfficeUser(u.Id, u.PublicId, u.FirstName, u.LastName)).ToList();
    }

    public async Task<IReadOnlyList<OfficeContact>> GetOfficeContactsByRoleAsync(long officeId, string roleCode, CancellationToken ct = default)
    {
        var office = (ushort)officeId;
        var rows = await (
                from u in db.Users.AsNoTracking()
                where u.IsActive && u.OfficeId == office
                where db.UserRoles.Any(ur => ur.UserId == u.Id
                                             && db.Roles.Any(r => r.Id == ur.RoleId && r.Code == roleCode))
                orderby u.Id
                select new { u.Id, u.PublicId, u.FirstName, u.LastName, u.Email })
            .ToListAsync(ct);
        return rows.Select(u => new OfficeContact(u.Id, u.PublicId, $"{u.FirstName} {u.LastName}", u.Email)).ToList();
    }

    public async Task<IReadOnlyList<RoleUser>> GetUsersByRoleAsync(string roleCode, CancellationToken ct = default)
    {
        var rows = await (
                from u in db.Users.AsNoTracking()
                where u.IsActive
                where db.UserRoles.Any(ur => ur.UserId == u.Id
                                             && db.Roles.Any(r => r.Id == ur.RoleId && r.Code == roleCode))
                select new { u.Id, u.PublicId, u.FirstName, u.LastName, u.OfficeId })
            .ToListAsync(ct);
        return rows.Select(u => new RoleUser(u.Id, u.PublicId, $"{u.FirstName} {u.LastName}", u.OfficeId)).ToList();
    }

    public async Task<IReadOnlyList<RoleUser>> GetUsersWithPermissionAsync(string permissionCode, CancellationToken ct = default)
    {
        var ids = await db.Database.SqlQuery<uint>($"""
            SELECT DISTINCT ur.user_id AS Value FROM user_roles ur
            JOIN role_permissions rp ON rp.role_id = ur.role_id
            JOIN permissions p ON p.id = rp.permission_id
            WHERE p.code = {permissionCode} AND p.scope = 'SYSTEM'
            """).ToListAsync(ct);
        var rows = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && ids.Contains(u.Id))
            .Select(u => new { u.Id, u.PublicId, u.FirstName, u.LastName, u.OfficeId })
            .ToListAsync(ct);
        return rows.Select(u => new RoleUser(u.Id, u.PublicId, $"{u.FirstName} {u.LastName}", u.OfficeId)).ToList();
    }

    public async Task<bool> HasPermissionAsync(long userId, string permissionCode, CancellationToken ct = default)
    {
        var id = (uint)userId;
        return (await db.Database.SqlQuery<int>($"""
            SELECT COUNT(*) AS Value FROM user_roles ur
            JOIN role_permissions rp ON rp.role_id = ur.role_id
            JOIN permissions p ON p.id = rp.permission_id
            WHERE ur.user_id = {id} AND p.code = {permissionCode} AND p.scope = 'SYSTEM'
            """).SingleAsync(ct)) > 0;
    }

    public async Task<IReadOnlyList<OfficeUser>> GetInstitutionUsersByRoleAsync(
        long institutionId, string roleCode, CancellationToken ct = default)
    {
        var institution = (uint)institutionId;
        var rows = await (
                from u in db.Users.AsNoTracking()
                where u.IsActive && u.InstitutionId == institution
                where db.UserRoles.Any(ur => ur.UserId == u.Id
                                             && db.Roles.Any(r => r.Id == ur.RoleId && r.Code == roleCode))
                select new { u.Id, u.PublicId, u.FirstName, u.LastName })
            .ToListAsync(ct);
        return rows.Select(u => new OfficeUser(u.Id, u.PublicId, u.FirstName, u.LastName)).ToList();
    }

    public async Task<IReadOnlyList<UserSummary>> FindUsers(string? query, string? role, CancellationToken ct = default)
    {
        var users = Summaries();
        if (!string.IsNullOrWhiteSpace(query))
        {
            var text = query.Trim();
            users = users.Where(x => x.User.FirstName.Contains(text) || x.User.LastName.Contains(text) || x.User.Email.Contains(text));
        }

        if (!string.IsNullOrWhiteSpace(role))
        {
            var userIds = await db.Database
                .SqlQuery<uint>($"""
                    SELECT ur.user_id AS Value FROM user_roles ur
                    JOIN roles r ON r.id = ur.role_id WHERE r.code = {role}
                    """)
                .ToListAsync(ct);
            users = users.Where(x => userIds.Contains(x.User.Id));
        }

        var rows = await users.OrderBy(x => x.User.LastName).ThenBy(x => x.User.FirstName).Take(100).ToListAsync(ct);
        return rows.Select(ToSummary).ToList();
    }

    private IQueryable<UserWithOrg> Summaries() =>
        from u in db.Users.AsNoTracking()
        where u.IsActive
        join o in db.Offices.AsNoTracking() on u.OfficeId equals (ushort?)o.Id into offices
        from o in offices.DefaultIfEmpty()
        join i in db.Institutions.AsNoTracking() on u.InstitutionId equals (uint?)i.Id into institutions
        from i in institutions.DefaultIfEmpty()
        select new UserWithOrg { User = u, Office = o, Institution = i };

    private static UserSummary ToSummary(UserWithOrg x) =>
        new(x.User.PublicId, x.User.FirstName, x.User.LastName, x.User.Email, x.Office?.PublicId, x.Institution?.PublicId);

    // an object initializer, not a constructor: EF can translate Where/OrderBy on its members
    private sealed class UserWithOrg
    {
        public required UserRecord User { get; init; }
        public OfficeRecord? Office { get; init; }
        public InstitutionRecord? Institution { get; init; }
    }
}
