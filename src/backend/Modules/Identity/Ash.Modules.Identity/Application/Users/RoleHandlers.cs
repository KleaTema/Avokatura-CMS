using Ash.Modules.Cases.Contracts;
using Ash.Modules.Identity.Application.Offices;
using Ash.Modules.Identity.Infrastructure;
using Ash.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;

namespace Ash.Modules.Identity.Application.Users;

public sealed record RoleRequest(string Role);

public sealed class GrantRoleHandler(IdentityDbContext db, UserAdminSupport support)
{
    public async Task<Result<UserResponse>> Handle(Guid publicId, string role, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.PublicId == publicId, ct);
        if (user is null)
        {
            return Error.NotFound("user.not_found", "Përdoruesi nuk u gjet.");
        }

        var roleId = await support.FindRoleIdAsync(role, ct);
        if (roleId is null)
        {
            return Error.Validation("user.role_unknown", $"Roli {role} nuk ekziston.");
        }

        var roleError = UserAdminSupport.ValidateRole(role, user.InstitutionId is not null);
        if (roleError is not null)
        {
            return roleError;
        }

        var before = await support.RoleCodesAsync(user.Id, ct);
        if (!before.Contains(role))
        {
            if (UserAdminSupport.ValidateRoleSet([.. before, role], await support.OfficeTypeAsync(user.OfficeId, ct)) is { } setError)
            {
                return setError;
            }

            db.UserRoles.Add(new UserRoleRecord { UserId = user.Id, RoleId = roleId.Value, GrantedBy = (uint)support.Actor.UserId });
            await db.SaveChangesAsync(ct);
            var after = await support.RoleCodesAsync(user.Id, ct);
            support.AuditChange(user.Id, "ROLE_GRANTED", new { Roles = before }, new { Roles = after });
            support.InvalidateAccess(user.Id);
        }

        return await support.ToResponseAsync(user, ct);
    }
}

public sealed class RevokeRoleHandler(IdentityDbContext db, UserAdminSupport support, ICaseAssignmentCounts counts)
{
    /// <summary>The system lawyer roles and the case position each one gives (task 053i).</summary>
    private static readonly Dictionary<string, (string CaseRole, string Text)> LawyerPositions = new()
    {
        ["STATE_LAWYER"] = ("PRIMARY_LAWYER", "avokat primar"),
        ["SECONDARY_LAWYER"] = ("SECONDARY_LAWYER", "avokat sekondar"),
    };

    public async Task<Result<UserResponse>> Handle(Guid publicId, string role, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.PublicId == publicId, ct);
        if (user is null)
        {
            return Error.NotFound("user.not_found", "Përdoruesi nuk u gjet.");
        }

        var roleId = await support.FindRoleIdAsync(role, ct);
        if (roleId is null)
        {
            return Error.Validation("user.role_unknown", $"Roli {role} nuk ekziston.");
        }

        if (role == UserAdminSupport.AdminRole)
        {
            if (user.Id == support.Actor.UserId)
            {
                return Error.Validation("user.cannot_remove_own_admin", "Nuk mund ta hiqni vetes rolin ADMIN.");
            }

            var admins = await support.LockActiveAdminsAsync(ct);
            if (admins.Count == 1 && admins[0] == user.Id)
            {
                return Error.Validation("user.last_admin", "Nuk mund të hiqet roli i administratorit të fundit aktiv.");
            }
        }

        if (role == OfficeAdminSupport.HeadRole)
        {
            var headError = await support.HeadOfOfficeErrorAsync(user.Id, ct);
            if (headError is not null)
            {
                return headError;
            }
        }

        // task 053i: a lawyer role is not removed while its position is held on open cases — transfer first
        if (LawyerPositions.TryGetValue(role, out var position))
        {
            var held = await counts.CountOpenPositionsAsync(user.Id, position.CaseRole, ct);
            if (held > 0)
            {
                return Error.Validation("user.role_in_use",
                    $"Ky përdorues është {position.Text} në {held} çështje të hapura. Transferojini fillimisht te një avokat tjetër.");
            }
        }

        var before = await support.RoleCodesAsync(user.Id, ct);
        var link = await db.UserRoles.SingleOrDefaultAsync(x => x.UserId == user.Id && x.RoleId == roleId.Value, ct);
        if (link is not null)
        {
            db.UserRoles.Remove(link);
            await db.SaveChangesAsync(ct);
            var after = await support.RoleCodesAsync(user.Id, ct);
            support.AuditChange(user.Id, "ROLE_REVOKED", new { Roles = before }, new { Roles = after });
            support.InvalidateAccess(user.Id);
        }

        return await support.ToResponseAsync(user, ct);
    }
}
