using Ash.SharedKernel.Results;

namespace Ash.Modules.Cases.Application.Assistants;

/// <summary>POST /api/cases/{id}/assistants. Several assistants per case are allowed.</summary>
public sealed record AddAssistantRequest(Guid? UserPublicId, uint? RowVersion);

/// <summary>A legal assistant for the picker; <see cref="ActiveAssignments"/> = current assistant assignments on cases that are not CLOSED.</summary>
public sealed record AssignableAssistant(Guid PublicId, string FullName, int ActiveAssignments);

public sealed record AssistantRef(Guid PublicId, string Name);

/// <summary>The new row version for the next save, and the assistant that was added or removed.</summary>
public sealed record AssistantChangeResponse(uint RowVersion, AssistantRef Assistant);

public static class AssistantValidator
{
    public const string InvalidMessage = "Të dhënat e ndihmësit nuk janë të vlefshme.";

    public static Error? ValidateAdd(AddAssistantRequest req)
    {
        var errors = new FieldErrors();
        if (req.UserPublicId is null || req.UserPublicId == Guid.Empty)
        {
            errors.Add("userPublicId", "Zgjidhni ndihmësin ligjor.");
        }

        if (req.RowVersion is null)
        {
            errors.Add("rowVersion", "Mungon versioni i çështjes. Rifreskoni faqen.");
        }

        return errors.Any ? errors.ToError(InvalidMessage) : null;
    }

    /// <summary>Feedback 26.11.2026 item 1: the removal needs its reason (1–500 characters).</summary>
    public static Error? ValidateRemove(uint? rowVersion, string? reason)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(reason))
        {
            errors["reason"] = ["Arsyeja është e detyrueshme."];
        }
        else if (reason.Trim().Length > 500)
        {
            errors["reason"] = ["Arsyeja mund të ketë deri në 500 karaktere."];
        }

        if (rowVersion is null)
        {
            errors["rowVersion"] = ["Mungon versioni i çështjes. Rifreskoni faqen."];
        }

        return errors.Count > 0 ? Error.ValidationFields(InvalidMessage, errors) : null;
    }
}
