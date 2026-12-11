using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ash.SharedKernel.Time;
using Ash.Tests.Integration.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using MySql.Data.MySqlClient;
using Shouldly;

namespace Ash.Tests.Integration;

/// <summary>
/// Live search timings with a realistic seed — OPT-IN (category "Perf", explicit: never in the normal suite). 100,000
/// cases over 20 offices (DashboardSeed), 2 parties each, 3 documents each, one case with 1,000 documents. Measures the
/// 1- and 2-character searches of the case list (an office head: one office's cases; the monitor: every case) and of a
/// case's documents list. Reports the numbers; the 500 ms rule for 1 character is decided by the product owner, so
/// nothing is asserted on time here. Run:
/// <c>dotnet test Tests/Ash.Tests.Integration --filter "FullyQualifiedName~SearchPerfTests" -- xUnit.Explicit=only</c>
/// </summary>
public class SearchPerfTests(MySqlFixture db) : IntegrationTest(db)
{
    private const int Cases = 100_000;

    private sealed class FixedClock(DateTime now) : IClock
    {
        public DateTime UtcNow => now;
    }

    [Fact(Explicit = true, Timeout = 1_800_000)]
    [Trait("Category", "Perf")]
    public async Task Search_timings_with_100000_cases()
    {
        var ct = TestContext.Current.CancellationToken;
        var output = TestContext.Current.TestOutputHelper;
        var ids = await DashboardSeed.CreateAsync(Db.AppConnectionString, Cases, DashboardTests.Now, offices: 20, spreadHearings: true);
        var (caseId, casePublicId) = await SeedPartiesAndDocumentsAsync(ct);

        await using var factory = new AshApiFactory(Db, configureServices: s => s.AddSingleton<IClock>(new FixedClock(DashboardTests.Now)));
        var lines = new List<string>();
        async Task Line(HttpClient client, string label, string url) =>
            lines.Add($"{label,-52} {await PerfProbe.MeasureAsync(client, url, ct)}");

        // change request 11.12.2026: kryetar@ is the Kryetar i Zyrës Qendrore (default tab = the own office); the DR
        // Kryetar is a LOCAL one (one office); avokat1 a lawyer
        using var central = factory.CreateClient().AsUser("kryetar@ash.local");
        using var local = factory.CreateClient().AsUser(ids.DrKryetarEmail);
        using var lawyer = factory.CreateClient().AsUser("avokat1@ash.local");
        using var monitor = factory.CreateClient().AsUser("monitor@ash.local");

        // the list search (SearchField): 1 character "5" and longer, per reader
        foreach (var (client, label) in new[]
                 {
                     (central, "Central head (default tab)"), (local, "Local Kryetar (DR)"), (lawyer, "Lawyer (avokat1)"),
                     (monitor, "Monitor (every case)"),
                 })
        {
            foreach (var q in new[] { "", "5", "56", "a", "Hoxha", "2026-12" })
            {
                var query = q == "" ? "status=ALL" : $"q={Uri.EscapeDataString(q)}";
                await Line(client, $"list    {label} q={q}", $"/api/cases?{query}&limit=10");
            }
        }

        // the central head over every case: "Të gjitha" (list + list search), the tab counts
        foreach (var q in new[] { "", "5", "56", "a", "Hoxha", "2026-12" })
        {
            var query = q == "" ? string.Empty : $"&q={Uri.EscapeDataString(q)}";
            await Line(central, $"list    Central head \"Të gjitha\" q={q}", $"/api/cases?tab=all{query}&limit=10");
        }

        await Line(central, "tabs    Central head (counts)", "/api/cases/tabs");
        await Line(local, "tabs    Local Kryetar (DR) (counts)", "/api/cases/tabs");

        // the header search (Ctrl+K): it keeps its minimum length — 2 characters and longer
        foreach (var (client, label) in new[] { (central, "Central head"), (local, "Local Kryetar (DR)"), (lawyer, "Lawyer (avokat1)") })
        {
            foreach (var q in new[] { "56", "Hoxha", "2026-12" })
            {
                await Line(client, $"header  {label} q={q}", $"/api/search?q={Uri.EscapeDataString(q)}");
            }
        }

        foreach (var q in new[] { "", "a", "ab", "5", "56" })
        {
            var query = q == "" ? string.Empty : $"q={Uri.EscapeDataString(q)}&";
            await Line(central, $"docs    case with 1,000 documents q={q}", $"/api/cases/{casePublicId}/documents?{query}limit=10");
        }

        output?.WriteLine($"Search with {Cases:N0} cases ({PerfProbe.Warmups} warm-ups, {PerfProbe.Runs} measured; p50 / p95):");
        foreach (var line in lines)
        {
            output?.WriteLine(line);
        }

        // the EXPLAIN of the central head's "Të gjitha" list and of its tab counts (the statements of one request)
        foreach (var url in new[] { "/api/cases?tab=all&limit=10", "/api/cases/tabs" })
        {
            var statements = await PerfProbe.CaptureAsync(Db.RootConnectionString, async () =>
                (await central.GetAsync(url, ct)).EnsureSuccessStatusCode(), ct);
            foreach (var st in statements.Where(st => st.Sql.Contains("`cases`", StringComparison.Ordinal)))
            {
                output?.WriteLine($"EXPLAIN {url} ({st.Ms:F1} ms, rows examined {st.RowsExamined:N0}):\n{st.Sql}");
                foreach (var line in await PerfProbe.ExplainAsync(Db.RootConnectionString, st.Sql, ct))
                {
                    output?.WriteLine(line);
                }
            }
        }

        caseId.ShouldBeGreaterThan(0UL);
    }

    /// <summary>2 parties per seeded case, 3 documents per case, and 1,000 documents on one Tirana case.</summary>
    private async Task<(ulong CaseId, Guid PublicId)> SeedPartiesAndDocumentsAsync(CancellationToken ct)
    {
        await using var connection = new MySqlConnection(Db.AppConnectionString);
        await connection.OpenAsync(ct);
        const string sql = """
            SET SESSION cte_max_recursion_depth = 1000000;
            SET @prot = (SELECT id FROM users WHERE email = 'protokoll@ash.local');
            SET @plaintiff = (SELECT id FROM party_roles WHERE code = 'PADITES');
            SET @defendant = (SELECT id FROM party_roles WHERE code = 'I_PADITUR');
            SET @doctype = (SELECT MIN(id) FROM document_types);
            INSERT INTO case_parties (case_id, party_role_id, party_kind, display_name, identifier, created_by)
            SELECT c.id, @plaintiff, 'NATURAL',
                   CONCAT(ELT(c.id % 8 + 1, 'Arben', 'Blerina', 'Çlirim', 'Dritë', 'Ëndrit', 'Fatjona', 'Gëzim', 'Hëna'), ' ',
                          ELT(c.id % 7 + 1, 'Hoxha', 'Përgjegjësi', 'Shehu', 'Çela', 'Dervishi', 'Krasniqi', 'Mëhilli')), NULL, @prot
              FROM cases c;
            INSERT INTO case_parties (case_id, party_role_id, party_kind, display_name, identifier, created_by)
            SELECT c.id, @defendant, 'LEGAL', CONCAT('Shoqëria ', ELT(c.id % 5 + 1, 'Alfa', 'Beta', 'Gama', 'Delta', 'Omega'), ' sh.p.k.'),
                   CONCAT('L', LPAD(c.id, 8, '0'), 'A'), @prot
              FROM cases c;
            INSERT INTO documents (dossier_id, case_id, document_type_id, title, original_file_name, content_type, size_bytes,
                                   sha256, storage_bucket, storage_key, scan_status, uploaded_by)
            WITH RECURSIVE k (n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM k WHERE n < 3)
            SELECT c.dossier_id, c.id, @doctype, CONCAT(ELT(k.n, 'Padi', 'Përgjigje', 'Vendim'), ' ', c.id), 'a.pdf', 'application/pdf', 1000,
                   UNHEX(SHA2(CONCAT(c.id, '-', k.n), 256)), 'perf', CONCAT('perf/', c.id, '/', k.n), 'CLEAN', @prot
              FROM cases c CROSS JOIN k;
            SET @case = (SELECT MAX(c.id) FROM cases c JOIN offices o ON o.id = c.office_id WHERE o.code = 'TR');
            INSERT INTO documents (dossier_id, case_id, document_type_id, title, original_file_name, content_type, size_bytes,
                                   sha256, storage_bucket, storage_key, scan_status, uploaded_by)
            WITH RECURSIVE k (n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM k WHERE n < 1000)
            SELECT c.dossier_id, c.id, @doctype, CONCAT(ELT(k.n % 4 + 1, 'Padi', 'Përgjigje', 'Ankim', 'Vendim'), ' nr. ', k.n), 'b.pdf',
                   'application/pdf', 1000, UNHEX(SHA2(CONCAT('one-', k.n), 256)), 'perf', CONCAT('perf/one/', k.n), 'CLEAN', @prot
              FROM cases c CROSS JOIN k WHERE c.id = @case;
            SELECT @case AS id, BIN_TO_UUID(public_id, 1) AS public_id FROM cases WHERE id = @case;
            """;
        await using var command = new MySqlCommand(sql, connection) { CommandTimeout = 1200 };
        await using var reader = await command.ExecuteReaderAsync(ct);
        do
        {
            if (reader.FieldCount == 2 && await reader.ReadAsync(ct))
            {
                return (Convert.ToUInt64(reader.GetValue(0)), Guid.Parse(reader.GetString(1)));
            }
        }
        while (await reader.NextResultAsync(ct));

        throw new InvalidOperationException("The seeded case was not found.");
    }
}
