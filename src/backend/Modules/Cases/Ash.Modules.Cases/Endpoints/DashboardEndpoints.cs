using Ash.AspNetCore.Http;
using Ash.Modules.Cases.Application.Dashboard;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ash.Modules.Cases.Endpoints;

/// <summary>Task 046: the caller's dashboard. Any authenticated user; the widgets follow the caller's tabs and permissions.</summary>
public static class DashboardEndpoints
{
    public static IEndpointRouteBuilder MapDashboard(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/dashboard",
                async (DashboardHandler handler, CancellationToken ct) => Results.Ok(await handler.Handle(ct)))
            .RequireAuthorization()
            .Produces<DashboardResponse>()
            .WithName("GetDashboard");

        // change request 11.12.2026: the summary of a lawyer's cases in other offices (the workload chart's "carried")
        endpoints.MapGet("/api/dashboard/workload/{lawyerId:guid}/carried",
                async (Guid lawyerId, CarriedWorkload carried, CancellationToken ct) =>
                {
                    var result = await carried.ListAsync(lawyerId, ct);
                    return result.IsSuccess ? Results.Ok(result.Value) : result.Error!.ToProblem();
                })
            .RequireAuthorization()
            .Produces<IReadOnlyList<CarriedCase>>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("ListCarriedWorkload");
        return endpoints;
    }
}
