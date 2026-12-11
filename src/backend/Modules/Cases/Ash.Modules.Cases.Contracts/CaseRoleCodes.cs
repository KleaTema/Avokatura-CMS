namespace Ash.Modules.Cases.Contracts;

/// <summary>
/// Feedback 26.11.2026 item 6 — the codes of "Roli juaj" in the case header, in display order: the case roles, then the
/// access basis. The UI names them (sq.ts); several are shown together ("Avokat primar · Kryetar i zyrës").
/// </summary>
public static class CaseRoleCodes
{
    // case roles
    public const string PrimaryLawyer = "PRIMARY_LAWYER";
    public const string SecondaryLawyer = "SECONDARY_LAWYER";
    public const string LegalAssistant = "LEGAL_ASSISTANT";
    public const string InstitutionJurist = "INSTITUTION_JURIST";
    public const string InstitutionDelegated = "INSTITUTION_DELEGATED";
    /// <summary>The registrar, a Protokoll Qendror ("Regjistruesi (Protokoll Qendror)").</summary>
    public const string Registrar = "REGISTRAR";

    /// <summary>Change request 10.12.2026: the registrar, a Protokoll Vendor ("Regjistruesi (Protokoll Vendor – {zyra})").</summary>
    public const string RegistrarLocal = "REGISTRAR_LOCAL";

    // the access basis
    public const string OfficeHead = "OFFICE_HEAD";
    public const string SupervisingHead = "SUPERVISING_HEAD";

    /// <summary>"Kryetar i Zyrës Qendrore" on a case of another office (change request 11.12.2026).</summary>
    public const string CentralHead = "CENTRAL_HEAD";
    public const string Monitor = "MONITOR";
    public const string InstitutionMonitoring = "INSTITUTION_MONITORING";
    public const string Admin = "ADMIN";
    public const string EarlierLevel = "EARLIER_LEVEL";

    public static readonly IReadOnlyList<string> Order =
    [
        PrimaryLawyer, SecondaryLawyer, LegalAssistant, InstitutionJurist, InstitutionDelegated, Registrar,
        RegistrarLocal, OfficeHead, CentralHead, SupervisingHead, Monitor, InstitutionMonitoring, Admin, EarlierLevel,
    ];
}
