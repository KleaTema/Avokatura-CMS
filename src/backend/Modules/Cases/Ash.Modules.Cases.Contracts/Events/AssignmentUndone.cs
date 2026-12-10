using Ash.SharedKernel.Events;

namespace Ash.Modules.Cases.Contracts.Events;

/// <summary>
/// Client feedback 26.11.2026, item 1: an assignment was undone by the one who made it (<see cref="Returned"/> = false,
/// "Anulo caktimin") or given back by the one who held it (true, "Ktheje çështjen" / "Ktheje te Protokolli" /
/// "Ktheje delegimin"), with the reason. Handlers run in the same transaction; the notifications are pushed after the
/// commit. <see cref="RecipientUserPublicIds"/> is the counterpart chosen by the Cases module: on an undo the
/// assignee; on a return the one who made the assignment and the office's Kryetar (the actor is never notified).
/// </summary>
public sealed record AssignmentUndone(
    Guid CasePublicId,
    string Kind,
    bool Returned,
    string ActorName,
    string Reason,
    IReadOnlyList<Guid> RecipientUserPublicIds) : IEvent
{
    /// <summary>The office routing: the Kryetar returned the case to the Protokoll.</summary>
    public const string Office = "OFFICE";

    /// <summary>
    /// Change request 10.12.2026: the same return, told for information to the Protokoll Vendor who registered it (the
    /// Protokoll Qendror re-routes it).
    /// </summary>
    public const string OfficeInfo = "OFFICE_INFO";
    public const string Primary = "PRIMARY";
    public const string Secondary = "SECONDARY";
    public const string Assistant = "ASSISTANT";
    public const string Delegation = "DELEGATION";
    /// <summary>Feedback 26.11.2026 item 4: the same as <see cref="Delegation"/> for a RELATIM case (only the words differ).</summary>
    public const string Relation = "RELATION";
}

/// <summary>
/// The Protokoll corrected the office of a case the Kryetar returned: the new office's Kryetar receives it (notified as
/// a new registration).
/// </summary>
/// <remarks>
/// Change request 10.12.2026: <paramref name="ReroutedRecipientPublicIds"/> — the registrar and the Kryetar who returned
/// it, never the re-routing user (chosen by the Cases module) — are told "u ridrejtua nga {emri} te {zyra}".
/// </remarks>
public sealed record CaseOfficeChanged(
    Guid CasePublicId, long OfficeId, Guid HeadUserPublicId, string? ActorName = null, string? NewOfficeName = null,
    IReadOnlyList<Guid>? ReroutedRecipientPublicIds = null) : IEvent;
