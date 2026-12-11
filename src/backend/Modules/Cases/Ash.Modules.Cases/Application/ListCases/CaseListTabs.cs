using Ash.SharedKernel.Identity;

namespace Ash.Modules.Cases.Application.ListCases;

public enum CaseListTab
{
    /// <summary>"Çështjet e mia": a current assignment of the user (lawyers, assistants, institution jurists).</summary>
    Mine,

    /// <summary>"Të regjistruarat nga unë": the open cases registered by the user (Protokoll; task 054d: ACTIVE too).</summary>
    Registered,

    /// <summary>"Pa avokat": REGISTERED cases of the Kryetar's office.</summary>
    Unassigned,

    /// <summary>"Të zyrës": all cases of the Kryetar's office.</summary>
    Office,

    /// <summary>"Të institucionit": cases with an active link to the user's institution.</summary>
    Institution,

    /// <summary>"Në mbikëqyrje" (task 053d): cases under the Kryetar's supervision (a lawyer's, or single cases).</summary>
    Supervised,

    /// <summary>"Të gjitha": every case (Monitor, Admin).</summary>
    All,

    /// <summary>
    /// "Të mbyllura" (task 054e): the CLOSED cases (archived included) of everything the user can view (the access scope
    /// of CaseAccessService — own, office, supervised, institution, all) plus, for the Protokoll, the ones it
    /// registered. Only a filter: no access rule of its own.
    /// </summary>
    Closed,

    /// <summary>
    /// "Për ridrejtim" (change request 10.12.2026): the REGISTERED cases a Kryetar returned to the Protokoll (wrong office)
    /// and nobody re-routed yet — only for case.reroute_office (Protokoll Qendror), never for a Protokoll Vendor.
    /// </summary>
    Reroute
}

/// <summary>Which tabs a user gets, decided by permissions and the kind of user — never by a role name alone.</summary>
public static class CaseListTabs
{
    public const string CreatePermission = "case.create";
    public const string ViewOfficePermission = "case.view_office";
    public const string ViewAllPermission = "case.view_all";

    /// <summary>Roles that hold case assignments, so the user has "my cases".</summary>
    private static readonly string[] AssignableRoles = ["STATE_LAWYER", "SECONDARY_LAWYER", "LEGAL_ASSISTANT", "INSTITUTION_JURIST"];
    private const string InstitutionUserRole = "INSTITUTION_USER";

    public static string Code(CaseListTab tab) => tab switch
    {
        CaseListTab.Mine => "mine",
        CaseListTab.Registered => "registered",
        CaseListTab.Unassigned => "unassigned",
        CaseListTab.Office => "office",
        CaseListTab.Institution => "institution",
        CaseListTab.Supervised => "supervised",
        CaseListTab.All => "all",
        CaseListTab.Closed => "closed",
        CaseListTab.Reroute => "reroute",
        _ => throw new ArgumentOutOfRangeException(nameof(tab))
    };

    public static bool TryParse(string? code, out CaseListTab tab)
    {
        foreach (var candidate in Enum.GetValues<CaseListTab>())
        {
            if (string.Equals(Code(candidate), code?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                tab = candidate;
                return true;
            }
        }

        tab = default;
        return false;
    }

    /// <summary>The tabs of this user, in display order.</summary>
    public static IReadOnlyList<CaseListTab> For(ICurrentUser user)
    {
        var tabs = new List<CaseListTab>();
        if (user.Roles.Any(r => AssignableRoles.Contains(r)))
        {
            tabs.Add(CaseListTab.Mine);
        }

        if (user.HasPermission(CreatePermission) && user.OfficeId is not null)
        {
            tabs.Add(CaseListTab.Registered);
        }

        if (user.HasPermission(Infrastructure.Access.CaseAccessService.ReroutePermission)
            && !user.HasPermission(Infrastructure.Access.CaseAccessService.OwnOfficeOnlyPermission))
        {
            tabs.Add(CaseListTab.Reroute);
        }

        if (user.HasPermission(ViewOfficePermission) && user.OfficeId is not null)
        {
            tabs.Add(CaseListTab.Unassigned);
            tabs.Add(CaseListTab.Office);
        }

        if (user.HasPermission(Infrastructure.Access.CaseScopeQuery.ViewSupervisedPermission))
        {
            tabs.Add(CaseListTab.Supervised);
        }

        // "Të institucionit": "Institucioni" and "Institucioni me delegim" (task 053k) see every linked case
        if ((user.Roles.Contains(InstitutionUserRole) || user.Roles.Contains(Contracts.CaseScopeSpec.InstitutionDelegate))
            && user.InstitutionId is not null)
        {
            tabs.Add(CaseListTab.Institution);
        }

        // task 054e: "Të mbyllura" after the user's own lists (the Kryetar's: after "Në mbikëqyrje"), before "Të gjitha"
        if (tabs.Count > 0)
        {
            tabs.Add(CaseListTab.Closed);
        }

        // change request 11.12.2026: the Kryetar i Zyrës Qendrore keeps the own office's tabs and gets "Të gjitha" (the
        // whole country, with the office filter)
        if (user.HasPermission(ViewAllPermission) || user.IsCentralHead)
        {
            tabs.Add(CaseListTab.All);
            if (!tabs.Contains(CaseListTab.Closed))
            {
                tabs.Add(CaseListTab.Closed);
            }
        }

        return tabs;
    }

    /// <summary>
    /// Kryetar (the central one too) → unassigned when it has cases, else office; Monitor/Admin → all; institution user → institution;
    /// Protokoll → registered; lawyer → mine.
    /// </summary>
    public static CaseListTab? Default(IReadOnlyList<CaseListTab> tabs, int unassignedCount)
    {
        // a Kryetar (the central one has "Të gjitha" too) starts on the own office
        if (tabs.Contains(CaseListTab.Unassigned))
        {
            return unassignedCount > 0 ? CaseListTab.Unassigned : CaseListTab.Office;
        }

        if (tabs.Contains(CaseListTab.All))
        {
            return CaseListTab.All;
        }

        foreach (var tab in new[] { CaseListTab.Institution, CaseListTab.Registered, CaseListTab.Mine })
        {
            if (tabs.Contains(tab))
            {
                return tab;
            }
        }

        return null;
    }
}
