using Ash.SharedKernel.Events;

namespace Ash.Modules.Cases.Contracts.Events;

/// <summary>
/// Change request 11.12.2026: the Kryetar i Zyrës Qendrore assigned a lawyer of ANOTHER office to a case (an
/// assignment or a transfer). The owning office's Kryetar is told: "Kryetari i Zyrës Qendrore caktoi {avokati}
/// ({zyra e avokatit}) në çështjen {kodi}". The case keeps its office.
/// </summary>
public sealed record CrossOfficeAssigned(Guid CasePublicId, Guid OwningHeadUserPublicId, IReadOnlyList<CrossOfficeLawyer> Lawyers) : IEvent;

/// <summary>The lawyer and their own office's name.</summary>
public sealed record CrossOfficeLawyer(string Name, string OfficeName);
