namespace Ash.Modules.Cases.Contracts;

/// <summary>
/// A case as a notification needs it (task 040): ids, code and court — never its object or other content. The internal
/// id only for foreign keys (notifications.case_id).
/// </summary>
public sealed record CaseSummary(long Id, Guid PublicId, string CaseCode, string CourtName, long OfficeId, string ObjectText = "");

/// <summary>A current assignment: the user's internal id and the case role (PRIMARY_LAWYER, SECONDARY_LAWYER, …).</summary>
public sealed record CaseMember(long UserId, string Role);

/// <summary>
/// Read-only facts about a case for modules that react to its events (Notifications). NO access check: callers act for
/// the system (e.g. "tell the team"), never to show the case to the current user — that is ICaseAccessService's job.
/// </summary>
public interface ICaseLookup
{
    Task<CaseSummary?> GetAsync(Guid casePublicId, CancellationToken ct = default);

    Task<CaseSummary?> GetAsync(long caseId, CancellationToken ct = default);

    /// <summary>The case's current assignments (lawyers, assistants, institution jurists), not ended ones.</summary>
    Task<IReadOnlyList<CaseMember>> GetTeamAsync(long caseId, CancellationToken ct = default);

    /// <summary>
    /// Task 049: who belongs in the case chat — every user whose case PROFILE gives chat.case now (v_case_permissions):
    /// the current team (primary, secondary, assistants, the institution jurist) and the active INSTITUTION_USERs of a
    /// linked institution. System permissions do not count: a Kryetar or Monitor is in only when on the team.
    /// Task 053g (client decision E): also the Protokoll who registered the case, for the life of the case.
    /// </summary>
    Task<IReadOnlyList<long>> GetChatParticipantIdsAsync(long caseId, CancellationToken ct = default);

    /// <summary>Who registered the case (cases.registered_by, the Protokoll); null for an unknown case. No access check.</summary>
    Task<long?> GetRegistrarAsync(long caseId, CancellationToken ct = default);

    /// <summary>Whether the case's dossier is archived (task 038) — no access check.</summary>
    Task<bool> IsDossierArchivedAsync(long caseId, CancellationToken ct = default);
}
