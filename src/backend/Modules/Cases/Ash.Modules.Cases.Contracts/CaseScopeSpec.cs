namespace Ash.Modules.Cases.Contracts;

/// <summary>
/// WHICH cases the current user may see, as data (task 042): the one decision of the access rules (which branches of
/// v_case_access apply to this user), which the case list (CaseScopeQuery, EF) and the reports (SQL) both render — so
/// the rules exist once. A case is in scope when ANY set branch matches:
/// <list type="bullet">
/// <item><see cref="All"/>: every case (case.view_all — Monitor, Admin; the Kryetar i Zyrës Qendrore, change request 11.12.2026).</item>
/// <item><see cref="OfficeId"/>: the cases of that office (case.view_office — Kryetar).</item>
/// <item>always: a current PRIMARY_LAWYER / SECONDARY_LAWYER / LEGAL_ASSISTANT assignment of <see cref="UserId"/>.</item>
/// <item><see cref="LinkedInstitutionId"/>: an active link of that institution (INSTITUTION_USER, INSTITUTION_DELEGATE).</item>
/// <item><see cref="JuristInstitutionId"/>: a current INSTITUTION_JURIST assignment on a case MONITORED by that institution.</item>
/// <item>always: a REGISTERED case <see cref="UserId"/> registered (Protokoll, until assigned).</item>
/// </list>
/// </summary>
public sealed record CaseScopeSpec(
    bool All, long UserId, long? OfficeId, long? LinkedInstitutionId, long? JuristInstitutionId)
{
    public const string PrimaryLawyer = "PRIMARY_LAWYER";
    public const string SecondaryLawyer = "SECONDARY_LAWYER";
    public const string LegalAssistant = "LEGAL_ASSISTANT";
    public const string InstitutionJurist = "INSTITUTION_JURIST";
    /// <summary>"Institucioni" (task 053k: monitoring, assigns the jurist).</summary>
    public const string InstitutionUser = "INSTITUTION_USER";
    /// <summary>"Institucioni me delegim" (task 053k): acts on the cases delegated to its institution.</summary>
    public const string InstitutionDelegate = "INSTITUTION_DELEGATE";
    public const string Registered = "REGISTERED";

    /// <summary>The lawyer roles of v_case_access's first branch.</summary>
    public static readonly IReadOnlyList<string> LawyerRoles = [PrimaryLawyer, SecondaryLawyer, LegalAssistant];
}

public interface ICaseScope
{
    /// <summary>The current user's scope (see <see cref="CaseScopeSpec"/>).</summary>
    CaseScopeSpec Current();
}

/// <summary>
/// The shared case search (task 047; live search) as SQL for modules that query with SQL (the reports): <see cref="Sql"/>
/// selects the matching case ids as a column named Value; it is self-contained (the search values are escaped literals,
/// no parameters). Unscoped: the caller combines it with its own scope.
/// </summary>
public sealed record CaseSearchSql(string Sql);

public interface ICaseSearchSql
{
    /// <summary>Null when the text is empty (then nothing is filtered by text).</summary>
    Task<CaseSearchSql?> ResolveAsync(string q, CancellationToken ct = default);
}
