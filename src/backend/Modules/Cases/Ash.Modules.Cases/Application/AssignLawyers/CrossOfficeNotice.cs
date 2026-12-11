using Ash.Modules.Cases.Application.AssignmentReturns;
using Ash.Modules.Cases.Contracts.Events;
using Ash.Modules.Identity.Contracts;
using Ash.SharedKernel.Events;
using Ash.SharedKernel.Identity;

namespace Ash.Modules.Cases.Application.AssignLawyers;

/// <summary>
/// Change request 11.12.2026: after an assignment or a transfer by the Kryetar i Zyrës Qendrore, tells the owning
/// office's Kryetar about every newly placed lawyer of another office (<see cref="CrossOfficeAssigned"/>). Nothing when
/// the actor is not the central head, every lawyer is of the case's office, or the office has no active Kryetar.
/// </summary>
internal static class CrossOfficeNotice
{
    public static async Task PublishAsync(ICurrentUser user, IOfficeDirectory offices, IEventPublisher events,
        Guid casePublicId, ushort caseOfficeId, IEnumerable<LawyerCandidate?> placed, CancellationToken ct)
    {
        if (!user.IsCentralHead)
        {
            return;
        }

        var foreign = placed.OfType<LawyerCandidate>()
            .Where(l => l.OfficeId is { } office && office != caseOfficeId)
            .DistinctBy(l => l.UserId)
            .ToList();
        if (foreign.Count == 0 || await UndoRules.HeadOfAsync(offices, caseOfficeId, ct) is not { } head)
        {
            return;
        }

        var lawyers = new List<CrossOfficeLawyer>();
        foreach (var l in foreign)
        {
            var office = await offices.GetByIdAsync(l.OfficeId!.Value, ct);
            lawyers.Add(new CrossOfficeLawyer(l.FullName, office?.Name ?? string.Empty));
        }

        await events.PublishAsync(new CrossOfficeAssigned(casePublicId, head, lawyers), ct);
    }
}
