using System.Security.Cryptography;
using System.Text;
using Ash.Infrastructure.Persistence;
using Ash.Modules.Cases.Application.Search;
using Ash.Modules.Cases.Infrastructure;
using Ash.Modules.Cases.Infrastructure.Access;
using Ash.SharedKernel.Identity;
using Ash.SharedKernel.Paging;
using Microsoft.EntityFrameworkCore;
using MySql.Data.MySqlClient;

namespace Ash.Modules.Cases.Application.ListCases;

public enum CaseListSort
{
    /// <summary>Open cases: next_hearing_at ASC, cases without a hearing last, then id.</summary>
    NextHearing,

    /// <summary>Registered tab: registered_at DESC, id DESC.</summary>
    RegisteredDesc,

    /// <summary>Closed cases: closed_at DESC, id DESC.</summary>
    ClosedDesc
}

/// <summary>
/// A parsed, validated list request. Status: null (the tab's statuses, <see cref="CaseListQueryBuilder.StatusesOf"/> —
/// "Të gjitha" of the filter), <see cref="OpenStatus"/> (REGISTERED + ACTIVE; the dashboard's counts),
/// <see cref="AllStatuses"/> (every lifecycle status: a search, old links) or one lifecycle status.
/// </summary>
public sealed record CaseListFilter(
    CaseListTab Tab,
    string? Status,
    ushort? CourtId,
    byte? CategoryId,
    string? Priority,
    bool? Suspended,
    uint? LawyerUserId,
    DateTime? HearingFromUtc,
    DateTime? HearingToUtc,
    string? Q,
    ushort? OfficeId = null)
{
    public const string OpenStatus = "OPEN";
    public const string AllStatuses = "ALL";

    /// <summary>The courts of the chosen court level (Shkalla e gjykimit); empty = the level has no court.</summary>
    public IReadOnlyList<ushort>? LevelCourtIds { get; init; }

    public uint? JudgeId { get; init; }

    /// <summary>An institution that is a (not deleted) party of the case.</summary>
    public uint? InstitutionId { get; init; }

    public DateTime? RegisteredFromUtc { get; init; }

    public DateTime? RegisteredToUtc { get; init; }

    /// <summary>Task 053m: a part of the case code ("Kodi unik"), through the ngram index.</summary>
    public string? CodeContains { get; init; }

    /// <summary>Task 053m: a part of the act number, through the ngram index.</summary>
    public string? ActContains { get; init; }

    /// <summary>Q resolved by CaseSearch.ResolveAsync (task 047) — set whenever Q is.</summary>
    public CaseSearchTerms? Search { get; init; }

    /// <summary>
    /// Client decision D2 (task 053f): also the EARLIER levels of the dossiers in scope (opened read-only). Only the
    /// header search sets it; lists, the dashboard and the agenda keep the user's own cases.
    /// </summary>
    public bool IncludeEarlierLevels { get; init; }

    /// <summary>A named dashboard predicate (task 046, "filter="), or none.</summary>
    public CaseListSpecialFilter? Special { get; init; }

    /// <summary>The tab's open cases without filters (the dashboard, the default tab).</summary>
    public static CaseListFilter Open(CaseListTab tab) => new(tab, OpenStatus, null, null, null, null, null, null, null, null);

    /// <summary>The tab's rows without filters, every status of the tab (the tab counts = the list with no filter).</summary>
    public static CaseListFilter Whole(CaseListTab tab) => new(tab, null, null, null, null, null, null, null, null, null);

    /// <summary>Task 054e: closed and the dossier archived (the "Të mbyllura" tab's "Arkivuar").</summary>
    public const string ArchivedStatus = "ARCHIVED";

    /// <summary>
    /// Feedback 26.11.2026 item 7: the level is CLOSED with an appealed / recursed, not final decision, the dossier is not
    /// archived and no later level exists yet — "Ankimuar — në pritje të shkallës tjetër", listed in the OPEN tabs.
    /// </summary>
    public const string AwaitingNextStatus = "AWAITING_NEXT";

    // task 054e: "Të mbyllura" by closing date, newest first
    public CaseListSort Sort => Status is Case.Closed or ArchivedStatus || Tab == CaseListTab.Closed
        ? CaseListSort.ClosedDesc
        : Tab == CaseListTab.Registered ? CaseListSort.RegisteredDesc : CaseListSort.NextHearing;

    /// <summary>Binds a cursor to the request that produced it: same tab, filters and sort, or the cursor is refused.</summary>
    public string Hash()
    {
        var text = string.Join('|', CaseListTabs.Code(Tab), Status ?? "TAB",CourtId, CategoryId, Priority, Suspended,
            LawyerUserId, HearingFromUtc?.Ticks, HearingToUtc?.Ticks, Q, Sort, OfficeId,
            LevelCourtIds is null ? null : string.Join(',', LevelCourtIds), JudgeId, InstitutionId,
            RegisteredFromUtc?.Ticks, RegisteredToUtc?.Ticks, CodeContains, ActContains,
            // the kind only: a cursor stays valid while "now" moves on between pages
            Special is null ? null : CaseListSpecialFilter.Code(Special.Kind));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
    }
}

/// <summary>Position after the last row of a page: the sort key (null = "no hearing") and the id.</summary>
public sealed record CaseListCursor(DateTime? SortKey, ulong Id)
{
    private const string NullMarker = "null";

    public string Encode(CaseListFilter filter) =>
        Cursor.Encode($"{filter.Hash()}~{(SortKey is { } key ? key.Ticks.ToString() : NullMarker)}", (long)Id);

    /// <summary>Null when the cursor is malformed or was made for another tab, filter set or sort.</summary>
    public static CaseListCursor? Decode(string cursor, CaseListFilter filter)
    {
        if (!Cursor.TryDecode(cursor, out var sortKey, out var id) || id <= 0)
        {
            return null;
        }

        var parts = sortKey.Split('~');
        if (parts.Length != 2 || parts[0] != filter.Hash())
        {
            return null;
        }

        if (parts[1] == NullMarker)
        {
            return new CaseListCursor(null, (ulong)id);
        }

        return long.TryParse(parts[1], out var ticks) && ticks > 0
            ? new CaseListCursor(new DateTime(ticks, DateTimeKind.Utc), (ulong)id)
            : null;
    }
}

/// <summary>
/// Builds the case-list query: the tab's own index-friendly predicate (no OR across access paths), the filters,
/// then the access scope ON TOP (defence in depth), then keyset order. Public so tests can EXPLAIN the real SQL.
/// </summary>
public sealed class CaseListQueryBuilder(CasesDbContext db, CaseAccessService access, ICurrentUser user)
{
    private static readonly string[] OpenStatuses = [Case.Registered, "ACTIVE"];

    /// <summary>
    /// Task 054c: the lifecycle statuses a row of the tab can have — the ONE source of the tab's status filter options
    /// (CaseListFilterSource) and of "every status" (ALL, the empty filter). The list tabs hold OPEN cases (closed ones
    /// have their own tab, task 054e); "Pa avokat" holds REGISTERED cases only (an institution
    /// jurist may be on a REGISTERED case, so "mine" keeps both). An explicit status (e.g. CLOSED from an old link) is
    /// still honoured, and a search without a status covers every status (<see cref="CaseListFilter.AllStatuses"/>, task
    /// 047: closed cases stay findable).
    /// </summary>
    public static IReadOnlyList<string> StatusesOf(CaseListTab tab) => tab switch
    {
        CaseListTab.Unassigned => [Case.Registered],
        // task 054e: "Të mbyllura" — closed, and closed with the dossier archived ("Arkivuar")
        CaseListTab.Closed => [Case.Closed, CaseListFilter.ArchivedStatus],
        // feedback 26.11.2026 item 7: an appealed level waiting for the next one stays in the open tabs
        _ => [Case.Registered, Case.Active, CaseListFilter.AwaitingNextStatus],
    };

    /// <summary>
    /// The ids of the levels "Ankimuar — në pritje të shkallës tjetër" (<see cref="CaseListFilter.AwaitingNextStatus"/>):
    /// CLOSED, the decision appealed or recursed and not final, the dossier not archived, no later level. The level stays
    /// CLOSED in the data; only the list placement uses this.
    /// </summary>
    public IQueryable<ulong> AwaitingNextIds()
    {
        var archived = db.Dossiers.AsNoTracking().Where(d => d.ArchivedAt != null).Select(d => d.Id);
        return db.Cases.AsNoTracking()
            .Where(c => c.LifecycleStatus == Case.Closed
                        && !archived.Contains(c.DossierId)
                        && db.CaseDecisions.Any(d => d.CaseId == c.Id && (d.IsAppealed || d.IsRecursed) && !d.IsFinal)
                        && !db.Cases.Any(n => n.DossierId == c.DossierId && n.LevelSeq > c.LevelSeq))
            .Select(c => c.Id);
    }

    /// <summary>Tab + filters + scope, without order or paging (also used for the tab counts).</summary>
    public IQueryable<Case> Filtered(CaseListFilter f)
    {
        var cases = TabPredicate(db.Cases.AsNoTracking(), f.Tab);

        var ofTab = StatusesOf(f.Tab).ToArray();
        var withAwaiting = ofTab.Contains(CaseListFilter.AwaitingNextStatus);
        var archived = db.Dossiers.AsNoTracking().Where(d => d.ArchivedAt != null).Select(d => d.Id);
        var awaiting = AwaitingNextIds();
        cases = f.Status switch
        {
            CaseListFilter.OpenStatus => cases.Where(c => OpenStatuses.Contains(c.LifecycleStatus) || awaiting.Contains(c.Id)),
            // the closed tab is CLOSED only (TabPredicate) without the levels awaiting the next one; its two choices
            // split it by the dossier's archive
            null when f.Tab == CaseListTab.Closed => cases.Where(c => !awaiting.Contains(c.Id)),
            null when withAwaiting => cases.Where(c => ofTab.Contains(c.LifecycleStatus) || awaiting.Contains(c.Id)),
            null => cases.Where(c => ofTab.Contains(c.LifecycleStatus)),
            CaseListFilter.AllStatuses => cases,
            CaseListFilter.AwaitingNextStatus => cases.Where(c => awaiting.Contains(c.Id)),
            CaseListFilter.ArchivedStatus => cases.Where(c => c.LifecycleStatus == Case.Closed && archived.Contains(c.DossierId)),
            Case.Closed when f.Tab == CaseListTab.Closed => cases.Where(c => !archived.Contains(c.DossierId) && !awaiting.Contains(c.Id)),
            var status => cases.Where(c => c.LifecycleStatus == status)
        };

        if (f.CourtId is { } courtId)
        {
            cases = cases.Where(c => c.CourtId == courtId);
        }

        if (f.LevelCourtIds is { } levelCourts)
        {
            // ix_cases_court (court_id, lifecycle_status): an IN list of the level's courts
            cases = cases.Where(c => levelCourts.Contains(c.CourtId));
        }

        if (f.JudgeId is { } judgeId)
        {
            // ix_cases_judge (judge_id)
            cases = cases.Where(c => c.JudgeId == judgeId);
        }

        if (f.InstitutionId is { } institutionId)
        {
            // ix_cp_institution (institution_id): a semi-join on the parties
            cases = cases.Where(c => db.CaseParties.Any(p => p.CaseId == c.Id && p.InstitutionId == institutionId && p.DeletedAt == null));
        }

        if (f.RegisteredFromUtc is { } registeredFrom)
        {
            cases = cases.Where(c => c.RegisteredAt >= registeredFrom);
        }

        if (f.RegisteredToUtc is { } registeredTo)
        {
            cases = cases.Where(c => c.RegisteredAt < registeredTo);
        }

        if (f.CategoryId is { } categoryId)
        {
            cases = cases.Where(c => c.CategoryId == categoryId);
        }

        if (f.Priority is { } priority)
        {
            cases = cases.Where(c => c.Priority == priority);
        }

        if (f.Suspended is { } suspended)
        {
            cases = cases.Where(c => c.IsSuspended == suspended);
        }

        if (f.LawyerUserId is { } lawyer)
        {
            cases = cases.Where(c => db.CaseAssignments.Any(a => a.CaseId == c.Id && a.UserId == lawyer && a.EndedAt == null
                && (a.CaseRole == CaseAssignmentRow.PrimaryLawyer || a.CaseRole == CaseAssignmentRow.SecondaryLawyer)));
        }

        if (f.OfficeId is { } office)
        {
            // narrows only (the scope below still applies): the Monitor's office filter of the "all" tab
            cases = cases.Where(c => c.OfficeId == office);
        }

        if (f.HearingFromUtc is { } from)
        {
            cases = cases.Where(c => c.NextHearingAt >= from);
        }

        if (f.HearingToUtc is { } to)
        {
            cases = cases.Where(c => c.NextHearingAt < to);
        }

        if (f.Q is not null)
        {
            // the shared case search (task 047): the same cases as the header search for the same text
            var search = f.Search ?? throw new InvalidOperationException("A list filter with Q needs its resolved Search (CaseSearch.ResolveAsync).");
            var matches = CaseSearch.Ids(db, search);
            cases = cases.Where(c => matches.Contains(c.Id));
        }

        if (f.Special is { } special)
        {
            cases = ApplySpecial(cases, special);
        }

        // task 053m: the code / act number column filters — the ngram FULLTEXT index (script 014) finds the candidates,
        // LIKE keeps the match inside that one column (never a scan of cases)
        if (f.CodeContains is { } code)
        {
            var ids = ColumnMatch(code, "case_code", "code");
            cases = cases.Where(c => ids.Contains(c.Id));
        }

        if (f.ActContains is { } act)
        {
            var ids = ColumnMatch(act, "act_number", "act");
            cases = cases.Where(c => ids.Contains(c.Id));
        }

        // task 054d: the Protokoll's own tab is its own rule (registered_by = the user, case.create — TabPredicate): it
        // keeps the cases it registered after the Kryetar assigns them, at registration level (the list row; opening a
        // non-REGISTERED one shows the registration summary, never the case page — CaseAccessService is unchanged)
        if (f.Tab == CaseListTab.Registered)
        {
            return cases;
        }

        // "Për ridrejtim": its own rule too (the tab is only for case.reroute_office, CaseListTabs.For; the case page
        // follows CaseAccessService, which lets those users open a returned case)
        if (f.Tab == CaseListTab.Reroute)
        {
            return cases;
        }

        // task 054e: "Të mbyllura" = the user's access scope (CaseAccessService, unchanged) plus, for the Protokoll, the
        // closed cases it registered (its own tab's rule, at registration level)
        if (f.Tab == CaseListTab.Closed && user.HasPermission(CaseListTabs.CreatePermission))
        {
            var userId = (uint)user.UserId;
            var scoped = access.ApplyScope(cases).Select(c => c.Id);
            return cases.Where(c => c.RegisteredBy == userId || scoped.Contains(c.Id));
        }

        return f.IncludeEarlierLevels ? access.ApplyScopeWithEarlierLevels(cases) : access.ApplyScope(cases);
    }

    /// <summary>
    /// The ids whose <paramref name="column"/> contains the text (TextSearch: the ngram index narrows from 2 characters,
    /// the escaped LIKE decides; a 1-character text is the LIKE alone).
    /// </summary>
    private IQueryable<ulong> ColumnMatch(string text, string column, string name)
    {
        var search = TextSearch.Parse(text);
        // fixed text only (the column and the parameter names are this class's constants); the values are parameters
        var sql = $"SELECT id AS Value FROM cases WHERE {search.Predicate(name, ["case_code", "act_number", "summons_number"], [column])}";
        return db.Database.SqlQueryRaw<ulong>(sql, search.Parameters(name).ToArray<object>());
    }

    /// <summary>The dashboard's named predicates (task 046); every one rides an existing index.</summary>
    private IQueryable<Case> ApplySpecial(IQueryable<Case> cases, CaseListSpecialFilter s)
    {
        switch (s.Kind)
        {
            case CaseListSpecial.MissingData30:
            case CaseListSpecial.MissingData6M:
                // ix_cases_reminder (lifecycle_status, first_data_entry_at, assigned_at); assigned_at restarts on a transfer
                var cutoff = s.CutoffUtc!.Value;
                return cases.Where(c => c.LifecycleStatus == Case.Active && c.FirstDataEntryAt == null && c.AssignedAt <= cutoff);

            case CaseListSpecial.HearingOverdue:
                // next_hearing_at = the earliest SCHEDULED hearing, past ones included (ix_cases_next_hearing)
                var now = s.CutoffUtc!.Value;
                return cases.Where(c => c.NextHearingAt < now);

            case CaseListSpecial.HearingThisWeek:
                // IN (the week's hearings): driven by ix_ch_agenda (scheduled_at, status) — one week is a few hundred
                // rows — then the cases by primary key; an EXISTS per case would probe every open case of the tab
                var from = s.FromUtc!.Value;
                var to = s.ToUtc!.Value;
                var week = db.CaseHearings
                    .Where(h => h.ScheduledAt >= from && h.ScheduledAt < to && h.Status == CaseHearing.Scheduled)
                    .Select(h => h.CaseId);
                return cases.Where(c => week.Contains(c.Id));

            case CaseListSpecial.DecisionPending:
                // the decision row by its key; CLOSED comes from the status (default CLOSED with this filter)
                return cases.Where(c => db.CaseDecisions.Any(d => d.CaseId == c.Id && !d.DecisionReceived));

            case CaseListSpecial.NoJurist:
                // ix_ca_case_current (case_id, ended_at): no current jurist assignment held by one of the institution's jurists
                var jurists = s.JuristUserIds ?? [];
                return cases.Where(c => !db.CaseAssignments.Any(a => a.CaseId == c.Id && a.EndedAt == null
                    && a.CaseRole == CaseAssignmentRow.InstitutionJurist && jurists.Contains(a.UserId)));

            case CaseListSpecial.Delegated:
                // ix_ci_institution (institution_id, ended_at, case_id)
                var institution = s.InstitutionId!.Value;
                return cases.Where(c => db.CaseInstitutions.Any(i => i.InstitutionId == institution && i.EndedAt == null
                    && i.CaseId == c.Id && i.LinkMode == CaseInstitution.Delegated));

            default:
                return cases;
        }
    }

    /// <summary>One page in keyset order: <paramref name="take"/> rows after <paramref name="after"/>.</summary>
    public IQueryable<Case> Page(CaseListFilter f, CaseListCursor? after, int take)
    {
        var cases = Filtered(f);
        switch (f.Sort)
        {
            case CaseListSort.ClosedDesc:
                if (after is { SortKey: { } closed })
                {
                    var id = after.Id;
                    cases = cases.Where(c => c.ClosedAt < closed || (c.ClosedAt == closed && c.Id < id));
                }

                return cases.OrderByDescending(c => c.ClosedAt).ThenByDescending(c => c.Id).Take(take);

            case CaseListSort.RegisteredDesc:
                if (after is { SortKey: { } registered })
                {
                    var id = after.Id;
                    cases = cases.Where(c => c.RegisteredAt < registered || (c.RegisteredAt == registered && c.Id < id));
                }

                return cases.OrderByDescending(c => c.RegisteredAt).ThenByDescending(c => c.Id).Take(take);

            default:
                if (after is not null)
                {
                    var id = after.Id;
                    if (after.SortKey is { } hearing)
                    {
                        // after a dated row: later dates, the same date with a higher id, then every undated row
                        cases = cases.Where(c => c.NextHearingAt == null || c.NextHearingAt > hearing
                                                 || (c.NextHearingAt == hearing && c.Id > id));
                    }
                    else
                    {
                        cases = cases.Where(c => c.NextHearingAt == null && c.Id > id);
                    }
                }

                return cases.OrderBy(c => c.NextHearingAt == null).ThenBy(c => c.NextHearingAt).ThenBy(c => c.Id).Take(take);
        }
    }

    public static CaseListCursor CursorAfter(Case last, CaseListSort sort) => sort switch
    {
        CaseListSort.ClosedDesc => new CaseListCursor(last.ClosedAt, last.Id),
        CaseListSort.RegisteredDesc => new CaseListCursor(last.RegisteredAt, last.Id),
        _ => new CaseListCursor(last.NextHearingAt, last.Id)
    };

    private IQueryable<Case> TabPredicate(IQueryable<Case> cases, CaseListTab tab)
    {
        var userId = (uint)user.UserId;
        var officeId = (ushort)(user.OfficeId ?? 0);
        var institutionId = (uint)(user.InstitutionId ?? 0);
        return tab switch
        {
            // ix_ca_user_current (user_id, ended_at, case_id)
            CaseListTab.Mine => cases.Where(c => db.CaseAssignments.Any(a => a.UserId == userId && a.EndedAt == null && a.CaseId == c.Id)),
            // "Të regjistruarat nga unë" by registered_by (task 053j: a registration goes to the office of its court, not
            // to the registrar's) — the index of fk_cases_reg_by
            CaseListTab.Registered => cases.Where(c => c.RegisteredBy == userId),
            // change request 10.12.2026: "Për ridrejtim" — every case a Kryetar returned and nobody re-routed yet; the FK
            // index of returned_to_registry_by (set together with _at, ck_cases_returned; cleared on re-routing)
            CaseListTab.Reroute => cases.Where(c => c.ReturnedToRegistryBy != null && c.LifecycleStatus == Case.Registered),
            // item 1a: a case the Kryetar returned to the Protokoll waits there, not in "Pa avokat"
            CaseListTab.Unassigned => cases.Where(c => c.OfficeId == officeId && c.LifecycleStatus == Case.Registered
                                                       && c.ReturnedToRegistryAt == null),
            CaseListTab.Office => cases.Where(c => c.OfficeId == officeId),
            // ix_ci_institution (institution_id, ended_at, case_id)
            CaseListTab.Institution => cases.Where(c => db.CaseInstitutions.Any(i => i.InstitutionId == institutionId && i.EndedAt == null && i.CaseId == c.Id)),
            // task 053d: the same branch as the scope (CaseScopeQuery.Supervised)
            CaseListTab.Supervised => cases.Where(CaseScopeQuery.Supervised(db, user.UserId)),
            // task 054e: who sees it is the scope's business (Filtered); the tab is the CLOSED status — ix_cases_status_closed
            // the Kryetar i Zyrës Qendrore: "Të mbyllura" stays the own office's (and own assignments'); the whole
            // country's closed cases are in "Të gjitha" (change request 11.12.2026)
            CaseListTab.Closed when user.IsCentralHead => cases.Where(c => c.LifecycleStatus == Case.Closed
                && (c.OfficeId == officeId || db.CaseAssignments.Any(a => a.UserId == userId && a.EndedAt == null && a.CaseId == c.Id))),
            CaseListTab.Closed => cases.Where(c => c.LifecycleStatus == Case.Closed),
            _ => cases
        };
    }
}
