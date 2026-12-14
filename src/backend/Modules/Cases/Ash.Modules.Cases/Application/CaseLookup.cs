using Ash.Modules.Cases.Contracts;
using Ash.Modules.Cases.Infrastructure;
using Ash.Modules.Reference.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Ash.Modules.Cases.Application;

/// <summary><see cref="ICaseLookup"/>: code, court and team of a case for other modules — no access check.</summary>
internal sealed class CaseLookup(CasesDbContext db, IReferenceData reference) : ICaseLookup
{
    public Task<CaseSummary?> GetAsync(Guid casePublicId, CancellationToken ct = default) =>
        SummaryAsync(db.Cases.AsNoTracking().Where(c => c.PublicId == casePublicId), ct);

    public Task<CaseSummary?> GetAsync(long caseId, CancellationToken ct = default)
    {
        var id = (ulong)caseId;
        return SummaryAsync(db.Cases.AsNoTracking().Where(c => c.Id == id), ct);
    }

    public async Task<IReadOnlyList<CaseMember>> GetTeamAsync(long caseId, CancellationToken ct = default)
    {
        var id = (ulong)caseId;
        return await db.CaseAssignments.AsNoTracking()
            .Where(a => a.CaseId == id && a.EndedAt == null)
            .OrderBy(a => a.Id)
            .Select(a => new CaseMember(a.UserId, a.CaseRole))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<long>> GetChatParticipantIdsAsync(long caseId, CancellationToken ct = default)
    {
        var id = (ulong)caseId;
        var users = await db.CasePermissions.AsNoTracking()
            .Where(p => p.CaseId == id && p.PermissionCode == ChatPermission)
            .Select(p => p.UserId)
            .Distinct()
            .ToListAsync(ct);
        // client decision E (task 053g): the Protokoll who registered the case, for the life of the case
        if (await GetRegistrarAsync(caseId, ct) is { } registrar && !users.Contains((uint)registrar))
        {
            users.Add((uint)registrar);
        }

        return users.Select(u => (long)u).Order().ToList();
    }

    public async Task<long?> GetRegistrarAsync(long caseId, CancellationToken ct = default)
    {
        var id = (ulong)caseId;
        return await db.Cases.AsNoTracking().Where(c => c.Id == id).Select(c => (long?)c.RegisteredBy).SingleOrDefaultAsync(ct);
    }

    public async Task<bool> IsDossierArchivedAsync(long caseId, CancellationToken ct = default)
    {
        var id = (ulong)caseId;
        return await db.Cases.AsNoTracking()
            .Where(c => c.Id == id)
            .AnyAsync(c => db.Dossiers.Any(d => d.Id == c.DossierId && d.ArchivedAt != null), ct);
    }

    private const string ChatPermission = "chat.case";

    private async Task<CaseSummary?> SummaryAsync(IQueryable<Case> cases, CancellationToken ct)
    {
        var c = await cases.Select(x => new { x.Id, x.PublicId, x.CaseCode, x.CourtId, x.OfficeId, x.ObjectText }).SingleOrDefaultAsync(ct);
        if (c is null)
        {
            return null;
        }

        var court = await reference.GetCourt(c.CourtId, ct);
        return new CaseSummary((long)c.Id, c.PublicId, c.CaseCode, court?.Name ?? string.Empty, c.OfficeId, c.ObjectText);
    }
}
