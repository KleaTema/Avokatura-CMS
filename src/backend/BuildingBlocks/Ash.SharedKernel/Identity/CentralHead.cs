namespace Ash.SharedKernel.Identity;

/// <summary>
/// The ONE rule for "Kryetar i Zyrës Qendrore" (change request 11.12.2026): the role OFFICE_HEAD AND the recorded head
/// (offices.head_user_id) of an office of type CENTRAL. Derived, never granted: it follows the office's head — a former
/// head who keeps the role loses it. Changing the head, the type or the user invalidates the cached flag after commit. Resolved at login into
/// <see cref="ICurrentUser.IsCentralHead"/>; scope, pickers, assignment rules, reports, statistics and the admin read
/// that flag (or this rule for another user), never the role or the office type themselves.
/// </summary>
public static class CentralHead
{
    public const string OfficeHeadRole = "OFFICE_HEAD";
    public const string CentralOfficeType = "CENTRAL";

    /// <param name="headOfficeType">The type of the office the user is the recorded head of (null: head of none).</param>
    public static bool Is(IEnumerable<string> roles, string? headOfficeType) =>
        headOfficeType == CentralOfficeType && roles.Contains(OfficeHeadRole);
}
