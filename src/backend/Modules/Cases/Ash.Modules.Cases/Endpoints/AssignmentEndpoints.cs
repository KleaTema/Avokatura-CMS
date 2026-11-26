using Ash.AspNetCore.Authorization;
using Ash.AspNetCore.Http;
using Ash.Modules.Cases.Application.AssignLawyers;
using Ash.Modules.Cases.Application.AssignmentReturns;
using Ash.Modules.Cases.Application.Assistants;
using Ash.Modules.Cases.Application.FilterOptions;
using Ash.Modules.Cases.Application.TransferLawyer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ash.Modules.Cases.Endpoints;

/// <summary>
/// Assigning lawyers (task 023). The system permission is checked on the endpoint (403); the case itself in the
/// handlers through the effective permissions (no view → 404, the action missing → 403).
/// </summary>
public static class AssignmentEndpoints
{
    public static IEndpointRouteBuilder MapCaseAssignment(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/cases/{id:guid}/assignable-lawyers",
                async (Guid id, AssignableLawyersHandler handler, CancellationToken ct) =>
                {
                    var result = await handler.Handle(id, ct);
                    return result.IsSuccess ? Results.Ok(result.Value) : result.Error!.ToProblem();
                })
            .RequirePermission("case.assign_lawyer")
            .Produces<IReadOnlyList<AssignableLawyer>>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("ListAssignableLawyers");

        // The office and lawyer filters of the case list and the agenda (task 031); empty lists without office/all view.
        endpoints.MapGet("/api/cases/filter-options",
                async (FilterOptionsHandler handler, CancellationToken ct) => Results.Ok(await handler.Handle(ct)))
            .RequireAuthorization()
            .Produces<FilterOptionsResponse>()
            .WithName("GetCaseFilterOptions");

        endpoints.MapPost("/api/cases/{id:guid}/assignment",
                async (Guid id, AssignLawyersRequest req, AssignLawyersHandler handler, CancellationToken ct) =>
                {
                    var result = await handler.Handle(id, req, ct);
                    return result.IsSuccess ? Results.Ok(result.Value) : result.Error!.ToProblem();
                })
            .RequirePermission("case.assign_lawyer")
            .Produces<AssignLawyersResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("AssignLawyers");

        // Task 024: replace the primary and/or change the secondary of an ACTIVE case.
        endpoints.MapPost("/api/cases/{id:guid}/transfer",
                async (Guid id, TransferLawyerRequest req, TransferLawyerHandler handler, CancellationToken ct) =>
                {
                    var result = await handler.Handle(id, req, ct);
                    return result.IsSuccess ? Results.Ok(result.Value) : result.Error!.ToProblem();
                })
            .RequirePermission("case.transfer")
            .Produces<TransferLawyerResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("TransferLawyer");

        // Task 053q (client correction 20.11.2026): legal assistants per case, managed by the primary lawyer among the
        // assistants of the case's office (assistant.manage is a CASE permission: checked in the handlers through the
        // effective permissions). The Kryetar's links of task 053e are gone.
        endpoints.MapGet("/api/cases/{id:guid}/assignable-assistants",
                async (Guid id, AssignableAssistantsHandler handler, CancellationToken ct) =>
                {
                    var result = await handler.Handle(id, ct);
                    return result.IsSuccess ? Results.Ok(result.Value) : result.Error!.ToProblem();
                })
            .RequireAuthorization()
            .Produces<IReadOnlyList<AssignableAssistant>>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("ListAssignableAssistants");

        endpoints.MapPost("/api/cases/{id:guid}/assistants",
                async (Guid id, AddAssistantRequest req, AddAssistantHandler handler, CancellationToken ct) =>
                {
                    var result = await handler.Handle(id, req, ct);
                    return result.IsSuccess ? Results.Ok(result.Value) : result.Error!.ToProblem();
                })
            .RequireAuthorization()
            .Produces<AssistantChangeResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("AddAssistant");

        endpoints.MapDelete("/api/cases/{id:guid}/assistants/{userPublicId:guid}",
                async (Guid id, Guid userPublicId, uint? rowVersion, string? reason, RemoveAssistantHandler handler, CancellationToken ct) =>
                {
                    var result = await handler.Handle(id, userPublicId, rowVersion, reason, ct);
                    return result.IsSuccess ? Results.Ok(result.Value) : result.Error!.ToProblem();
                })
            .RequireAuthorization()
            .Produces<AssistantChangeResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("RemoveAssistant");

        // Feedback 26.11.2026 item 1: undo / return an assignment, always with a reason. Who may do it is the case's
        // effective permissions (CaseAccessService): checked in the handlers (no view → 404, missing → 403).
        endpoints.MapPost("/api/cases/{id:guid}/assignment/primary/revoke",
                (Guid id, UndoRequest req, RevokeLawyerHandler handler, CancellationToken ct) =>
                    Answer(handler.Handle(id, Infrastructure.CaseAssignmentRow.PrimaryLawyer, req, ct)))
            .RequireAuthorization()
            .Produces<UndoResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("RevokePrimaryLawyer");

        endpoints.MapPost("/api/cases/{id:guid}/assignment/secondary/revoke",
                (Guid id, UndoRequest req, RevokeLawyerHandler handler, CancellationToken ct) =>
                    Answer(handler.Handle(id, Infrastructure.CaseAssignmentRow.SecondaryLawyer, req, ct)))
            .RequireAuthorization()
            .Produces<UndoResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("RevokeSecondaryLawyer");

        endpoints.MapPost("/api/cases/{id:guid}/assignment/return",
                (Guid id, UndoRequest req, ReturnAssignmentHandler handler, CancellationToken ct) => Answer(handler.Handle(id, req, ct)))
            .RequireAuthorization()
            .Produces<UndoResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("ReturnAssignment");

        endpoints.MapPost("/api/cases/{id:guid}/return-to-registry",
                (Guid id, UndoRequest req, ReturnToRegistryHandler handler, CancellationToken ct) => Answer(handler.Handle(id, req, ct)))
            .RequireAuthorization()
            .Produces<UndoResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("ReturnToRegistry");

        endpoints.MapPost("/api/cases/{id:guid}/office",
                (Guid id, ChangeOfficeRequest req, ChangeOfficeHandler handler, CancellationToken ct) => Answer(handler.Handle(id, req, ct)))
            .RequireAuthorization()
            .Produces<UndoResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("ChangeCaseOffice");

        endpoints.MapPost("/api/cases/{id:guid}/delegation/return",
                (Guid id, UndoRequest req, ReturnDelegationHandler handler, CancellationToken ct) => Answer(handler.Handle(id, req, ct)))
            .RequireAuthorization()
            .Produces<UndoResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("ReturnDelegation");

        return endpoints;
    }

    private static async Task<IResult> Answer(Task<Ash.SharedKernel.Results.Result<UndoResponse>> handling)
    {
        var result = await handling;
        return result.IsSuccess ? Results.Ok(result.Value) : result.Error!.ToProblem();
    }
}
