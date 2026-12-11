using System.Text;
using Ash.Modules.Cases.Contracts;
using Ash.SharedKernel.Identity;
using Ash.SharedKernel.Results;
using Dapper;

namespace Ash.Modules.Reports.Application;

/// <summary>
/// Who may run a report (Tabela 1/3), and on which cases. Since task 053h the rules live in <see cref="ReportAudience"/>
/// (shared with the statistics); this class gives the reports their 403 and their WHERE. Without a report.*
/// permission (Protokoll) → 403.
/// </summary>
public sealed class ReportScope(ReportAudienceResolver audience)
{
    public static readonly string[] ReportPermissions = ["report.view_own", "report.view_office", "report.view_all"];

    public async Task<Error?> DeniedAsync(CancellationToken ct)
    {
        var resolved = await audience.ResolveAsync(ct);
        return resolved.IsFailure ? resolved.Error : null;
    }

    /// <summary>"(…)" over the alias c (cases), adding its parameters to <paramref name="p"/>; call after DeniedAsync.</summary>
    public async Task<string> SqlAsync(DynamicParameters p, CancellationToken ct)
    {
        var resolved = await audience.ResolveAsync(ct);
        return resolved.IsSuccess ? resolved.Value.CasesSql(p) : "FALSE";
    }

}
