# Migration Report — YA Service → Admin24

Date: 2026-11-17 · Source: YA `Pages/Service/*.aspx(.cs)` + `App_Code/dal/Service/*.cs` + `Service_Database_Table_Script.txt`
Target: `HPSCORE22` (ASP.NET Core 8 MVC, Dapper, Oracle). Rules followed: `CLAUDE_CODE_SECURITY_AUDIT.md` — no database was touched.

## 1. Migration summary

**21 YA pages → 14 Admin24 pages.** Workflow pages keep their YA names. The six detail pages (View, ServiceRemarks,
SEComplete, Ratings, Details, InstantServiceDetails) became one page, `/Service/ViewService/{id}`, whose action boxes follow
the same list rules that decided in YA which page and button a user got (same idea as `ViewDispatch`).
The five list pages share one view (`ServiceList.cshtml`, one tab per old repeater, same look as Dispatch `Approval`).

Status model (unchanged, from `dalServiceRequest.RequestStatus`): ISAPPROVED 0 waiting / 1 approved / 2 rejected;
STATUS 0 Waiting for Assign → 1 On Process → 2 Waiting for User Feedback → 3 Waiting for Service Person Feedback → 5 Completed;
4 Waiting For Revise (→ 2); 100 = instant service waiting for the center admin (→ 2 on approval).

## 2. File mapping (YA → Admin24)

| YA source | Admin24 target |
|---|---|
| NewService.aspx(.cs) | `ServiceController.NewService / AddItem / UpdateItem / SaveRequest / Attachment` + `Views/Service/NewService.cshtml` |
| InstantService.aspx(.cs) | `InstantService / SaveInstantService / SaveRequiredAccessory / DeleteRequiredAccessory` + `InstantService.cshtml` |
| Approver.aspx(.cs) | `Approver / Approve / Reject` + `ServiceList.cshtml` |
| AssignService.aspx(.cs) | `AssignService / Assign / Forward / ApproveInstant / AssignTeams / AssignMembers` + `ServiceList.cshtml` (2 pop-ups) |
| MyServiceList.aspx(.cs) | `MyServiceList / MarkRevised / GiveFeedback` + `ServiceList.cshtml` |
| MyServiceRequest.aspx(.cs) | `MyServiceRequest / Accept` + `ServiceList.cshtml` |
| AddAccessories.aspx(.cs) | `AddAccessories` + `ServiceList.cshtml` |
| View, ServiceRemarks, SEComplete, Ratings, Details, InstantServiceDetails .aspx(.cs) | `ViewService / Done / Revise / Complete / Rate / SaveRemarks / SaveRequiredAccessory` + `ViewService.cshtml` |
| ServiceCenter, Category, ServiceTeam, AddTeamMember, Machine, AccessoriesCategory, Accessories .aspx(.cs) | `ServiceController.Setup.cs` + one view each |
| dalServiceRequest, dalServiceCenter, dalServiceTeam, dalServiceCategory, dalServiceAccessories, dalAccessoriesCategory, dalMachine | `Interface/Service/IServiceRepository(.Setup).cs`, `Repositories/Service/ServiceRepository(.Setup).cs` |
| `[WebMethod]` SubjectSearch / SearchCustomers / SearchEmployee | `SearchSubject` (new SQL) / `SearchEmployee`, `GetEmployee`, `GetEmployees` (reuse `IDispatchRepository`) |
| dalDispatch.CheckDispatch / DeleteDispatchItems / Update / InsertDispatchItems (Forward) | `IDispatchRepository.GetOrCreateDraft / ClearDraftItems (new) / AddDraftItem / SubmitDispatch` |
| `Server.MapPath("~/Content/Attachment/Service/")` | `Services/ServiceAttachmentStore.cs` (config `Service:AttachmentFolder`) |
| dalCommon.IsPermitted | `IServiceRepository.HasMenuPermission` (UC_*_COPY, super admin bypass — same as Admin repos) |

**Not migrated:** `Default.aspx` (empty page). `SoftwareListApiService.cs` is not used by any Service page.

## 3. Database report

- **No schema change.** No table, column, index, sequence, trigger or procedure is added or altered. No stored procedures exist
  for the module (the YA DAL uses inline SQL only). Database = **Oracle** (`ConnectionStrings:hps`); no SQL Server script is
  provided because nothing in the application connects to SQL Server.
- Tables / sequences: see the header of `App_Data/Sql/Service_Menu.sql` (12 `SC_*` tables, 12 `SQ_SC_*` sequences).
- Run `App_Data/Sql/Service_Menu.sql` **section 1** (SELECT only) before testing, and **section 2** (menu template) so the pages appear for non-super-admins.
- Config: add `"Service": { "AttachmentFolder": "<path of YA Content\\Attachment\\Service>" }` to the server's appsettings
  (same as `Dispatch:AttachmentFolder`). Without it the upload is hidden and downloads say "not configured".

## 4. Deliberate deviations from YA

| # | Change | Why |
|---|---|---|
| D1 | ServiceRemarks action button now does what its label says: **Approve** → approve; **Accept** → 2→3; **Done** → 3→5, 4→2, otherwise +1 | YA read `ViewState["Status"]`, which was never set, so every click wrote `STATUS = 1` |
| D2 | `SERVICEID` location part is 3 digits for locations 10–99 (`SC050...`); time from the database clock | YA made 4 digits (`SC0050...`) so its numbering query never matched: every request of those locations got `...000001`. Locations < 10 and ≥ 100 are unchanged. Query 1e shows the effect |
| D3 | Every action is allowed only when the request is in the user's list of the page that offered the button; the detail page only for people on the request | YA trusted `Session.RequestId` and any logged-in user |
| D4 | Bind parameters everywhere; employee search reuses Dispatch's (fixes the `ROWNUM`/`OR` bug); subject search = NewService behaviour (contains, case-insensitive) on both pages | SQL injection in YA |
| D5 | Quantity / price / stock accept whole numbers only | Columns are `INTEGER`; YA silently rounded decimals |
| D6 | Assign, instant save, forward and rating run in one transaction each | YA ran separate statements |
| D7 | Empty remarks no longer insert empty `SC_REQUESTREMARKS` rows; "Update Remarks" needs text | Cosmetic, no lost data |
| D8 | Setup duplicate checks also on edit (own row ignored) | YA checked only on insert |
| D9 | Forward validates first (admin, items, issue type) and changes nothing on failure; dispatch item unit = "" | YA deactivated the assignment first and then failed on `dr["UNIT"]` (no such column in the table script) after the dispatch had already been submitted |
| D10 | Attachments never overwrite, script types blocked, 20 MB, download only via `/Service/Attachment/{id}` | YA overwrote same-name files and served them publicly |
| D11 | New Service: service center and category required (with a message) | YA returned silently without a service center; "Select" (0) passed its category validator |
| D12 | Instant Service accessory list refresh uses the draft id | YA refreshed the list of `Session.RequestId` |
| D13 | Lists newest first; approver list and supervisor accessory list de-duplicated | An approver with several `DP_APPROVER` rows saw the same request twice |
| D14 | Machine name required on the Machine page | YA had no validator |
| D15 | Team member: the staff id must be an existing employee | YA did `Convert.ToInt64` (numeric ids only, no existence check) |
| D16 | Departments drop downs list all departments (as Dispatch) | `dalDepartment.GetByBusinessCenterId` was not provided |
| D17 | Status text "Wating" → "Waiting" | Typo |

## 5. YA behaviour kept as-is (please confirm — each is a one-line change if you want it different)

1. **Supervisor roles hard-coded:** roles 9 / 51 / 65 (lists, members) and 9 / 51 (service centers, teams) from session `RoleId`, as in YA.
2. **Teams in the Assign pop-up for roles 9 / 51 are filtered by `SUPERVISOR = USERID`** (UC_USERS.ID), not STAFFID — as in YA. If USERID ≠ STAFFID for those users they see no team.
3. **`INNER JOIN SC_MACHINE`** in the approval / assign / my lists: a request saved without a machine never appears there (query 1d). Constant `MachineJoin` in `ServiceRepository`.
4. **Supervisor "Assigned" list uses `SA.ISACTIVE = 0`** (YA) — it shows requests whose assignment was moved away. Looks unintended.
5. **Instant service:** FROMCENTERID / FROMDEPARTMENTID = the logged-in user's (YA ignored the chosen employee's). The Reject button stays hidden (it was always hidden in YA).
6. **Forward replaces the items of the user's own open Create Dispatch draft** (YA `DeleteDispatchItems`) — the pop-up warns about it. No mail is sent (as YA).
7. **New request sets `FRDSERVICECENTERID = SERVICECENTERID`** (second version of `dalServiceRequest.Update`), so new requests reach the center admin through the "forwarded" branch of the list query.
8. **Instant-service accessories** list only accessories of service centers where the user supervises a team (YA `GetByServiceCenterAndCategory`).
9. No delete anywhere except instant-service draft accessories (YA delete buttons were commented out).

## 6. Changed / created files

**Created:** `Models/ServiceModels.cs`, `Interface/Service/IServiceRepository.cs`, `Interface/Service/IServiceRepository.Setup.cs`,
`Repositories/Service/ServiceRepository.cs`, `Repositories/Service/ServiceRepository.Setup.cs`,
`Controllers/Service/ServiceController.cs`, `Controllers/Service/ServiceController.Setup.cs`, `Services/ServiceAttachmentStore.cs`,
`Views/Service/{ServiceList, NewService, InstantService, ViewService, ServiceCenter, Category, ServiceTeam, AddTeamMember, Machine, AccessoriesCategory, Accessories}.cshtml`,
`Interface/Dispatch/IDispatchRepository.Service.cs` + `Repositories/Dispatch/DispatchRepository.Service.cs` (new partial files: `ClearDraftItems` only),
`App_Data/Sql/Service_Menu.sql`, this report.
**Modified:** `Program.cs` (two DI lines). No existing Dispatch / Meeting / Admin file was edited.
**Reused:** `DatabaseService`, Dapper, `_Layout` + `app-standard.js` (SD.post / confirm / toast / initList / lock / esc), `IDispatchRepository` lookups + draft/submit, the Dispatch permission and attachment patterns.

## 7. Testing report

- **Not compiled here:** the sandbox has no .NET SDK and NuGet is blocked. Run `dotnet build` and send me the errors, if any.
- Static checks done: every `Url.Action(…, "Service")` in the views has a controller action; every `View("…")` exists;
  `IServiceRepository` 80/80 members implemented; every `IDispatchRepository` call exists; brace / parenthesis balance of all C# files.
- Suggested manual test (one user per role, test location):
  1. Setup: Service Center → Category → Service Team → Team Member → Machine → Accessories Category → Accessories.
  2. Requester: New Service (2 items, one with a file) → Save → SERVICEID shown → My Service Request.
  3. Approver (`DP_APPROVER` of the requester): Service Approval → Approve (and once Reject → Approve again).
  4. Center admin: Assign Service → Assign to the team supervisor; supervisor (role 9/51/65) → Assign to a member.
  5. Member: My Service List → ✓ → Complete with stop/start time. Requester → Waiting for Feedback → rate (→3) or Reject with reason (→4, revision +1) → member "Revised" (→2).
  6. Member: rate the user (→5 Completed). Supervisor: Add Accessories → add / edit an accessory.
  7. Instant Service (member) → Assign Service → Instant Service Approval → Approve (→2).
  8. Forward a request → dispatch appears in Dispatch Approval with the service items; request shows the dispatch id.

## 8. Change 2026-11-22 — Service Center approval, assignment by admin / supervisor, images

**Workflow now:** request saved → **Service Center Admin approves / rejects** (Assign Service → "Waiting for Approval", or Service Approval page)
→ **center admin or team supervisor assigns a team member** (Assign Service → "Un-Assigned") → service person completes → requester feedback → closed.

| Item | Before | Now |
|---|---|---|
| Who approves | line approver from `DP_APPROVER` (requester's location / company / department) | `SC_SERVICECENTER.CENTERADMIN` of the request's current center (the forwarded-to center when forwarded). `DP_APPROVER` is not used for service requests any more |
| Who assigns | center admin → team supervisor only; supervisors by role 9 / 51 / 65 (saw only legacy requests) | center admin **and** team supervisors of the center (from `SC_SERVICETEAM.SUPERVISOR`, no role numbers) assign directly to an active team member (the supervisor is selectable too) |
| Assign check | any of my centers | the request's own center only (another center = Forward); the request must be approved |
| Assigned list | admin: active assignment; supervisor: inactive (YA) | admin of the current center or supervisor of the assigned team, active assignment |
| Machine join | INNER (requests without machine were never listed) | LEFT (every request is listed) |
| Rejected | approver re-approves | center admin re-approves (Assign Service → "Rejected Request") |

Requests that were already waiting for the old approver now appear for their center admin automatically. Instant services are unchanged (center admin approval).

**Images:** new table `SC_SERVICEIMAGE` + `SQ_SC_SERVICEIMAGE` (`App_Data/Sql/Service_Images.sql`). Files in `Service:AttachmentFolder`.
New Service: add images to the open request before Save. View Service: gallery + preview for everybody who may open the request; people on the
request add more until it is completed; the uploader removes his own (soft delete). JPG/PNG/GIF/WEBP/BMP, file signature checked, 10 MB each,
20 per request, 10 per upload. Files: `Controllers/Service/ServiceController.Images.cs`, `Interface/Service/IServiceRepository.Images.cs`,
`Repositories/Service/ServiceRepository.Images.cs`, `ServiceAttachmentStore.SaveImageAsync`.

**Fix 2026-11-25 (images not selectable):** the picker was hidden because `Service:AttachmentFolder` was not set (store disabled).
Now the store falls back to `<content root>/App_Data/Uploads/Service` (created automatically, not public). The page always shows the
"Choose Image" file input; chosen images show preview + file name + size, are checked (JPG/JPEG/PNG/WEBP, max 10 MB) and are uploaded
in batches (≤ 10 files / ≤ 25 MB) - on New Service automatically when Save is pressed, before the request is saved.

## 9. Change 2026-11-25 — several supervisors per Service Team

- New child table `SC_SERVICETEAMSUPERVISOR` (ID, TEAMID → SC_SERVICETEAM, STAFFID, unique TEAMID+STAFFID) + `SQ_SC_SERVICETEAMSUPERVISOR`;
  existing `SC_SERVICETEAM.SUPERVISOR` values migrated (`App_Data/Sql/Service_TeamSupervisors.sql`). Nothing comma separated.
- `SC_SERVICETEAM.SUPERVISOR` is kept = the primary (first chosen) supervisor, written on every save, so YA keeps working.
- A person is a supervisor of a team when he is in the list OR in the SUPERVISOR column (`IsTeamSupervisor` in ServiceRepository):
  used for the Assign Service lists (un-assigned / assigned), centers + teams in the Assign pop-up, Add Accessories list and accessory choices,
  and who may open a request. The Assign pop-up lists every supervisor of the team (marked "(Supervisor)") next to the members.
- Approval is unchanged: the service center admin approves (section 8); supervisors assign after approval.
- Service Team page: searchable multi-select (Select2 + employee search; chip list without Select2); list shows all supervisors, primary marked.
  Team rows use LEFT JOIN to the primary supervisor (YA's INNER JOIN hid a team whose supervisor is no employee any more).

**Fix 2026-11-25 (supervisors not saved):** `app-standard.js` turns every `<select>` into a plain Select2 when the page is ready (the
`data-native` opt-out is not honoured), which replaced the supervisor picker's search and lost its values, so no supervisor id was posted.
The picker is now an own searchable multi-select (input + result list + chips, not a `<select>`). The controller also reads the ids from the
form as a safety net and shows the database reason on failure; the repository replaces the team's rows in the same transaction as the team
and verifies the count (mismatch = rollback).
