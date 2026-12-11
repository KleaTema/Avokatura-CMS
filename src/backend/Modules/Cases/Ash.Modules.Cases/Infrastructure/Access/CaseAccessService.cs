using Ash.Modules.Cases.Application.ArchiveDossier;
using Ash.Modules.Cases.Contracts;
using Ash.Modules.Documents.Contracts;
using Ash.Modules.Reference.Contracts;
using Ash.SharedKernel.Identity;
using Ash.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;

namespace Ash.Modules.Cases.Infrastructure.Access;

/// <summary>Scoped: one query per (user, case) per request, then answered from memory.</summary>
public sealed class CaseAccessService(
    CasesDbContext db, ICurrentUser user, IReferenceData reference, IDocumentService documents, Identity.Contracts.IUserDirectory users)
    : ICaseAccessService
{
    private readonly Dictionary<(long UserId, long CaseId), Task<CaseAccess>> _cache = [];

    public IQueryable<Case> ApplyScope(IQueryable<Case> cases) => CaseScopeQuery.Apply(cases, db, user);

    /// <summary>The scope plus the earlier levels of its dossiers (D2, task 053f) — what <see cref="CanViewAsync"/> opens.</summary>
    public IQueryable<Case> ApplyScopeWithEarlierLevels(IQueryable<Case> cases) => CaseScopeQuery.ApplyWithEarlierLevels(cases, db, user);

    public async Task<bool> CanViewAsync(long caseId, CancellationToken cancellationToken = default) =>
        (await GetAsync(caseId, cancellationToken)).CanView;

    public async Task<bool> HasAsync(long caseId, string permissionCode, CancellationToken cancellationToken = default)
    {
        var access = await GetAsync(caseId, cancellationToken);
        return access.CanView && access.Permissions.Contains(permissionCode);
    }

    public async Task RequireAsync(long caseId, string permissionCode, CancellationToken cancellationToken = default)
    {
        var access = await GetAsync(caseId, cancellationToken);
        if (!access.CanView)
        {
            throw new CaseAccessException(Error.NotFound("case.not_found", "Çështja nuk u gjet."));
        }

        if (!access.Permissions.Contains(permissionCode))
        {
            throw new CaseAccessException(Error.Forbidden("case.forbidden", "Nuk keni leje për këtë veprim."));
        }
    }

    public async Task<IReadOnlySet<string>> GetEffectivePermissionsAsync(long caseId, CancellationToken cancellationToken = default) =>
        (await GetAsync(caseId, cancellationToken)).Permissions;

    public async Task<IReadOnlyList<string>> GetCentrallyManagedRolesAsync(long caseId, CancellationToken cancellationToken = default) =>
        (await GetAsync(caseId, cancellationToken)).CentrallyManaged;

    /// <summary>
    /// "Kryetar i Zyrës Qendrore" message (change request 11.12.2026): a local Kryetar acting on an assignment of a
    /// lawyer of another office.
    /// </summary>
    public const string CentralOnlyMessage = "Ky caktim ndërzyrash menaxhohet nga Kryetari i Zyrës Qendrore.";

    public async Task<bool> IsDossierArchivedAsync(long caseId, CancellationToken cancellationToken = default) =>
        (await GetAsync(caseId, cancellationToken)).Archived;

    /// <inheritdoc/>
    public async Task<bool> CanViewDossierDocumentsAsync(long dossierId, CancellationToken cancellationToken = default)
    {
        var id = (ulong)dossierId;
        var levels = await db.Cases.AsNoTracking().Where(c => c.DossierId == id).Select(c => c.Id).ToListAsync(cancellationToken);
        foreach (var level in levels)
        {
            if (await CanViewAsync((long)level, cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Feedback 26.11.2026 item 6: "Roli juaj" — the user's current case roles (assignments, the delegated
    /// institution, the registrar), then the access basis (the office's Kryetar, the supervising Kryetar, the Monitor,
    /// the monitoring institution, the administrator; an earlier level seen read-only), in <see cref="CaseRoleCodes.Order"/>.
    /// </summary>
    public async Task<IReadOnlyList<string>> GetMyRolesAsync(long caseId, CancellationToken cancellationToken = default)
    {
        var access = await GetAsync(caseId, cancellationToken);
        if (!access.CanView)
        {
            return [];
        }

        if (access.ReadOnlyEarlierLevel)
        {
            return [CaseRoleCodes.EarlierLevel];
        }

        var id = (ulong)caseId;
        var userId = (uint)user.UserId;
        var c = await db.Cases.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.OfficeId, x.RegisteredBy }).SingleAsync(cancellationToken);
        var roles = new HashSet<string>();
        foreach (var role in await db.CaseAssignments.AsNoTracking()
                     .Where(a => a.CaseId == id && a.UserId == userId && a.EndedAt == null)
                     .Select(a => a.CaseRole).ToListAsync(cancellationToken))
        {
            roles.Add(role); // PRIMARY_LAWYER, SECONDARY_LAWYER, LEGAL_ASSISTANT, INSTITUTION_JURIST: the same codes
        }

        if (user.InstitutionId is { } institutionId)
        {
            var modes = await db.CaseInstitutions.AsNoTracking()
                .Where(l => l.CaseId == id && l.EndedAt == null && l.InstitutionId == (uint)institutionId)
                .Select(l => l.LinkMode).ToListAsync(cancellationToken);
            if (modes.Contains(CaseInstitution.Delegated) && user.Roles.Contains(CaseScopeSpec.InstitutionDelegate))
            {
                roles.Add(CaseRoleCodes.InstitutionDelegated);
            }

            if (modes.Contains(CaseInstitution.Monitoring) && user.Roles.Contains(InstitutionUserRole))
            {
                roles.Add(CaseRoleCodes.InstitutionMonitoring);
            }
        }

        if (c.RegisteredBy == userId && user.HasPermission(EditRegistrationPermission))
        {
            roles.Add(user.HasPermission(OwnOfficeOnlyPermission) ? CaseRoleCodes.RegistrarLocal : CaseRoleCodes.Registrar);
        }

        if (user.Roles.Contains(OfficeHeadRole) && user.OfficeId == c.OfficeId)
        {
            roles.Add(CaseRoleCodes.OfficeHead);
        }
        else if (user.IsCentralHead)
        {
            roles.Add(CaseRoleCodes.CentralHead);
        }
        else if (user.HasPermission(CaseScopeQuery.ViewSupervisedPermission)
                 && await db.Cases.Where(x => x.Id == id).AnyAsync(CaseScopeQuery.Supervised(db, user.UserId), cancellationToken))
        {
            roles.Add(CaseRoleCodes.SupervisingHead);
        }

        if (user.Roles.Contains(MonitorRole))
        {
            roles.Add(CaseRoleCodes.Monitor);
        }

        if (user.Roles.Contains(AdminRole))
        {
            roles.Add(CaseRoleCodes.Admin);
        }

        return CaseRoleCodes.Order.Where(roles.Contains).ToList();
    }

    private const string OfficeHeadRole = "OFFICE_HEAD";
    private const string MonitorRole = "MONITOR";
    private const string AdminRole = "ADMIN";
    private const string InstitutionUserRole = "INSTITUTION_USER";

    public const string LinkPreviousPermission = "case.link_previous";
    public const string ViewPermission = "case.view";
    public const string EditRegistrationPermission = "case.edit_registration";

    /// <summary>The institution user assigns its jurist — only where the user's institution has an active link.</summary>
    public const string AssignJuristPermission = "institution.assign_jurist";

    /// <summary>
    /// The registering office's Protokoll corrects the registration while the case waits for a lawyer: parties,
    /// and the judge and the object (typos, task 028).
    /// </summary>
    private static readonly string[] RegistrationDeskActions =
        [EditRegistrationPermission, "party.add", "party.edit", "party.delete", "case.change_judge", "case.change_object"];

    public const string DecisionRecordPermission = "decision.record";
    public const string DocumentUploadPermission = "document.upload";
    public const string CloseFinalPermission = "decision.close_final";

    /// <summary>
    /// What still applies to a CLOSED case, if the user holds it (the next level continues the work):
    /// - view, and the case chat (lawyers discuss the appeal after closing);
    /// - decision.record: complete the decision later (task 037 — the reasoned decision arrives, the appeal is filed,
    ///   it becomes final);
    /// - document.upload: ONLY the decision document (type VENDIM) — the upload handler refuses any other type on a
    ///   CLOSED case with 409 "Në një çështje të mbyllur ngarkohet vetëm vendimi.";
    /// - decision.close_final: archive the dossier (task 038) — further narrowed by ApplyStateRules to the latest level
    ///   with a final decision.
    /// Every other write action is off for a CLOSED case.
    /// </summary>
    public static readonly IReadOnlySet<string> ActionsAllowedWhenClosed = new HashSet<string>
    {
        ViewPermission,
        "chat.case",
        DecisionRecordPermission,
        DocumentUploadPermission,
        CloseFinalPermission,
    };

    /// <summary>The Kryetar of the case's office (system permissions held for their own office only).</summary>
    private static readonly string[] OfficeHeadActions = ["case.assign_lawyer", "case.transfer", "case.set_priority_any"];

    /// <summary>
    /// Client decision D1 (12.11.2026): the Kryetar records and completes the decision and archives on the cases of
    /// their office — the system permission decision.record_office (script 020) grants decision.record and
    /// decision.close_final there, also on a CLOSED level (completing the decision later, archiving) — and on the
    /// cases they supervise (task 053d). Never decided by the role name.
    /// </summary>
    public const string RecordDecisionOfficePermission = "decision.record_office";

    private static readonly string[] OfficeDecisionActions = [DecisionRecordPermission, CloseFinalPermission];

    public RegistrationLookupScope GetRegistrationLookupScope() =>
        // All offices of the country: confirmed by the client (Q1a; task 053j b: the Protokoll is a CENTRAL role). A
        // lookup of registration-level data only — never case.view (the full case page, documents, team, chat, history).
        // TODO(client-q-protokoll-full-view): whether the Protokoll should also open the full case page.
        user.HasPermission(LinkPreviousPermission) ? RegistrationLookupScope.AllOffices : RegistrationLookupScope.None;

    private Task<CaseAccess> GetAsync(long caseId, CancellationToken cancellationToken)
    {
        var key = (user.UserId, caseId);
        if (!_cache.TryGetValue(key, out var task))
        {
            task = LoadAsync(caseId, cancellationToken);
            _cache[key] = task;
        }

        return task;
    }

    private async Task<CaseAccess> LoadAsync(long caseId, CancellationToken cancellationToken)
    {
        var id = (ulong)caseId;
        var userId = (uint)user.UserId;

        var rows = await (
            from c in db.Cases.Where(c => c.Id == id)
            join p in db.CasePermissions.Where(p => p.UserId == userId) on c.Id equals p.CaseId into ps
            from p in ps.DefaultIfEmpty()
            select new
            {
                c.DossierId,
                c.LevelSeq,
                c.OfficeId,
                c.LifecycleStatus,
                c.RegisteredBy,
                c.CategoryId,
                c.ReturnedToRegistryAt,
                Archived = db.Dossiers.Any(d => d.Id == c.DossierId && d.ArchivedAt != null),
                HasProfile = db.CaseAccess.Any(a => a.UserId == userId && a.CaseId == c.Id),
                Permission = p == null ? null : p.PermissionCode
            }).ToListAsync(cancellationToken);

        if (rows.Count == 0)
        {
            return CaseAccess.None;
        }

        // Same rule as CaseScopeQuery.Apply, evaluated on the one loaded row.
        var first = rows[0];
        // task 053d: under the Kryetar's supervision — they act as on a case of their own office
        var supervised = user.HasPermission(CaseScopeQuery.ViewSupervisedPermission)
            && await db.Cases.Where(c => c.Id == id).AnyAsync(CaseScopeQuery.Supervised(db, user.UserId), cancellationToken);
        var canView = first.HasProfile
            || user.HasPermission(CaseScopeQuery.ViewAllPermission)
            || user.IsCentralHead
            || (user.HasPermission(CaseScopeQuery.ViewOfficePermission) && user.OfficeId == first.OfficeId)
            || supervised
            || (first.RegisteredBy == userId && first.LifecycleStatus == CaseScopeQuery.RegisteredStatus)
            // change request 10.12.2026: a returned case waits for a Protokoll Qendror to re-route it
            || (Reroutes && first.LifecycleStatus == CaseScopeQuery.RegisteredStatus && first.ReturnedToRegistryAt != null);

        if (!canView)
        {
            // client decision D2 (task 053f): whoever can view a LATER level of the dossier views this one completely,
            // read-only (case.view only). Never backwards: X/1 gives nothing on X/2. Own access (above) wins: the X/1
            // lawyer keeps X/1's rights even when also on X/2 (decision of 13.11.2026).
            return await ViewableLaterLevelAsync(first.DossierId, first.LevelSeq, cancellationToken)
                ? new CaseAccess(true, ViewOnlyPermissions, ReadOnlyEarlierLevel: true)
                : CaseAccess.None;
        }

        // an archived dossier is read-only on EVERY level: view only (ActionsAllowedWhenClosed does not apply)
        if (first.Archived)
        {
            return new CaseAccess(true, ArchivedPermissions, Archived: true);
        }

        // institution.assign_jurist acts only on cases its user's institution is linked to (task 027)
        var institutionLinked = user.InstitutionId is { } institutionId && user.HasPermission(AssignJuristPermission)
            && await db.CaseInstitutions.AnyAsync(
                // task 053k: "Institucioni" assigns the jurist on MONITORING cases only (a delegated case belongs to
                // "Institucioni me delegim")
                l => l.CaseId == id && l.EndedAt == null && l.InstitutionId == (uint)institutionId
                     && l.LinkMode == CaseInstitution.Monitoring, cancellationToken);

        // a DELEGIM / RELATIM category belongs to the delegation (task 027): is_delegation from the lookup table
        var delegatedCategory = first.CategoryId is { } categoryId
            && (await reference.ListCaseCategoriesAsync(cancellationToken)).Any(x => x.Id == categoryId && x.IsDelegation);

        var effective = Effective(rows.Select(r => r.Permission), first.OfficeId, first.LifecycleStatus, institutionLinked, supervised,
            first.RegisteredBy == userId);
        IReadOnlyList<string> centrallyManaged = [];
        if (first.LifecycleStatus != Case.Closed)
        {
            centrallyManaged = await AddUndoActionsAsync(effective, id, first.OfficeId, first.LifecycleStatus, first.RegisteredBy == userId,
                first.ReturnedToRegistryAt is not null, supervised, cancellationToken);
        }

        // archiving (task 038, client decision A): ArchiveRule — asked only of a user who would hold it
        var archivable = effective.Contains(CloseFinalPermission) && first.LifecycleStatus == Case.Closed
            && await ArchiveRule.IsArchivableAsync(db, documents, await db.Cases.AsNoTracking().SingleAsync(c => c.Id == id, cancellationToken), cancellationToken);
        ApplyStateRules(effective, first.LifecycleStatus, delegatedCategory, archivable);
        return new CaseAccess(true, effective, CentrallyManagedRoles: centrallyManaged);
    }

    /// <summary>Feedback 26.11.2026 item 1: the Kryetar of the case's office undoes a lawyer's assignment ("Anulo caktimin").</summary>
    public const string RevokeAssignmentPermission = "assignment.revoke";

    /// <summary>The primary / secondary lawyer or the legal assistant gives the own assignment back ("Ktheje çështjen").</summary>
    public const string ReturnAssignmentPermission = "assignment.return";

    /// <summary>The Kryetar of the office returns a REGISTERED case without a primary to the Protokoll ("Ktheje te Protokolli").</summary>
    public const string ReturnToRegistryPermission = "case.return_to_registry";

    /// <summary>
    /// "Ndrysho zyrën" on a case the Kryetar returned — change request 10.12.2026: any holder of
    /// <see cref="ReroutePermission"/> (Protokoll Qendror), never one restricted to the own office (Protokoll Vendor).
    /// </summary>
    public const string ChangeOfficePermission = "case.change_office";

    /// <summary>System permission (script 039, PROTOCOL only): re-route any case a Kryetar returned to the Protokoll.</summary>
    public const string ReroutePermission = "case.reroute_office";

    /// <summary>System permission (script 039, LOCAL_PROTOCOL): a restriction that wins over every other role.</summary>
    public const string OwnOfficeOnlyPermission = "case.register_own_office_only";

    /// <summary>Whether the user re-routes returned cases: the permission, and not restricted to the own office.</summary>
    private bool Reroutes => user.HasPermission(ReroutePermission) && !user.HasPermission(OwnOfficeOnlyPermission);

    /// <summary>"Institucioni me delegim" gives the delegation back ("Ktheje delegimin").</summary>
    public const string ReturnDelegationPermission = "delegation.return";

    /// <summary>The case roles that can be given back by their holder (an institution jurist is the institution's).</summary>
    public static readonly IReadOnlySet<string> ReturnableRoles = new HashSet<string>
    {
        CaseAssignmentRow.PrimaryLawyer, CaseAssignmentRow.SecondaryLawyer, CaseAssignmentRow.LegalAssistant,
    };

    /// <summary>
    /// Item 1 — undo / return, never on a CLOSED level (not called) or an archived dossier (returned earlier):
    /// - assignment.return: the user holds a current primary / secondary / assistant assignment on the case;
    /// - assignment.revoke: the Kryetar of the case's office (or supervising it), holding case.assign_lawyer or
    ///   case.transfer, while the case has a current primary or secondary;
    /// - case.return_to_registry: the Kryetar of the case's own office (case.assign_lawyer), REGISTERED, no primary, not
    ///   returned already;
    /// - case.change_office: a Protokoll Qendror (case.reroute_office, not restricted to the own office), REGISTERED and
    ///   returned — whoever registered it (change request 10.12.2026);
    /// - delegation.return: "Institucioni me delegim" of the institution the ACTIVE case is delegated to.
    /// </summary>
    /// <returns>The positions locked for a local Kryetar (<see cref="GetCentrallyManagedRolesAsync"/>).</returns>
    private async Task<IReadOnlyList<string>> AddUndoActionsAsync(
        HashSet<string> effective, ulong caseId, ushort officeId, string status, bool registeredByUser, bool returned,
        bool supervised, CancellationToken ct)
    {
        var userId = (uint)user.UserId;
        var team = await db.CaseAssignments.AsNoTracking()
            .Where(a => a.CaseId == caseId && a.EndedAt == null)
            .Select(a => new { a.UserId, a.CaseRole })
            .ToListAsync(ct);
        if (team.Any(a => a.UserId == userId && ReturnableRoles.Contains(a.CaseRole)))
        {
            effective.Add(ReturnAssignmentPermission);
        }

        var lawyers = team.Where(a => a.CaseRole is CaseAssignmentRow.PrimaryLawyer or CaseAssignmentRow.SecondaryLawyer).ToList();
        // change request 11.12.2026: a local Kryetar manages an assignment only when the lawyer belongs to the own
        // office; a lawyer of another office is managed only by the Kryetar i Zyrës Qendrore — no transfer then, and no
        // revoking of that position (the handler refuses it too)
        List<string> locked = [];
        var head = user.HasPermission(AssignLawyerPermission) || user.HasPermission(TransferPermission);
        if (head && !user.IsCentralHead && lawyers.Count > 0)
        {
            var offices = await users.GetOfficeIdsAsync(lawyers.Select(a => (long)a.UserId).ToList(), ct);
            locked = lawyers.Where(a => !offices.TryGetValue(a.UserId, out var office) || office != user.OfficeId)
                .Select(a => a.CaseRole).Distinct().ToList();
            if (locked.Count > 0)
            {
                effective.Remove(TransferPermission);
            }
        }

        if ((user.OfficeId == officeId || supervised || user.IsCentralHead) && lawyers.Any(a => !locked.Contains(a.CaseRole)) && head)
        {
            effective.Add(RevokeAssignmentPermission);
        }

        // the owning office's Kryetar, and the Kryetar i Zyrës Qendrore everywhere (change request 11.12.2026)
        if ((user.OfficeId == officeId || user.IsCentralHead) && status == Case.Registered && !returned
            && team.All(a => a.CaseRole != CaseAssignmentRow.PrimaryLawyer) && user.HasPermission(AssignLawyerPermission))
        {
            effective.Add(ReturnToRegistryPermission);
        }

        if (status == Case.Registered && returned && Reroutes)
        {
            effective.Add(ChangeOfficePermission);
        }

        // a case returned to the Protokoll waits for its office to be corrected: nobody assigns it meanwhile
        if (returned)
        {
            effective.Remove(AssignLawyerPermission);
        }

        if (status == Case.Active && user.Roles.Contains(CaseScopeSpec.InstitutionDelegate) && user.InstitutionId is { } institutionId
            && await db.CaseInstitutions.AnyAsync(l => l.CaseId == caseId && l.EndedAt == null
                && l.LinkMode == CaseInstitution.Delegated && l.InstitutionId == (uint)institutionId, ct))
        {
            effective.Add(ReturnDelegationPermission);
        }

        return locked;
    }

    public const string AssignLawyerPermission = "case.assign_lawyer";
    public const string TransferPermission = "case.transfer";
    public const string DelegatePermission = "case.delegate";
    public const string SetCategoryPermission = "case.set_category";

    // Every state-dependent action belongs here, never in the UI or only in a handler.
    /// <summary>
    /// Actions that exist only in one state of the case, whoever holds them (task 029): the UI shows a button exactly
    /// when its code is in the effective permissions. The handlers still check the state first, so the API answers
    /// with its specific 409 (already assigned, not assigned, not active, delegated) rather than a 403.
    /// - case.assign_lawyer: only while REGISTERED (afterwards it is a transfer);
    /// - case.transfer, case.delegate: only while ACTIVE (there is a lawyer and the case is open);
    /// - case.set_category: not while the category is DELEGIM / RELATIM (it changes through the delegation);
    /// - decision.close_final (archive the dossier, task 038): only on the dossier's latest level, CLOSED with a final
    ///   decision.
    /// CLOSED is handled by <see cref="ActionsAllowedWhenClosed"/>; an archived dossier by <see cref="ArchivedPermissions"/>.
    /// </summary>
    private static void ApplyStateRules(HashSet<string> effective, string status, bool delegatedCategory, bool archivableLevel)
    {
        if (status != Case.Closed || !archivableLevel)
        {
            effective.Remove(CloseFinalPermission);
        }

        if (status != Case.Registered)
        {
            effective.Remove(AssignLawyerPermission);
        }
        else
        {
            // no lawyer yet: there is no decision to record (the handler answers 409 case.not_active) — e.g. the Kryetar
            effective.Remove(DecisionRecordPermission);
        }

        if (status != Case.Active)
        {
            effective.Remove(TransferPermission);
            effective.Remove(DelegatePermission);
        }

        if (delegatedCategory)
        {
            effective.Remove(SetCategoryPermission);
        }
    }

    /// <summary>
    /// Case permissions ∪ system permissions that apply to this case in its current state (office head actions in
    /// the own office; institution.assign_jurist where the user's institution is linked). A CLOSED case keeps only
    /// what is in <see cref="ActionsAllowedWhenClosed"/>.
    /// </summary>
    private HashSet<string> Effective(
        IEnumerable<string?> casePermissions, ushort officeId, string status, bool institutionLinked, bool supervised,
        bool registeredByUser)
    {
        var effective = casePermissions.Where(p => p is not null).Select(p => p!).ToHashSet();
        effective.Add(ViewPermission); // viewing through the office or view_all is still viewing
        if (institutionLinked)
        {
            effective.Add(AssignJuristPermission);
        }

        // the Kryetar's actions apply on the own office's cases AND on the supervised ones (task 053d); the desk's
        // registration corrections stay with the own office (registeredOffice below)
        var registeredOffice = user.OfficeId == officeId;
        // the Kryetar i Zyrës Qendrore holds the head's rights on every case (change request 11.12.2026)
        var ownOffice = registeredOffice || supervised || user.IsCentralHead;
        if (ownOffice && user.HasPermission(RecordDecisionOfficePermission))
        {
            effective.UnionWith(OfficeDecisionActions);
        }

        if (status == Case.Closed)
        {
            effective.IntersectWith(ActionsAllowedWhenClosed);
            return effective;
        }

        // the desk's corrections: its own office's registrations, and (task 053j) the ones it sent to another office
        if ((registeredOffice || registeredByUser) && status == Case.Registered && user.HasPermission(EditRegistrationPermission))
        {
            effective.UnionWith(RegistrationDeskActions);
        }

        if (ownOffice)
        {
            effective.UnionWith(OfficeHeadActions.Where(user.HasPermission));
        }

        return effective;
    }

    /// <summary>
    /// An archived dossier (task 038): only viewing, on every level — no chat, no decision, no upload. Its documents stay
    /// downloadable (they need case.view on any level, task 034). TODO(client-q-unarchive): undoing an archiving is not
    /// possible now; later admin-only, with a reason and an audit row.
    /// </summary>
    public static readonly IReadOnlySet<string> ArchivedPermissions = new HashSet<string> { ViewPermission };

    /// <summary>An earlier level seen through a later one (D2, task 053f): viewing only — no chat, upload or decision.</summary>
    public static readonly IReadOnlySet<string> ViewOnlyPermissions = new HashSet<string> { ViewPermission };

    /// <summary>
    /// Whether the user can view a later level of the dossier (a level they can view with their own access, or itself
    /// through a still later one — so X/3 opens X/2 and X/1). Answered from the per-request cache.
    /// </summary>
    private async Task<bool> ViewableLaterLevelAsync(ulong dossierId, ushort levelSeq, CancellationToken ct)
    {
        var later = await db.Cases.AsNoTracking()
            .Where(c => c.DossierId == dossierId && c.LevelSeq > levelSeq)
            .OrderBy(c => c.LevelSeq)
            .Select(c => c.Id)
            .ToListAsync(ct);
        foreach (var id in later)
        {
            if ((await GetAsync((long)id, ct)).CanView)
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc/>
    public async Task<bool> IsReadOnlyEarlierLevelAsync(long caseId, CancellationToken cancellationToken = default) =>
        (await GetAsync(caseId, cancellationToken)).ReadOnlyEarlierLevel;

    private sealed record CaseAccess(
        bool CanView, IReadOnlySet<string> Permissions, bool Archived = false, bool ReadOnlyEarlierLevel = false,
        IReadOnlyList<string>? CentrallyManagedRoles = null)
    {
        public IReadOnlyList<string> CentrallyManaged => CentrallyManagedRoles ?? [];

        public static CaseAccess None { get; } = new(false, new HashSet<string>());
    }
}
