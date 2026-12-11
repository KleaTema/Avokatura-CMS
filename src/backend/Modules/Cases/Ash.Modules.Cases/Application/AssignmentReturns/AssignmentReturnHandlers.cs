using Ash.Modules.Audit.Contracts;
using Ash.Modules.Cases.Application.AssignLawyers;
using Ash.Modules.Cases.Application.DelegateCase;
using Ash.Modules.Cases.Application.RegisterCase;
using Ash.Modules.Cases.Application.UpdateCaseData;
using Ash.Modules.Cases.Contracts;
using Ash.Modules.Cases.Contracts.Events;
using Ash.Modules.Cases.Infrastructure;
using Ash.Modules.Cases.Infrastructure.Access;
using Ash.Modules.Identity.Contracts;
using Ash.SharedKernel.Events;
using Ash.SharedKernel.Identity;
using Ash.SharedKernel.Results;
using Ash.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;

namespace Ash.Modules.Cases.Application.AssignmentReturns;

/// <summary>POST …/revoke, …/return, …/return-to-registry, …/delegation/return: the reason (1–500) and the row version.</summary>
public sealed record UndoRequest(string? Reason, uint? RowVersion);

/// <summary>POST /api/cases/{id}/office: the Protokoll corrects the office of a case the Kryetar returned.</summary>
public sealed record ChangeOfficeRequest(Guid? OfficePublicId, uint? RowVersion);

/// <summary>The answer of every undo / return: the case's new row version and status.</summary>
public sealed record UndoResponse(uint RowVersion, string Status);

/// <summary>
/// Client feedback 26.11.2026, item 1 — the shared rules: the reason is required (1–500 characters) and is stored on
/// the ended row (end_note) and in the history; never on a CLOSED level or an archived dossier (CaseDataGate: 409);
/// a stale rowVersion → 409. Who may do what is decided by CaseAccessService (AddUndoActionsAsync) only.
/// </summary>
internal static class UndoRules
{
    public const int MaxReason = 500;
    public const string InvalidMessage = "Të dhënat nuk janë të vlefshme.";

    public static Error? Validate(string? reason, uint? rowVersion)
    {
        var errors = new FieldErrors();
        var text = reason?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            errors.Add("reason", "Arsyeja është e detyrueshme.");
        }
        else if (text.Length > MaxReason)
        {
            errors.Add("reason", $"Arsyeja mund të ketë deri në {MaxReason} karaktere.");
        }

        if (rowVersion is null)
        {
            errors.Add("rowVersion", "Versioni i çështjes është i detyrueshëm.");
        }

        return errors.Any ? errors.ToError(InvalidMessage) : null;
    }

    public static Error NoAssignment() => Error.Conflict("assignment.not_found", "Ky caktim nuk ekziston më në çështje.");

    public static string RoleName(string caseRole) => caseRole switch
    {
        CaseAssignmentRow.PrimaryLawyer => "avokat primar",
        CaseAssignmentRow.SecondaryLawyer => "avokat sekondar",
        CaseAssignmentRow.LegalAssistant => "ndihmës ligjor",
        _ => caseRole,
    };

    public static string Kind(string caseRole) => caseRole switch
    {
        CaseAssignmentRow.PrimaryLawyer => AssignmentUndone.Primary,
        CaseAssignmentRow.SecondaryLawyer => AssignmentUndone.Secondary,
        _ => AssignmentUndone.Assistant,
    };

    /// <summary>The office's current Kryetar (null when the office has none).</summary>
    public static async Task<Guid?> HeadOfAsync(IOfficeDirectory offices, ushort officeId, CancellationToken ct) =>
        (await offices.GetRoutingAsync(officeId, ct))?.Head is { IsActive: true } head ? head.PublicId : null;
}

/// <summary>
/// POST /api/cases/{id}/assignment/{primary|secondary}/revoke — "Anulo caktimin" (assignment.revoke, the Kryetar): the
/// current primary / secondary row is ENDED (REVOKED, the reason); without a primary the case is REGISTERED again ("Pa
/// avokat") — the secondary and the assistants stay until a new primary is assigned. ASSIGNMENT_REVOKED; the lawyer is
/// notified.
/// </summary>
internal sealed class RevokeLawyerHandler(
    CasesDbContext db, CaseDataGate gate, IUserDirectory users, IHistoryWriter history, IAuditLog audit,
    IEventPublisher events, ICurrentUser user, IClock clock, ICaseAccessService access)
{
    public async Task<Result<UndoResponse>> Handle(Guid casePublicId, string caseRole, UndoRequest req, CancellationToken ct)
    {
        if (UndoRules.Validate(req.Reason, req.RowVersion) is { } invalid)
        {
            return invalid;
        }

        var found = await gate.ForChangeAsync(casePublicId, req.RowVersion!.Value, [CaseAccessService.RevokeAssignmentPermission], ct);
        if (found.IsFailure)
        {
            return found.Error!;
        }

        var c = found.Value;
        var row = await db.CaseAssignments.SingleOrDefaultAsync(a => a.CaseId == c.Id && a.CaseRole == caseRole && a.EndedAt == null, ct);
        if (row is null)
        {
            return UndoRules.NoAssignment();
        }

        // change request 11.12.2026: a lawyer of another office — only the Kryetar i Zyrës Qendrore revokes
        if ((await access.GetCentrallyManagedRolesAsync((long)c.Id, ct)).Contains(caseRole))
        {
            return Error.Forbidden("assignment.central_only", CaseAccessService.CentralOnlyMessage);
        }

        var reason = req.Reason!.Trim();
        var refs = await users.GetRefsAsync([row.UserId, user.UserId], ct);
        var lawyer = refs[row.UserId];
        var actor = refs[user.UserId];
        row.EndedAt = clock.UtcNow;
        row.EndedBy = (uint)user.UserId;
        row.EndReason = CaseAssignmentRow.Revoked;
        row.EndNote = reason;
        var oldStatus = c.LifecycleStatus;
        if (caseRole == CaseAssignmentRow.PrimaryLawyer)
        {
            c.LifecycleStatus = Case.Registered;
        }

        history.Add((long)c.DossierId, (long)c.Id, HistoryEventType.AssignmentRevoked,
            $"{actor.Name} anuloi caktimin e {lawyer.Name} si {UndoRules.RoleName(caseRole)}: {reason}",
            old: new { Role = caseRole, lawyer.Name, UserPublicId = lawyer.PublicId, Status = oldStatus },
            @new: new { Reason = reason, Status = c.LifecycleStatus });
        if (await gate.SaveAsync(c, ct) is { } conflict)
        {
            return conflict;
        }

        audit.Record(AuditActions.CaseUpdate, "CASE", (long)c.Id, (long)c.Id,
            details: new { Action = "REVOKE_ASSIGNMENT", Role = caseRole, UserPublicId = lawyer.PublicId, Reason = reason });
        await events.PublishAsync(new AssignmentUndone(c.PublicId, UndoRules.Kind(caseRole), false, actor.Name, reason, [lawyer.PublicId]), ct);
        return new UndoResponse(c.RowVersion, c.LifecycleStatus);
    }
}

/// <summary>
/// POST /api/cases/{id}/assignment/return — "Ktheje çështjen" (assignment.return): the user's own current primary /
/// secondary / assistant row is ENDED (RETURNED, the reason); the primary's return makes the case REGISTERED again.
/// ASSIGNMENT_RETURNED; the one who made the assignment and the office's Kryetar are notified (never the user).
/// </summary>
internal sealed class ReturnAssignmentHandler(
    CasesDbContext db, CaseDataGate gate, IUserDirectory users, IOfficeDirectory offices, IHistoryWriter history,
    IAuditLog audit, IEventPublisher events, ICurrentUser user, IClock clock)
{
    public async Task<Result<UndoResponse>> Handle(Guid casePublicId, UndoRequest req, CancellationToken ct)
    {
        if (UndoRules.Validate(req.Reason, req.RowVersion) is { } invalid)
        {
            return invalid;
        }

        var found = await gate.ForChangeAsync(casePublicId, req.RowVersion!.Value, [CaseAccessService.ReturnAssignmentPermission], ct);
        if (found.IsFailure)
        {
            return found.Error!;
        }

        var c = found.Value;
        var me = (uint)user.UserId;
        var row = await db.CaseAssignments.SingleOrDefaultAsync(a => a.CaseId == c.Id && a.UserId == me && a.EndedAt == null, ct);
        if (row is null || !CaseAccessService.ReturnableRoles.Contains(row.CaseRole))
        {
            return UndoRules.NoAssignment();
        }

        var reason = req.Reason!.Trim();
        var refs = await users.GetRefsAsync([row.AssignedBy, user.UserId], ct);
        var actor = refs[user.UserId];
        row.EndedAt = clock.UtcNow;
        row.EndedBy = me;
        row.EndReason = CaseAssignmentRow.Returned;
        row.EndNote = reason;
        var oldStatus = c.LifecycleStatus;
        if (row.CaseRole == CaseAssignmentRow.PrimaryLawyer)
        {
            c.LifecycleStatus = Case.Registered;
        }

        history.Add((long)c.DossierId, (long)c.Id, HistoryEventType.AssignmentReturned,
            $"{actor.Name} e ktheu çështjen ({UndoRules.RoleName(row.CaseRole)}): {reason}",
            old: new { Role = row.CaseRole, actor.Name, UserPublicId = actor.PublicId, Status = oldStatus },
            @new: new { Reason = reason, Status = c.LifecycleStatus });
        if (await gate.SaveAsync(c, ct) is { } conflict)
        {
            return conflict;
        }

        var recipients = new List<Guid> { refs[row.AssignedBy].PublicId };
        if (await UndoRules.HeadOfAsync(offices, c.OfficeId, ct) is { } head)
        {
            recipients.Add(head);
        }

        audit.Record(AuditActions.CaseUpdate, "CASE", (long)c.Id, (long)c.Id,
            details: new { Action = "RETURN_ASSIGNMENT", Role = row.CaseRole, Reason = reason });
        await events.PublishAsync(new AssignmentUndone(c.PublicId, UndoRules.Kind(row.CaseRole), true, actor.Name, reason,
            recipients.Distinct().ToList()), ct);
        return new UndoResponse(c.RowVersion, c.LifecycleStatus);
    }
}

/// <summary>
/// POST /api/cases/{id}/return-to-registry — "Ktheje te Protokolli" (case.return_to_registry, the office's Kryetar, a
/// REGISTERED case without a primary): the case is marked returned with the reason (cases.returned_to_registry_*),
/// stays REGISTERED and appears for the Protokoll who registered it and (change request 10.12.2026) every Protokoll
/// Qendror, who re-routes it. RETURNED_TO_REGISTRY; who is notified: see the end of Handle.
/// </summary>
internal sealed class ReturnToRegistryHandler(
    CaseDataGate gate, IUserDirectory users, IHistoryWriter history, IAuditLog audit, IEventPublisher events,
    ICurrentUser user, IClock clock)
{
    public async Task<Result<UndoResponse>> Handle(Guid casePublicId, UndoRequest req, CancellationToken ct)
    {
        if (UndoRules.Validate(req.Reason, req.RowVersion) is { } invalid)
        {
            return invalid;
        }

        var found = await gate.ForChangeAsync(casePublicId, req.RowVersion!.Value, [CaseAccessService.ReturnToRegistryPermission], ct);
        if (found.IsFailure)
        {
            return found.Error!;
        }

        var c = found.Value;
        var reason = req.Reason!.Trim();
        var refs = await users.GetRefsAsync([c.RegisteredBy, user.UserId], ct);
        var actor = refs[user.UserId];
        c.ReturnedToRegistryAt = clock.UtcNow;
        c.ReturnedToRegistryBy = (uint)user.UserId;
        c.ReturnNote = reason;
        history.Add((long)c.DossierId, (long)c.Id, HistoryEventType.ReturnedToRegistry,
            $"{actor.Name} e ktheu çështjen te Protokolli: {reason}", @new: new { Reason = reason });
        if (await gate.SaveAsync(c, ct) is { } conflict)
        {
            return conflict;
        }

        audit.Record(AuditActions.CaseUpdate, "CASE", (long)c.Id, (long)c.Id,
            details: new { Action = "RETURN_TO_REGISTRY", Reason = reason });
        // change request 10.12.2026: a Protokoll Qendror registrar re-routes it (as before); a Protokoll Vendor registrar
        // is told for information and every Protokoll Qendror (case.reroute_office) for the action
        var registrar = refs[c.RegisteredBy].PublicId;
        if (await users.HasPermissionAsync(c.RegisteredBy, CaseAccessService.OwnOfficeOnlyPermission, ct))
        {
            await events.PublishAsync(new AssignmentUndone(c.PublicId, AssignmentUndone.OfficeInfo, true, actor.Name, reason,
                [registrar]), ct);
            var reroute = (await users.GetUsersWithPermissionAsync(CaseAccessService.ReroutePermission, ct))
                .Where(u => u.Id != user.UserId && u.PublicId != registrar).Select(u => u.PublicId).ToList();
            if (reroute.Count > 0)
            {
                await events.PublishAsync(new AssignmentUndone(c.PublicId, AssignmentUndone.Office, true, actor.Name, reason,
                    reroute), ct);
            }
        }
        else
        {
            await events.PublishAsync(new AssignmentUndone(c.PublicId, AssignmentUndone.Office, true, actor.Name, reason,
                [registrar]), ct);
        }
        return new UndoResponse(c.RowVersion, c.LifecycleStatus);
    }
}

/// <summary>
/// POST /api/cases/{id}/office — "Ndrysho zyrën" (case.change_office, the Protokoll who registered a case the Kryetar
/// returned): the office is checked as at registration (active, with an active Kryetar), the level (and its dossier,
/// when this is its only level) move to it, the return mark is cleared. OFFICE_CHANGED and the audit row; the new
/// office's Kryetar is notified (CaseOfficeChanged).
/// </summary>
internal sealed class ChangeOfficeHandler(
    CasesDbContext db, CaseDataGate gate, CaseRegistrationSupport registration, IOfficeDirectory offices,
    IHistoryWriter history, IAuditLog audit, IEventPublisher events, IUserDirectory users, ICurrentUser user)
{
    public async Task<Result<UndoResponse>> Handle(Guid casePublicId, ChangeOfficeRequest req, CancellationToken ct)
    {
        var errors = new FieldErrors();
        if (req.OfficePublicId is null)
        {
            errors.Add("officePublicId", "Zyra është e detyrueshme.");
        }

        if (req.RowVersion is null)
        {
            errors.Add("rowVersion", "Versioni i çështjes është i detyrueshëm.");
        }

        if (errors.Any)
        {
            return errors.ToError(UndoRules.InvalidMessage);
        }

        var found = await gate.ForChangeAsync(casePublicId, req.RowVersion!.Value, [CaseAccessService.ChangeOfficePermission], ct);
        if (found.IsFailure)
        {
            return found.Error!;
        }

        var c = found.Value;
        var resolved = await registration.ResolveOfficeAsync(c.CourtId, req.OfficePublicId, ct);
        if (resolved.IsFailure)
        {
            return resolved.Error!;
        }

        var target = resolved.Value;
        if (target.Office.Id == c.OfficeId)
        {
            var same = new FieldErrors();
            same.Add("officePublicId", "Çështja është tashmë në këtë zyrë; zgjidhni zyrën e saktë.");
            return same.ToError(UndoRules.InvalidMessage);
        }

        var oldOffice = (await offices.GetByIdAsync(c.OfficeId, ct))?.Name;
        // change request 10.12.2026: the registrar and the Kryetar who returned it are told — never the re-routing user
        var returnedBy = c.ReturnedToRegistryBy is { } r ? (long?)r : null;
        var refs = await users.GetRefsAsync(new[] { (long)c.RegisteredBy, user.UserId }.Concat(returnedBy is { } rb ? [rb] : []).Distinct().ToList(), ct);
        var told = new[] { (long?)c.RegisteredBy, returnedBy }
            .Where(id => id is { } x && x != user.UserId && refs.ContainsKey(x))
            .Select(id => refs[id!.Value].PublicId).Distinct().ToList();
        c.OfficeId = (ushort)target.Office.Id;
        c.ReturnedToRegistryAt = null;
        c.ReturnedToRegistryBy = null;
        c.ReturnNote = null;
        if (!await db.Cases.AnyAsync(x => x.DossierId == c.DossierId && x.Id != c.Id, ct))
        {
            var dossier = await db.Dossiers.SingleAsync(d => d.Id == c.DossierId, ct);
            dossier.OfficeId = c.OfficeId;
        }

        history.Add((long)c.DossierId, (long)c.Id, HistoryEventType.OfficeChanged,
            $"Zyra u ndryshua: {oldOffice} → {target.Office.Name}.",
            old: new { Office = oldOffice }, @new: new { Office = target.Office.Name });
        if (await gate.SaveAsync(c, ct) is { } conflict)
        {
            return conflict;
        }

        audit.Record(AuditActions.CaseUpdate, "CASE", (long)c.Id, (long)c.Id,
            details: new { Action = "CHANGE_OFFICE", From = oldOffice, To = target.Office.Name });
        await events.PublishAsync(new CaseOfficeChanged(c.PublicId, target.Office.Id, target.Head.PublicId,
            refs[user.UserId].Name, target.Office.Name, told), ct);
        return new UndoResponse(c.RowVersion, c.LifecycleStatus);
    }
}

/// <summary>
/// POST /api/cases/{id}/delegation/return — "Ktheje delegimin" (delegation.return, "Institucioni me delegim"): the same
/// as the lawyer's cancel — the DELEGATED link is ENDED (RETURNED, the reason), the institution monitors the case
/// again, the category is cleared. DELEGATION_RETURNED; the lawyer who delegated it and the office's Kryetar are
/// notified (CaseUndelegated also tells the institution's other users and moves the chat).
/// </summary>
internal sealed class ReturnDelegationHandler(
    CasesDbContext db, CaseDataGate gate, IInstitutionDirectory institutions, IUserDirectory users, IOfficeDirectory offices,
    Reference.Contracts.IReferenceData reference, IHistoryWriter history, IAuditLog audit, IEventPublisher events,
    ICurrentUser user, IClock clock)
{
    public async Task<Result<UndoResponse>> Handle(Guid casePublicId, UndoRequest req, CancellationToken ct)
    {
        if (UndoRules.Validate(req.Reason, req.RowVersion) is { } invalid)
        {
            return invalid;
        }

        var found = await gate.ForChangeAsync(casePublicId, req.RowVersion!.Value, [CaseAccessService.ReturnDelegationPermission], ct,
            Delegation.OnlyActive);
        if (found.IsFailure)
        {
            return found.Error!;
        }

        var c = found.Value;
        var delegated = await db.CaseInstitutions.SingleOrDefaultAsync(
            l => l.CaseId == c.Id && l.EndedAt == null && l.LinkMode == CaseInstitution.Delegated, ct);
        if (delegated is null)
        {
            return Error.Conflict("case.not_delegated", "Çështja nuk është e deleguar.");
        }

        var reason = req.Reason!.Trim();
        var institution = (await institutions.GetByIdsAsync([delegated.InstitutionId], ct)).Single();
        // feedback 26.11.2026 item 4: a RELATIM case says "relatimin" — the same action
        var related = (await reference.ListCaseCategoriesAsync(ct)).FirstOrDefault(x => x.Id == c.CategoryId)?.Code == Delegation.RelatimCode;
        var refs = await users.GetRefsAsync([delegated.StartedBy, user.UserId], ct);
        var actor = refs[user.UserId];
        var now = clock.UtcNow;
        var me = (uint)user.UserId;
        try
        {
            delegated.EndedAt = now;
            delegated.EndedBy = me;
            delegated.EndReason = CaseAssignmentRow.Returned;
            delegated.EndNote = reason;
            await db.SaveChangesAsync(ct);
            db.CaseInstitutions.Add(new CaseInstitution
            {
                CaseId = c.Id,
                InstitutionId = delegated.InstitutionId,
                LinkMode = CaseInstitution.Monitoring,
                StartedAt = now,
                StartedBy = me
            });
            c.CategoryId = null;
            c.SubcategoryId = null;
            history.Add((long)c.DossierId, (long)c.Id, HistoryEventType.DelegationReturned,
                $"{actor.Name} ({institution.Name}) e ktheu {(related ? "relatimin" : "delegimin")}: {reason}",
                old: new { Institution = institution.Name, Mode = CaseInstitution.Delegated },
                @new: new { Institution = institution.Name, Mode = CaseInstitution.Monitoring, Reason = reason });
            if (await gate.SaveAsync(c, ct) is { } conflict)
            {
                return conflict;
            }
        }
        catch (DbUpdateException ex) when (Delegation.LinkSlotTaken(ex))
        {
            return AssignLawyersHandler.Changed();
        }

        var recipients = new List<Guid> { refs[delegated.StartedBy].PublicId };
        if (await UndoRules.HeadOfAsync(offices, c.OfficeId, ct) is { } head)
        {
            recipients.Add(head);
        }

        audit.Record(AuditActions.CaseUpdate, "CASE", (long)c.Id, (long)c.Id,
            details: new { Action = "RETURN_DELEGATION", InstitutionPublicId = institution.PublicId, Reason = reason });
        await events.PublishAsync(new CaseUndelegated(c.PublicId, institution.PublicId, null,
            related ? Delegation.RelatimCode : Delegation.DelegimCode), ct);
        await events.PublishAsync(new AssignmentUndone(c.PublicId, related ? AssignmentUndone.Relation : AssignmentUndone.Delegation, true,
            actor.Name, reason,
            recipients.Distinct().ToList()), ct);
        return new UndoResponse(c.RowVersion, c.LifecycleStatus);
    }
}
