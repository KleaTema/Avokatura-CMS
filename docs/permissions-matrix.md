# Permissions matrix (task 053k)

Who may do what on a case, per role and the condition that gives it. Approved by the client on 17.11.2026
(docs/client/decisions-2026-11-12.md §5).

**This file is checked by a test.** `PermissionsMatrixTests` reads the table between the two `matrix` markers below. It
builds one real case per column (the condition in the header) and compares every cell with what the API actually gives:
- `permissions[]` of `GET /api/cases/{id}`, empty for a 404;
- for `chat`, the case chat's participants.

A cell may say only `●` (allowed) or `–` (not allowed). A permission the API gives that has no row here fails the test
too. Change a rule in ONE place — script / `CaseAccessService` / `v_case_access` — then change this table. Never the
other way round.

Columns, the case each one is checked on:
- **primary / secondary / assistant:** an ACTIVE case of office TR where the user holds that case role (avokat1, avokat2, ndihmes).
- **head:** the same case, for the Kryetar of its office (not a lawyer on it).
- **monitor, admin:** the same case.
- **protokoll:** a REGISTERED case the Protokoll (Qendror) registered (the corrections stop once a lawyer is assigned).
- **inst-mon / jurist-mon / deleg-mon:** the ACTIVE case, which the ministry MONITORS (the jurist is assigned to it).
- **inst-del / jurist-del / deleg-del:** an ACTIVE case DELEGATED to the ministry (a jurist assignment there gives nothing).

<!-- matrix:begin -->
| Permission | Avokat primar `primary` | Avokat sekondar `secondary` | Ndihmës ligjor `assistant` | Kryetari `head` | Monitoruesi `monitor` | Protokolli `protokoll` | Administratori `admin` | Institucioni (monitorim) `inst-mon` | Institucioni (delegim) `inst-del` | Juristi (monitorim) `jurist-mon` | Juristi (delegim) `jurist-del` | Inst. me delegim (delegim) `deleg-del` | Inst. me delegim (monitorim) `deleg-mon` |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `case.view` View the case | ● | ● | ● | ● | ● | ● | ● | ● | ● | ● | – | ● | ● |
| `case.edit_registration` Correct the registration | – | – | – | – | – | ● | – | – | – | – | – | – | – |
| `party.add` Add a party | ● | ● | ● | – | – | ● | – | – | – | – | – | ● | – |
| `party.edit` Edit a party | ● | ● | ● | – | – | ● | – | – | – | – | – | ● | – |
| `party.delete` Delete a party | ● | ● | ● | – | – | ● | – | – | – | – | – | ● | – |
| `hearing.add` Add a hearing | ● | ● | ● | – | – | – | – | ● | – | ● | – | ● | – |
| `hearing.edit` Edit / complete a hearing | ● | ● | ● | – | – | – | – | – | – | – | – | ● | – |
| `document.upload` Upload a document | ● | ● | ● | – | – | – | – | ● | – | ● | – | ● | – |
| `document.delete` Delete a document | ● | – | – | – | – | – | – | – | – | – | – | – | – |
| `case.edit_data` Edit the case data | ● | ● | ● | – | – | – | – | – | – | – | – | ● | – |
| `case.change_judge` Change the judge | ● | – | – | – | – | ● | – | – | – | – | – | ● | – |
| `case.change_object` Change the object | ● | ● | ● | – | – | ● | – | – | – | – | – | ● | – |
| `case.set_category` Set the category | ● | – | – | – | – | – | – | – | – | – | – | – | – |
| `case.set_priority` Set the priority (own case) | ● | – | – | – | – | – | – | – | – | – | – | – | – |
| `case.set_priority_any` Set the priority (office) | – | – | – | ● | – | – | – | – | – | – | – | – | – |
| `case.set_status` Suspend / resume | ● | – | – | – | – | – | – | – | – | – | – | – | – |
| `case.delegate` Delegate to an institution | ● | – | – | – | – | – | – | – | – | – | – | – | – |
| `case.transfer` Transfer the lawyers | – | – | – | ● | – | – | – | – | – | – | – | – | – |
| `assistant.manage` Add / remove legal assistants (053q) | ● | – | – | – | – | – | – | – | – | – | – | – | – |
| `institution.assign_jurist` Assign the institution's jurist | – | – | – | – | – | – | – | ● | – | – | – | – | – |
| `decision.record` Record / complete the decision | ● | ● | ● | ● | – | – | – | – | – | – | – | ● | – |
| `chat.case` Case chat (by the case profile) | ● | ● | ● | – | – | – | – | ● | – | ● | – | ● | – |
| `chat` Case chat participant | ● | ● | ● | – | – | ● | – | ● | – | ● | – | ● | – |
| `assignment.return` Give the own assignment back ("Ktheje çështjen", 26.11) | ● | ● | ● | – | – | – | – | – | – | – | – | – | – |
| `assignment.revoke` Undo a lawyer's assignment ("Anulo caktimin", 26.11) | – | – | – | ● | – | – | – | – | – | – | – | – | – |
| `case.return_to_registry` Return to the Protokoll ("Ktheje te Protokolli", 26.11) | – | – | – | – | – | – | – | – | – | – | – | – | – |
| `case.change_office` Correct the office of a returned case ("Ndrysho zyrën", 26.11) | – | – | – | – | – | – | – | – | – | – | – | – | – |
| `delegation.return` Give the delegation back ("Ktheje delegimin", 26.11) | – | – | – | – | – | – | – | – | – | – | – | ● | – |
<!-- matrix:end -->

## By state, for every column
- **`case.assign_lawyer`** (Kryetar): only while REGISTERED. From then on it is `case.transfer`.
- **`decision.close_final`** ("Arkivo"): the holders of `decision.record`, and only on the latest level when it is CLOSED, final, and has its reasoned decision with a clean document (`ArchiveRule`, `ArchiveTests`).
- **A CLOSED level** keeps: view, chat, the decision (complete it later), a VENDIM upload, and archiving.
- **An archived dossier** is view only.
- **An earlier level, seen through a later one (D2)**: view only.
- **A DELEGIM / RELATIM category** removes `case.set_category` for everyone: it changes through the delegation.
- **The Protokoll's corrections** (Qendror and Vendor) apply only while REGISTERED, on its own registrations (task 053j) or its office's.
- **Undo / return (feedback 26.11.2026, item 1)**, never on a CLOSED level or an archived dossier, always with a reason (1–500):
  - `case.return_to_registry`: the Kryetar of the case's OWN office, while REGISTERED without a primary and not returned yet
    (the matrix's head column is an ACTIVE case, so it shows –). While returned nobody holds `case.assign_lawyer` and the
    case is not in "Pa avokat".
  - `case.change_office`: every Protokoll Qendror (`case.reroute_office`), whoever registered the case, only while it is
    returned (change request 10.12.2026; first one wins, rowVersion). Never a Protokoll Vendor.
  - `assignment.revoke`: the Kryetar of the office (a cross-office position only the Kryetar i Zyrës Qendrore) while the case has a primary or a secondary; revoking
    the primary makes the case REGISTERED ("Pa avokat"), the secondary and the assistants stay.
  - Removing an assistant (`assistant.manage`) and cancelling a delegation (`case.delegate`) now need the reason too.

## Menu "Chat" (`menu.chat`, by role)
Kryetar, Avokat Shteti, Ndihmës ligjor, Institucioni, Juristi and Administratori have it; the Protokoll does not. The
**Monitoruesi has no chat** (client feedback 26.11.2026, script 037): no "Chat" menu, no unread badge, no `/hubs/chat`
connection, and the API refuses its case chat (no `chat.case`, not a participant: the two rows above).

## Primar vs sekondar (task 053i)
- **Only the primary** may delete documents, change the judge, set the category, priority and status, and delegate.
- **Both** record and complete the decision and archive (D1), and both edit the data, parties, hearings and object.
- **On a case:** primary only with the role "Avokat Shteti (primar)"; secondary only with "Avokat sekondar".
- **Statistics:** a user with "Avokat sekondar" and without "Avokat Shteti (primar)" gets 403.

## Reports and statistics (one rule, `ReportAudience`)
| Role | Cases |
|---|---|
| Avokat primar | Where he is the primary at the measure's time (reports: also a current member). |
| Avokat sekondar | Reports: the cases where he is a current member ("Roli im"). Statistics: 403 without the primar role. |
| Ndihmës ligjor | The cases where his LINKED lawyers (assistant_lawyers, task 053e) are the primary at the measure's time. The lawyer filter is limited to them. |
| Kryetari (local) | ONLY the cases owned by his office (`cases.office_id`), whatever the lawyer's office; a lawyer filter = that lawyer's numbers within the office; another office → 403 (change request 11.12.2026). |
| Kryetari i Zyrës Qendrore | All, as the Monitor (a lawyer's full numbers: the lawyer and the central head). |
| Monitoruesi, Administratori | All. |
| Protokolli (Qendror, Vendor) | None. |
| Institucioni, Juristi, Institucioni me delegim | EVERY case of the institution (a party or linked; a ministry also covers its direct agencies), whatever the lawyer (decision P6). |

## Kryetar i Zyrës Qendrore and cross-office assignments (change request 11.12.2026, script 040)
The **Kryetar i Zyrës Qendrore** is derived, never stored: an `OFFICE_HEAD` who is the RECORDED head
(`offices.head_user_id`) of a CENTRAL office (`CentralHead.Is` → `ICurrentUser.IsCentralHead`). A replaced head loses
it at once (the cached access is cleared after commit when an office's head or type changes, or a head is moved). The
admin users page shows "Kryetar i Zyrës Qendrore"; on a case the role chip is `CENTRAL_HEAD`.

| | Kryetar i Zyrës Qendrore | Kryetar of a local office |
|---|---|---|
| Sees, searches, acts as head on | every case (default tabs: the own office's, plus "Të gjitha" with the office filter) | the own office's cases + own assignments |
| Agenda | any office (the own one by default) | the own office |
| Lawyer picker (assign, transfer) | every State Lawyer, with their office | the own office's |
| An assignment of a lawyer of ANOTHER office | assigns, transfers, revokes | no "Transfero"; "Anulo caktimin" for that position → 403 `assignment.central_only` ("Ky caktim ndërzyrash menaxhohet nga Kryetari i Zyrës Qendrore."); the own lawyers stay revocable |
| Return to registry / re-route | everywhere | the own office's cases |
| Reports and statistics | all | ONLY the own office's cases |
| Told | — | CROSS_OFFICE_ASSIGNED when the central head places a lawyer of another office on an own case |

- **An assignment never changes `cases.office_id`.** Assistants come from the PRIMARY lawyer's office.
- **Moving a user** (admin): every assignment and its access stays, the cases keep their office; the edit dialog warns
  ("Përdoruesi mban N caktime aktive…") and the audit records `CarriedAssignments`. The old office's Kryetar no longer
  manages the moved lawyer's positions (central only); the new office's Kryetar does not see the carried cases (404).
- **Workload** ("Ngarkesa e avokatëve"): each bar = the office's own cases; "+N në zyra të tjera" opens the carried
  cases (code, owning office, court, role — no link), for the head of the lawyer's office only.
- **Supervision ("Mbikëqyrja") is removed** (script 040; the system was not live).

## Protokoll Qendror and Protokoll Vendor (change request 10.12.2026, script 039)
Two roles, a user holds at most one of them (refused on create, grant, update and the users import).

| | Protokoll Qendror (`PROTOCOL`) | Protokoll Vendor (`LOCAL_PROTOCOL`) |
|---|---|---|
| Office of the user | any | exactly one **Zyrë Vendore** (type LOCAL): "Protokolli Vendor caktohet vetëm në një Zyrë Vendore." |
| Sees (registration data, "Vazhdo çështje ekzistuese", search) | every case, registration level | the same |
| Own lists, dashboard, chat | its own registrations | the same |
| Full case page after assignment | no | no |
| Registers / continues for | any office: the court's office, editable (audited) | **only its own office**, from the user — the request's office is ignored; a court of another office registers with the warning "Kjo gjykatë mbulohet nga {zyra}. Çështja do të regjistrohet për {zyra e përdoruesit}." |
| Re-routes a case the Kryetar returned (`case.change_office`) | yes, any returned case (`case.reroute_office`), listed in the tab "Për ridrejtim" | never (no such tab) |
| Told when its registration is returned | yes (to re-route it) | yes, for information; every Protokoll Qendror is told for the action |

`case.register_own_office_only` (LOCAL_PROTOCOL) is a restriction: it wins over every other role the user holds
(LOCAL_PROTOCOL + STATE_LAWYER still registers only for the own office). It lives in `CaseRegistrationSupport` and
`CaseAccessService`; the form only shows the office read-only.
