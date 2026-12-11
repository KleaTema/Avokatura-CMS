namespace Ash.Modules.Identity.Contracts;

public sealed record UserSummary(
    Guid PublicId,
    string FirstName,
    string LastName,
    string Email,
    Guid? OfficePublicId,
    Guid? InstitutionPublicId);

/// <summary>
/// A user as another module shows them: public id and "First Last". InstitutionId is internal (only for matching
/// foreign keys, e.g. a jurist to the institution link), never sent out.
/// </summary>
public sealed record UserRef(Guid PublicId, string Name, long? InstitutionId);

/// <summary>A user with the internal id (foreign keys only), the public id, "First Last" and whether they are active.</summary>
public sealed record UserState(long Id, Guid PublicId, string Name, bool IsActive);

/// <summary>
/// A user of an office or an institution as another module needs it: the internal id only for foreign keys, never
/// sent out.
/// </summary>
public sealed record OfficeUser(long Id, Guid PublicId, string FirstName, string LastName)
{
    public string FullName => $"{FirstName} {LastName}";
}

/// <summary>An active user to notify and e-mail; the internal id only for foreign keys, never sent out.</summary>
public sealed record OfficeContact(long Id, Guid PublicId, string FullName, string Email);

/// <summary>An active user holding a role, with their office (internal id, for grouping only — never sent out).</summary>
public sealed record RoleUser(long Id, Guid PublicId, string FullName, long? OfficeId);

public interface IUserDirectory
{
    Task<UserSummary?> GetUser(Guid publicId, CancellationToken ct = default);

    /// <summary>Public ids of users known by internal id (other modules store internal ids in foreign keys).</summary>
    Task<IReadOnlyDictionary<long, Guid>> GetPublicIdsAsync(IReadOnlyCollection<long> userIds, CancellationToken ct = default);

    /// <summary>Internal ids of users known by public id (filters that arrive with a public id).</summary>
    Task<IReadOnlyDictionary<Guid, long>> GetIdsAsync(IReadOnlyCollection<Guid> publicIds, CancellationToken ct = default);

    /// <summary>"First Last" per internal user id, in one call (e.g. the primary lawyers of a list page).</summary>
    Task<IReadOnlyDictionary<long, string>> GetNamesAsync(IReadOnlyCollection<long> userIds, CancellationToken ct = default);

    /// <summary>Public id + name (+ institution) per internal user id, inactive users included, in one call.</summary>
    Task<IReadOnlyDictionary<long, UserRef>> GetRefsAsync(IReadOnlyCollection<long> userIds, CancellationToken ct = default);

    /// <summary>
    /// The current office (internal id) per internal user id, inactive users included; users without an office are
    /// missing (change request 11.12.2026: a lawyer's office can differ from the case's).
    /// </summary>
    Task<IReadOnlyDictionary<long, long>> GetOfficeIdsAsync(IReadOnlyCollection<long> userIds, CancellationToken ct = default);

    /// <summary>
    /// Users known by internal id or by public id (both lists in one query), with their active flag — e.g. the
    /// recipients of a notification (task 040: inactive users are skipped). Unknown ids are simply missing.
    /// </summary>
    Task<IReadOnlyList<UserState>> GetStatesAsync(
        IReadOnlyCollection<long> userIds, IReadOnlyCollection<Guid> publicIds, CancellationToken ct = default);

    /// <summary>Active users of the office that hold the role (e.g. the STATE_LAWYERs a case can be assigned to).</summary>
    Task<IReadOnlyList<OfficeUser>> GetOfficeUsersByRoleAsync(long officeId, string roleCode, CancellationToken ct = default);

    /// <summary>Active users of the office that hold the role, with their e-mail (task 053c: the Protokoll to tell).</summary>
    Task<IReadOnlyList<OfficeContact>> GetOfficeContactsByRoleAsync(long officeId, string roleCode, CancellationToken ct = default);

    /// <summary>Active users of every office that hold the role, in one query (e.g. all STATE_LAWYERs for a filter).</summary>
    Task<IReadOnlyList<RoleUser>> GetUsersByRoleAsync(string roleCode, CancellationToken ct = default);

    /// <summary>
    /// Active users holding a SYSTEM permission through any of their roles (change request 10.12.2026: every holder of
    /// case.reroute_office is told of a case returned by a Kryetar of a Protokoll Vendor's registration).
    /// </summary>
    Task<IReadOnlyList<RoleUser>> GetUsersWithPermissionAsync(string permissionCode, CancellationToken ct = default);

    /// <summary>Whether the user holds the SYSTEM permission through any of their roles (active or not).</summary>
    Task<bool> HasPermissionAsync(long userId, string permissionCode, CancellationToken ct = default);

    /// <summary>Active users of the institution that hold the role (e.g. its INSTITUTION_JURISTs).</summary>
    Task<IReadOnlyList<OfficeUser>> GetInstitutionUsersByRoleAsync(long institutionId, string roleCode, CancellationToken ct = default);

    /// <summary>Active users matching name/email text and, optionally, a role code.</summary>
    Task<IReadOnlyList<UserSummary>> FindUsers(string? query, string? role, CancellationToken ct = default);
}
