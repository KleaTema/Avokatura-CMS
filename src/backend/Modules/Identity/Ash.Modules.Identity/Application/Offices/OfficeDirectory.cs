using Ash.Modules.Identity.Contracts;
using Ash.Modules.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Ash.Modules.Identity.Application.Offices;

public sealed class OfficeDirectory(IdentityDbContext db) : IOfficeDirectory
{
    public async Task<OfficeRouting?> GetRoutingAsync(long officeId, CancellationToken ct = default)
    {
        var id = (ushort)officeId;
        var office = await db.Offices.AsNoTracking().SingleOrDefaultAsync(o => o.Id == id, ct);
        if (office is null)
        {
            return null;
        }

        var head = office.HeadUserId is { } headId
            ? await db.Users.AsNoTracking().Where(u => u.Id == headId)
                .Select(u => new OfficeHead(u.Id, u.PublicId, u.FirstName + " " + u.LastName, u.IsActive))
                .SingleOrDefaultAsync(ct)
            : null;
        return new OfficeRouting(office.Id, office.Name, office.IsActive, head);
    }

    public async Task<IReadOnlyList<OfficeInfo>> ListActiveAsync(CancellationToken ct = default) =>
        await db.Offices.AsNoTracking().Where(o => o.IsActive)
            .Select(o => new OfficeInfo(o.Id, o.PublicId, o.Name))
            .ToListAsync(ct);

    public async Task<long?> GetIdAsync(Guid officePublicId, CancellationToken ct = default) =>
        await db.Offices.AsNoTracking().Where(o => o.PublicId == officePublicId).Select(o => (long?)o.Id).SingleOrDefaultAsync(ct);

    public async Task<OfficeInfo?> GetAsync(Guid officePublicId, CancellationToken ct = default) =>
        await db.Offices.AsNoTracking().Where(o => o.PublicId == officePublicId)
            .Select(o => new OfficeInfo(o.Id, o.PublicId, o.Name, o.IsActive))
            .SingleOrDefaultAsync(ct);

    public async Task<OfficeInfo?> GetByIdAsync(long officeId, CancellationToken ct = default)
    {
        var id = (ushort)officeId;
        return await db.Offices.AsNoTracking().Where(o => o.Id == id)
            .Select(o => new OfficeInfo(o.Id, o.PublicId, o.Name, o.IsActive))
            .SingleOrDefaultAsync(ct);
    }

    public async Task<OfficeInfo?> GetByCourtAsync(int courtId, CancellationToken ct = default)
    {
        var court = (ushort)courtId;
        return await (from oc in db.OfficeCourts.AsNoTracking()
                      join o in db.Offices.AsNoTracking() on oc.OfficeId equals o.Id
                      where oc.CourtId == court && oc.IsActive && o.IsActive
                      select new OfficeInfo(o.Id, o.PublicId, o.Name, o.IsActive))
            .SingleOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyList<int>> ListCourtIdsAsync(long officeId, CancellationToken ct = default)
    {
        var office = (ushort)officeId;
        return (await db.OfficeCourts.AsNoTracking()
                .Where(oc => oc.OfficeId == office && oc.IsActive)
                .Select(oc => oc.CourtId)
                .ToListAsync(ct))
            .Select(c => (int)c)
            .ToList();
    }
}
