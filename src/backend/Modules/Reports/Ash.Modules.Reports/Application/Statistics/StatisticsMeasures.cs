using System.Text;

namespace Ash.Modules.Reports.Application.Statistics;

/// <summary>
/// A measure of Tabela 5 / 6: its code (the SQL flag m_&lt;code&gt;, the drill-down's ?measure=), its Albanian name as in
/// the memo, its definition in plain Albanian (the UI's header tooltip) and an example.
/// </summary>
public sealed record StatisticsMeasure(string Code, string Name, string Definition, string Example = "");

/// <summary>
/// THE source of the measures' names and definitions (task 044/045): the API returns them, the UI shows them, and the
/// table of docs/statistics-definitions.md is GENERATED from here (StatisticsDefinitionsDocTests fails when the
/// committed document differs; run it with UPDATE_DOCS=1 to regenerate). When the client changes a definition, change
/// it here only. The SQL that computes each measure: Infrastructure/Sql/StatisticsFlags.sql.
/// TODO(client-q-stat-definitions): the client approves the definitions.
/// </summary>
public static class StatisticsMeasures
{
    public static readonly IReadOnlyList<StatisticsMeasure> Counts =
    [
        // wording: the client's decision of 12.11.2026, section A
        new("mbartur_aktive", "Mbartur aktive",
            "Shkallët pa vendim (seancat s'janë zhvilluar, s'ka përfundim) që janë AKTIVE (\"në pritje\") më 1 janar: " +
            "të regjistruara para 1 janarit dhe pa vendim të regjistruar deri atëherë. Një shkallë e mbyllur me vendim, " +
            "edhe pa vendimin e arsyetuar, NUK është \"mbartur aktive\".",
            "E regjistruar 15.12.2026, pa vendim më 1.1.2027 → mbartur në 2027."),
        new("ardhur_gjate_vitit", "Ardhur gjatë vitit",
            "Çështjet e regjistruara gjatë vitit.",
            "E regjistruar 05.04.2027 → ardhur në 2027."),
        new("total", "Total",
            "Mbartur aktive + ardhur gjatë vitit.",
            "3 të mbartura + 1 e ardhur = 4."),
        new("aktive", "Aktive",
            "Çështjet e hapura në fund të vitit (sot për vitin në vazhdim).",
            "E mbyllur 01.03.2027 → aktive në fund të 2026, jo në 2027."),
        new("deleguar", "Deleguar",
            "Aktive, me kategori Delegim."),
        new("relatuar", "Relatuar",
            "Aktive, me kategori Relatim."),
        // fix of 26.11.2026: a TYPE of case, the table's own formula C-(D+E) — not "open at the end"
        new("aktive_ndjekje", "Aktive në ndjekje",
            "Lloji i çështjes: çështjet e Totalit (C) që ndiqen nga Avokatura, d.m.th. Totali pa të deleguarat (D) dhe " +
            "pa të relatuarat (E): F = C-(D+E). Përfshin edhe çështjet e mbyllura gjatë vitit.",
            "C = 3, D = 0, E = 1 → F = 2."),
        new("perfunduar_ash", "Përfunduar (ndjekur nga ASH)",
            "Të mbyllura gjatë vitit, jo të deleguara / relatuara.",
            "Mbyllur 10.12.2026 me vendim → përfunduar në 2026."),
        // feedback 26.11.2026 item 4: Deleguar and Relatuar are two columns (they were one "Delegim/Relatim")
        new("perfunduar_deleguar", "Përfunduar (deleguar)",
            "Të mbyllura gjatë vitit, me kategori Delegim."),
        new("perfunduar_relatuar", "Përfunduar (relatuar)",
            "Të mbyllura gjatë vitit, me kategori Relatim."),
        new("transferuar", "Transferuar",
            "Çështjet ku avokati primar u zëvendësua (transferim) gjatë vitit.",
            "Transferuar 01.02.2027 → 1 në 2027."),
        new("pezulluar_ash", "Pezulluar (ASH)",
            "Aktive, të pezulluara, jo të deleguara / relatuara."),
        new("pezulluar_deleguar", "Pezulluar (deleguar)",
            "Aktive, të pezulluara, me kategori Delegim."),
        new("pezulluar_relatuar", "Pezulluar (relatuar)",
            "Aktive, të pezulluara, me kategori Relatim."),
        new("ankimuar_rekursuar", "Ankimuar / rekursuar",
            "Të mbyllura gjatë vitit, me vendim të ankimuar ose të rekursuar."),
        // task 053o: the client's two columns (report_settings statistics.appeal_columns = SPLIT, provisional)
        new("ankimuar", "Ankimuar",
            "Të mbyllura gjatë vitit, me vendim të ankimuar (shkalla I). Vitet e ngrira para detyrës 053o kanë këtu " +
            "edhe rekurset (atëherë ishin një masë)."),
        new("rekursuar", "Rekurs",
            "Të mbyllura gjatë vitit, me vendim të rekursuar (shkalla II)."),
        new("mbartur_pritje_vendimi", "Mbartur në pritje të vendimit të arsyetuar",
            "Shkallët e mbyllura me vendim pa vendim të arsyetuar para 1 janarit: regjistrohet vendimi (rezultati) dhe " +
            "shkalla mbyllet; vendimi i arsyetuar nuk kishte ardhur deri më 1 janar dhe plotësohet më vonë.",
            "Mbyllur 10.12.2026, vendimi i arsyetuar ende pa ardhur → 1 në 2027."),
        new("mbartur_ardhur_vendim", "Mbartur, ardhur vendimi i arsyetuar",
            "Të mbyllura para 1 janarit, për të cilat vendimi i arsyetuar erdhi gjatë vitit.",
            "Mbyllur në 2026, vendimi erdhi 20.01.2027 → 1 në 2027."),
    ];

    public const string InHand = "ne_dore";
    public const string Damage = "demi";

    public static readonly StatisticsMeasure DamageMeasure = new(Damage, "Dëmi i parandaluar / i shkaktuar (për çdo monedhë, dhe m²)",
        "Shuma e vlerave të vendimeve të çështjeve të mbyllura gjatë vitit, veçmas për çdo monedhë.",
        "2.500.000 ALL dhe 1.000 EUR shfaqen në dy kolona, jo si një shumë.");

    public static readonly StatisticsMeasure InHandMeasure = new(InHand, "Në dorë",
        "Për çdo avokat: çështjet aktive në ndjekje (jo të deleguara / relatuara) ku ishte avokat primar në fund të vitit (sot për vitin në vazhdim).");

    /// <summary>Every measure, in the document's order.</summary>
    public static IEnumerable<StatisticsMeasure> All => Counts.Append(DamageMeasure).Append(InHandMeasure);

    /// <summary>Every code the drill-down accepts.</summary>
    public static readonly IReadOnlySet<string> DrillDownCodes =
        Counts.Select(m => m.Code).Append(InHand).Append(Damage).ToHashSet();

    public const string TotalRow = "Gjithsej";

    /// <summary>The Markdown table of docs/statistics-definitions.md (between its "measures" markers).</summary>
    public static string MarkdownTable()
    {
        var table = new StringBuilder();
        table.Append("| Shifra | Përkufizimi | Shembull |\n|---|---|---|\n");
        foreach (var m in All)
        {
            table.Append("| **").Append(m.Name).Append("** | ").Append(m.Definition).Append(" | ").Append(m.Example).Append(" |\n");
        }

        return table.ToString();
    }
}
