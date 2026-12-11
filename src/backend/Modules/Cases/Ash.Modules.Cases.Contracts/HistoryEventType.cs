namespace Ash.Modules.Cases.Contracts;

/// <summary>
/// The list of record of case_history_events.event_type (stored codes: HistoryEventCodes). 004_core_documents_history.sql
/// lists the original codes and says to keep the list here; codes are only ever added, never removed or renamed.
/// </summary>
public enum HistoryEventType
{
    DossierCreated,
    CaseRegistered,
    CaseCreatedFromPrevious,
    /// <summary>NEXT_LEVEL_SUMMONS_PENDING (task 018): a next-level summons arrived while this level is not closed.</summary>
    NextLevelSummonsPending,
    SentToHead,
    LawyerAssigned,
    LawyerTransferred,
    SecondaryAssigned,
    /// <summary>SECONDARY_REMOVED (task 024): the secondary lawyer left the case (removed, or moved up to primary).</summary>
    SecondaryRemoved,
    AssistantAdded,
    AssistantRemoved,
    PriorityChanged,
    SuspensionChanged,
    CategoryChanged,
    Delegated,
    /// <summary>UNDELEGATED (task 027): the delegation ended; the institution monitors the case again.</summary>
    Undelegated,
    InstitutionLinked,
    /// <summary>INSTITUTION_UNLINKED (task 017): a MONITORING link ended when the institution's last party was removed.</summary>
    InstitutionUnlinked,
    JuristAssigned,
    /// <summary>JURIST_REMOVED (task 053k): the case was delegated — it belongs to "Institucioni me delegim", not to the jurist.</summary>
    JuristRemoved,
    JudgeChanged,
    ObjectChanged,
    PartyAdded,
    /// <summary>PARTY_UPDATED (task 017): role, name or identifier of a party changed.</summary>
    PartyUpdated,
    PartyRemoved,
    HearingAdded,
    HearingUpdated,
    /// <summary>HEARING_COMPLETED (task 030): a hearing was HELD, POSTPONED or CANCELLED (with the next one, if set).</summary>
    HearingCompleted,
    DocumentUploaded,
    DocumentRemoved,
    /// <summary>DOCUMENT_REJECTED (task 033): the virus scan (or the format check) rejected an uploaded document.</summary>
    DocumentRejected,
    SecurityMeasureSet,
    /// <summary>SECURITY_MEASURE_LIFTED (task 025): the security measure was lifted (the row is kept).</summary>
    SecurityMeasureLifted,
    /// <summary>CLAIM_CHANGED (task 025): claim amount / currency / m² changed.</summary>
    ClaimChanged,
    DecisionRecorded,
    DecisionUpdated,
    CaseClosed,
    DossierArchived,
    // the three handoff codes (task 053c) are no longer written since task 053j (the handoff is removed); kept so that
    // stored history rows still read
    /// <summary>CASE_HANDED_OFF (task 053c): the closed, non-final level was handed to the next court and its office.</summary>
    CaseHandedOff,
    /// <summary>HANDOFF_CHANGED (task 053c): the destination was corrected before the next level was registered.</summary>
    HandoffChanged,
    /// <summary>HANDOFF_CANCELLED (task 053c): the decision became final before the next level was registered.</summary>
    HandoffCancelled,
    /// <summary>SUPERVISION_STARTED (task 053d): NO LONGER WRITTEN (supervision removed, change request 11.12.2026); kept so earlier rows still read.</summary>
    SupervisionStarted,
    /// <summary>SUPERVISION_ENDED (task 053d): NO LONGER WRITTEN (change request 11.12.2026); kept so earlier rows still read.</summary>
    SupervisionEnded,
    /// <summary>ASSIGNMENT_REVOKED (feedback 26.11.2026, item 1): the assigner undid a lawyer's / assistant's assignment, with the reason.</summary>
    AssignmentRevoked,
    /// <summary>ASSIGNMENT_RETURNED: the lawyer / assistant gave the assignment back, with the reason.</summary>
    AssignmentReturned,
    /// <summary>RETURNED_TO_REGISTRY: the office Kryetar returned the registered case to the Protokoll, with the reason.</summary>
    ReturnedToRegistry,
    /// <summary>OFFICE_CHANGED: the Protokoll corrected the office of a returned case.</summary>
    OfficeChanged,
    /// <summary>DELEGATION_RETURNED: the delegated institution gave the delegation back, with the reason.</summary>
    DelegationReturned,
}
