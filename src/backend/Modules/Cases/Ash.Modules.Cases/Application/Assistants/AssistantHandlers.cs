using Ash.Modules.Audit.Contracts;
using Ash.Modules.Cases.Application.AssignLawyers;
using Ash.Modules.Cases.Application.UpdateCaseData;
using Ash.Modules.Cases.Contracts;
using Ash.Modules.Cases.Contracts.Events;
using Ash.Modules.Cases.Infrastructure;
using Ash.Modules.Identity.Contracts;
using Ash.SharedKernel.Events;
using Ash.SharedKernel.Identity;
using Ash.SharedKernel.Results;
using Ash.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;
using MySql.Data.MySqlClient;

namespace Ash.Modules.Cases.Application.Assistants;

/// <summary>
/// Legal assistants of a case (task 053q, client correction of 20.11.2026; as task 026): a legal assistant is a user
/// with the LEGAL_ASSISTANT role of an office; the PRIMARY LAWYER of the case (assistant.manage, a CASE permission of
/// the PRIMARY_LAWYER profile, script 036) picks among the active assistants of the case's office. Several per case.
/// No automatic rule: an assistant sees exactly the cases they were added to. On a transfer they stay on the case
/// (the new primary may remove them). Adding or removing is the lawyer organising the team, not data entry:
/// FirstDataEntry is not called.
/// </summary>
internal static class AssistantRules
{
    public const string Permission = "assistant.manage";
    public const string Role = "LEGAL_ASSISTANT";

    public static Error AlreadyOnCase() =>
        Error.ValidationFields(AssistantValidator.InvalidMessage, new Dictionary<string, string[]>
        {
            ["userPublicId"] = ["Ky përdorues ka tashmë një rol në këtë çështje."]
        });

    public static Error NotAssistant() =>
        Error.NotFound("assistant.not_found", "Ky përdorues nuk është ndihmës ligjor në këtë çështje.");

    /// <summary>The users with a current role in the case (any role), by internal id.</summary>
    public static async Task<HashSet<long>> OnCaseAsync(CasesDbContext db, ulong caseId, CancellationToken ct) =>
        (await db.CaseAssignments.AsNoTracking()
            .Where(a => a.CaseId == caseId && a.EndedAt == null)
            .Select(a => a.UserId)
            .ToListAsync(ct))
        .Select(id => (long)id)
        .ToHashSet();

    /// <summary>
    /// The office the assistants come from: the current PRIMARY lawyer's (change request 11.12.2026 — a lawyer of
    /// another office brings the own office's assistants); the case's office while it has no primary.
    /// </summary>
    public static async Task<long> OfficeAsync(CasesDbContext db, IUserDirectory users, ulong caseId, ushort caseOfficeId, CancellationToken ct)
    {
        var primary = await db.CaseAssignments.AsNoTracking()
            .Where(a => a.CaseId == caseId && a.EndedAt == null && a.CaseRole == CaseAssignmentRow.PrimaryLawyer)
            .Select(a => (long?)a.UserId)
            .FirstOrDefaultAsync(ct);
        return primary is { } id && (await users.GetOfficeIdsAsync([id], ct)).TryGetValue(id, out var office)
            ? office
            : caseOfficeId;
    }
}

/// <summary>
/// GET assignable-assistants: active LEGAL_ASSISTANTs of the primary lawyer's office who have no current role in this case,
/// with how many open cases each assists (one grouped query), least loaded first, then by name.
/// </summary>
internal sealed class AssignableAssistantsHandler(CasesDbContext db, ICaseAccessService access, IUserDirectory users)
{
    public async Task<Result<IReadOnlyList<AssignableAssistant>>> Handle(Guid casePublicId, CancellationToken ct)
    {
        var c = await db.Cases.AsNoTracking()
            .Where(x => x.PublicId == casePublicId)
            .Select(x => new { x.Id, x.OfficeId })
            .SingleOrDefaultAsync(ct);
        if (c is null || !await access.CanViewAsync((long)c.Id, ct))
        {
            return AssignLawyersHandler.NotFound();
        }

        if (!(await access.GetEffectivePermissionsAsync((long)c.Id, ct)).Contains(AssistantRules.Permission))
        {
            return AssignLawyersHandler.Forbidden();
        }

        var onCase = await AssistantRules.OnCaseAsync(db, c.Id, ct);
        var candidates = (await users.GetOfficeUsersByRoleAsync(
            await AssistantRules.OfficeAsync(db, users, c.Id, c.OfficeId, ct), AssistantRules.Role, ct))
            .Where(u => !onCase.Contains(u.Id))
            .ToList();

        var ids = candidates.Select(u => (uint)u.Id).ToList();
        var workload = await (
                from a in db.CaseAssignments.AsNoTracking()
                join x in db.Cases.AsNoTracking() on a.CaseId equals x.Id
                where a.EndedAt == null && a.CaseRole == CaseAssignmentRow.LegalAssistant && ids.Contains(a.UserId)
                      && x.LifecycleStatus != Case.Closed
                group a by a.UserId into g
                select new { UserId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(r => (long)r.UserId, r => r.Count, ct);

        return candidates
            .Select(u => new AssignableAssistant(u.PublicId, u.FullName, workload.GetValueOrDefault(u.Id)))
            .OrderBy(x => x.ActiveAssignments)
            .ThenBy(x => x.FullName, OfficeLawyers.NameOrder)
            .ToList();
    }
}

/// <summary>
/// POST assistants: the user must be an active LEGAL_ASSISTANT of the primary lawyer's office without a current role in this
/// case (checked before the unique key; a parallel request that went first → 409). ASSISTANT_ADDED, AssistantAssigned
/// (the assistant is notified, the chat follows).
/// </summary>
internal sealed class AddAssistantHandler(
    CasesDbContext db, CaseDataGate gate, IUserDirectory users, IHistoryWriter history, IAuditLog audit,
    IEventPublisher events, ICurrentUser user, IClock clock)
{
    public async Task<Result<AssistantChangeResponse>> Handle(Guid casePublicId, AddAssistantRequest req, CancellationToken ct)
    {
        var invalid = AssistantValidator.ValidateAdd(req);
        if (invalid is not null)
        {
            return invalid;
        }

        var found = await gate.ForChangeAsync(casePublicId, req.RowVersion!.Value, [AssistantRules.Permission], ct);
        if (found.IsFailure)
        {
            return found.Error!;
        }

        var c = found.Value;
        var userId = (await users.GetIdsAsync([req.UserPublicId!.Value], ct)).GetValueOrDefault(req.UserPublicId.Value);
        if (userId != 0 && (await AssistantRules.OnCaseAsync(db, c.Id, ct)).Contains(userId))
        {
            return AssistantRules.AlreadyOnCase();
        }

        var assistant = (await users.GetOfficeUsersByRoleAsync(
            await AssistantRules.OfficeAsync(db, users, c.Id, c.OfficeId, ct), AssistantRules.Role, ct))
            .FirstOrDefault(u => u.PublicId == req.UserPublicId);
        if (assistant is null)
        {
            return Error.ValidationFields(AssistantValidator.InvalidMessage, new Dictionary<string, string[]>
            {
                ["userPublicId"] = ["Ky përdorues nuk mund të shtohet si ndihmës ligjor në këtë çështje."]
            });
        }

        db.CaseAssignments.Add(new CaseAssignmentRow
        {
            CaseId = c.Id,
            UserId = (uint)assistant.Id,
            CaseRole = CaseAssignmentRow.LegalAssistant,
            AssignedBy = (uint)user.UserId,
            AssignedAt = clock.UtcNow
        });
        history.Add((long)c.DossierId, (long)c.Id, HistoryEventType.AssistantAdded,
            $"Ndihmësi ligjor u shtua: {assistant.FullName}.",
            @new: new { Name = assistant.FullName, UserPublicId = assistant.PublicId });

        Error? conflict;
        try
        {
            conflict = await gate.SaveAsync(c, ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is MySqlException m && AssignmentInsertConflict.IsSlotTaken(m.Number, m.Message))
        {
            conflict = Error.Conflict("assistant.already_on_case", "Ky përdorues ka tashmë një rol në këtë çështje.");
        }

        if (conflict is not null)
        {
            return conflict;
        }

        audit.Record(AuditActions.CaseUpdate, "CASE", (long)c.Id, (long)c.Id,
            details: new { Action = "ADD_ASSISTANT", UserPublicId = assistant.PublicId });
        await events.PublishAsync(new AssistantAssigned(c.PublicId, assistant.PublicId), ct);
        return new AssistantChangeResponse(c.RowVersion, new AssistantRef(assistant.PublicId, assistant.FullName));
    }
}

/// <summary>
/// DELETE assistants/{userPublicId}: the current LEGAL_ASSISTANT row is ENDED (ended_at, ended_by, REMOVED), never
/// deleted; the assistant loses access at once. ASSISTANT_REMOVED, AssistantRemoved (notified, chat follows).
/// </summary>
internal sealed class RemoveAssistantHandler(
    CasesDbContext db, CaseDataGate gate, IUserDirectory users, IHistoryWriter history, IAuditLog audit,
    IEventPublisher events, ICurrentUser user, IClock clock)
{
    public async Task<Result<AssistantChangeResponse>> Handle(
        Guid casePublicId, Guid assistantPublicId, uint? rowVersion, string? reason, CancellationToken ct)
    {
        var invalid = AssistantValidator.ValidateRemove(rowVersion, reason);
        if (invalid is not null)
        {
            return invalid;
        }

        var found = await gate.ForChangeAsync(casePublicId, rowVersion!.Value, [AssistantRules.Permission], ct);
        if (found.IsFailure)
        {
            return found.Error!;
        }

        var c = found.Value;
        var userId = (await users.GetIdsAsync([assistantPublicId], ct)).GetValueOrDefault(assistantPublicId);
        var row = userId == 0
            ? null
            : await db.CaseAssignments.SingleOrDefaultAsync(a => a.CaseId == c.Id && a.UserId == (uint)userId
                && a.CaseRole == CaseAssignmentRow.LegalAssistant && a.EndedAt == null, ct);
        if (row is null)
        {
            return AssistantRules.NotAssistant();
        }

        var name = (await users.GetRefsAsync([userId], ct))[userId].Name;
        row.EndedAt = clock.UtcNow;
        row.EndedBy = (uint)user.UserId;
        // feedback 26.11.2026 item 1: the primary's removal is an undo — REVOKED, with the reason
        var text = reason!.Trim();
        row.EndReason = CaseAssignmentRow.Revoked;
        row.EndNote = text;
        history.Add((long)c.DossierId, (long)c.Id, HistoryEventType.AssistantRemoved,
            $"Ndihmësi ligjor u hoq: {name}. Arsyeja: {text}",
            old: new { Name = name, UserPublicId = assistantPublicId }, @new: new { Reason = text });
        if (await gate.SaveAsync(c, ct) is { } conflict)
        {
            return conflict;
        }

        audit.Record(AuditActions.CaseUpdate, "CASE", (long)c.Id, (long)c.Id,
            details: new { Action = "REMOVE_ASSISTANT", UserPublicId = assistantPublicId, Reason = text });
        await events.PublishAsync(new AssistantRemoved(c.PublicId, assistantPublicId, text), ct);
        return new AssistantChangeResponse(c.RowVersion, new AssistantRef(assistantPublicId, name));
    }
}
