namespace Ash.SharedKernel.Identity;

/// <summary>
/// The ONE rule for "Kryetar i Zyrës Qendrore" (change request 11.12.2026): the role OFFICE_HEAD in an office of type
/// CENTRAL. Derived, never granted: it follows the office's head. Resolved at login into
/// <see cref="ICurrentUser.IsCentralHead"/>; scope, pickers, assignment rules, reports, statistics and the admin read
/// that flag (or this rule for another user), never the role or the office type themselves.
/// </summary>
public static class CentralHead
{
    public const string OfficeHeadRole = "OFFICE_HEAD";
    public const string CentralOfficeType = "CENTRAL";

    public static bool Is(IEnumerable<string> roles, string? officeType) =>
        officeType == CentralOfficeType && roles.Contains(OfficeHeadRole);
}
