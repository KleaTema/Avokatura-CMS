using Ash.Modules.Cases.Contracts;
using Ash.Modules.Cases.Infrastructure;
using Ash.Modules.Cases.Infrastructure.Access;
using Ash.Modules.Identity.Contracts;
using Ash.Modules.Reference.Contracts;
using Ash.SharedKernel.Identity;
using Ash.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;

namespace Ash.Modules.Cases.Application.Dashboard;

/// <summary>A carried case as the head of the lawyer's office sees it: a summary, never a link to the case page.</summary>
public sealed record CarriedCase(string CaseCode, string OfficeName, string CourtName, string Role);

/// <summary>
/// Change request 11.12.2026 — the "carried" workload: the open cases (not CLOSED) of ANOTHER office where a lawyer of
/// the viewer's office is the current PRIMARY or SECONDARY lawyer (a moved lawyer's cases, or an assignment by the
/// Kryetar i Zyrës Qendrore). The head of the lawyer's office sees them only as a number in "Ngarkesa e avokatëve" and
/// in this summary (code, owning office, court, role) — the case page stays 404. ONE query for both, so the number
/// always equals the rows.
/// </summary>
internal sealed class CarriedWorkload(
    CasesDbContext db, IUserDirectory users, IOfficeDirectory offices, IReferenceData reference, ICurrentUser user)
{
    private IQueryable<CaseAssignmentRow> Rows(IReadOnlyCollection<long> lawyerIds, ushort viewerOffice)
    {
        var ids = lawyerIds.Select(id => (uint)id).ToList();
        return from a in db.CaseAssignments.AsNoTracking()
               join c in db.Cases.AsNoTracking() on a.CaseId equals c.Id
               where a.EndedAt == null && ids.Contains(a.UserId)
                     && (a.CaseRole == CaseAssignmentRow.PrimaryLawyer || a.CaseRole == CaseAssignmentRow.SecondaryLawyer)
                     && c.LifecycleStatus != Case.Closed && c.OfficeId != viewerOffice
               select a;
    }

    /// <summary>The carried count per lawyer (lawyers without any are missing).</summary>
    public async Task<Dictionary<long, long>> CountsAsync(IReadOnlyCollection<long> lawyerIds, ushort viewerOffice, CancellationToken ct) =>
        await Rows(lawyerIds, viewerOffice)
            .GroupBy(a => a.UserId)
            .Select(g => new { g.Key, Count = g.LongCount() })
            .ToDictionaryAsync(x => (long)x.Key, x => x.Count, ct);

    /// <summary>
    /// GET /api/dashboard/workload/{lawyer}/carried: a Kryetar (case.view_office) about a lawyer of the own office; anyone
    /// else, or a lawyer of another office → 404.
    /// </summary>
    public async Task<Result<IReadOnlyList<CarriedCase>>> ListAsync(Guid lawyerPublicId, CancellationToken ct)
    {
        var notFound = Error.NotFound("lawyer.not_found", "Avokati nuk u gjet.");
        if (!user.HasPermission(CaseScopeQuery.ViewOfficePermission) || user.OfficeId is not { } office)
        {
            return notFound;
        }

        var ids = await users.GetIdsAsync([lawyerPublicId], ct);
        if (!ids.TryGetValue(lawyerPublicId, out var lawyerId)
            || !(await users.GetOfficeIdsAsync([lawyerId], ct)).TryGetValue(lawyerId, out var lawyerOffice) || lawyerOffice != office)
        {
            return notFound;
        }

        var rows = await (
                from a in Rows([lawyerId], (ushort)office)
                join c in db.Cases.AsNoTracking() on a.CaseId equals c.Id
                select new { c.CaseCode, c.OfficeId, c.CourtId, a.CaseRole })
            .ToListAsync(ct);
        var officeNames = (await offices.ListActiveAsync(ct)).ToDictionary(o => o.Id, o => o.Name);
        var courtNames = (await reference.ListCourtsAsync(ct)).ToDictionary(c => (int)c.Id, c => c.Name);
        return rows
            .Select(r => new CarriedCase(r.CaseCode, officeNames.GetValueOrDefault(r.OfficeId, ""),
                courtNames.GetValueOrDefault((int)r.CourtId, ""), r.CaseRole))
            .OrderBy(r => r.OfficeName, StringComparer.InvariantCultureIgnoreCase)
            .ThenBy(r => r.CaseCode, StringComparer.Ordinal)
            .ToList();
    }
}
