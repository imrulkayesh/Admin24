// Controllers/Admin/UserManagementController.cs
// UserManagement module (port of YA Pages/UserManagement):
//   /UserManagement/UserSetup        <- UserSetup.aspx         (create / edit user + employee data)
//   /UserManagement/UserStatusUpdate <- UserStatusUpdate.aspx  (same grid + Activate / Deactivate)
//   /UserManagement/UserRole         <- UserRole.aspx          (one user -> many roles, checkboxes)
//   /UserManagement/RoleSetup        <- RoleSetup.aspx         (UC_ROLESETUP CRUD)
//   /UserManagement/Module           <- Module.aspx            (UC_MODULE_COPY CRUD - Admin24's own menu)
//   /UserManagement/TaskManager      <- TaskManager.aspx       (UC_TASKMANAGER_COPY CRUD)
//   /UserManagement/TaskPermission   <- TaskPermission.aspx    (role -> checked menu tree, UC_TASKPERMISSION_COPY)
//   /UserManagement/ChangePassword   <- ChangePassword.aspx    (reset the legacy UC_USERS password)
// User Setup extra (new in Admin24): Excel bulk entry - template download (DownloadUserTemplate) + upload
//   (BulkUploadUsers): data is taken from the file as is; Staff IDs that already have a user are skipped.
// Excluded: ChangeStatus.aspx / Default.aspx (empty pages in YA).
using AlphaCare.Interface;
using AlphaCare.Models;
using AlphaCare.Services;   // UserBulkExcel
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Admin24.Controllers.Admin
{
    [Authorize]
    public class UserManagementController : Controller
    {
        private readonly IUserManagementRepository _repo;
        private readonly ILogger<UserManagementController> _logger;

        public UserManagementController(IUserManagementRepository repo, ILogger<UserManagementController> logger)
        {
            _repo = repo;
            _logger = logger;
        }

        private string StaffId => HttpContext.Session.GetString("STAFFID") ?? "";

        private bool Allowed(string url) => !string.IsNullOrWhiteSpace(StaffId) && _repo.HasMenuPermission(StaffId, url);

        private IActionResult? PageGuard(string url)
        {
            if (string.IsNullOrWhiteSpace(StaffId)) return RedirectToAction("Login", "Accounts");
            if (!Allowed(url)) return RedirectToAction("Denied", "Accounts");
            return null;
        }

        private JsonResult Fail(string message) => Json(new { success = false, message });

        // first line of the database error ("ORA-00001: unique constraint ... violated") - these are
        // admin-only configuration pages, so the admin sees why a save was refused instead of a blind
        // "please try again" (one of these hidden errors is how the Task Permission save bug went unseen)
        private static string DbReason(Exception ex)
        {
            string line = (ex.GetBaseException().Message ?? "").Split('\n')[0].Trim();
            if (line.Length > 180) line = line[..180] + "...";
            return line.Length > 0 ? "(" + line + ")" : "Please try again.";
        }

        private static string FirstPart(string? text) => (text ?? "").Trim().Split('-')[0].Trim();

        // =====================================================================================================
        // USER SETUP / USER STATUS UPDATE (same page; the second one adds the Activate / Deactivate buttons)
        // =====================================================================================================
        [HttpGet]
        public IActionResult UserSetup(int centerId = 0, string? search = null) =>
            UserPage("UserManagement/UserSetup", false, centerId, search);

        [HttpGet]
        public IActionResult UserStatusUpdate(int centerId = 0, string? search = null) =>
            UserPage("UserManagement/UserStatusUpdate", true, centerId, search);

        private IActionResult UserPage(string url, bool withStatusButtons, int centerId, string? search)
        {
            if (PageGuard(url) is { } guard) return guard;

            var vm = new UserSetupViewModel
            {
                WithStatusButtons = withStatusButtons,
                Search = (search ?? "").Trim(),
                Roles = _repo.GetRolesForUserSetup(_repo.IsSuperAdmin(StaffId)),
                Centers = _repo.Lookup(withStatusButtons ? "AllCenters" : "Centers"),   // old: UserSetup filtered LOCATIONSTATUS=1
                Companies = _repo.Lookup("Companies"),
                Departments = _repo.Lookup("Departments"),
                Designations = _repo.Lookup("Designations")
            };

            // old: opens with the user's own business center selected
            if (centerId <= 0) centerId = HttpContext.Session.GetInt32("BusinessCenterID") ?? 0;
            vm.CenterId = centerId;

            try
            {
                vm.Rows = vm.Search.Length > 0 ? _repo.SearchUsers(FirstPart(vm.Search))
                        : centerId > 0 ? _repo.GetUsers(centerId)
                        : new List<UserRow>();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "User list failed.");
                TempData["msg"] = "The user list could not be loaded. Please try again.";
            }

            ViewData["Title"] = withStatusButtons ? "User Status Update" : "User Setup";
            return View("UserSetup", vm);
        }

        // fills the form when the Edit button of a row is pressed (old btnEdit_Command)
        [HttpGet]
        public IActionResult GetUser(string? staffId)
        {
            if (!Allowed("UserManagement/UserSetup") && !Allowed("UserManagement/UserStatusUpdate"))
                return Json(new { found = false });
            var u = _repo.GetUserById(FirstPart(staffId));
            return u == null ? Json(new { found = false }) : Json(new { found = true, user = u });
        }

        [HttpGet]
        public IActionResult SearchStaff(string? term)
        {
            if (string.IsNullOrWhiteSpace(term) || term.Trim().Length < 2) return Json(new List<string>());
            return Json(_repo.SearchStaffIds(term.Trim()));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult SaveUser(SaveUserRequest r)
        {
            string url = r.IsEdit ? "UserManagement/UserStatusUpdate" : "UserManagement/UserSetup";
            if (!Allowed("UserManagement/UserSetup") && !Allowed(url)) return Fail("You are not allowed to change users.");

            r.StaffId = FirstPart(r.StaffId);
            r.Name = (r.Name ?? "").Trim();
            r.Mobile = (r.Mobile ?? "").Trim();
            r.Email = (r.Email ?? "").Trim();

            var errors = new List<string>();
            if (r.StaffId.Length == 0) errors.Add("Enter the Staff ID.");
            if (r.Name.Length == 0) errors.Add("Enter the Name.");
            if (r.RoleId <= 0) errors.Add("Select the Role.");
            if (r.CenterId <= 0) errors.Add("Select the Business Center.");
            if (r.CompanyId <= 0) errors.Add("Select the Company.");
            if (r.DepartmentId <= 0) errors.Add("Select the Department.");
            if (r.DesignationId <= 0) errors.Add("Select the Designation.");
            if (errors.Count > 0) return Fail(string.Join(" ", errors));

            try
            {
                if (!r.IsEdit)
                {
                    // old: duplicate staff id / username check first
                    if (_repo.UserExists(r.StaffId)) return Fail("This username/Staff ID already exists. Please try another.");
                    _repo.CreateUser(r, StaffId);
                    return Json(new { success = true, message = "User saved." });
                }
                if (!_repo.UserExists(r.StaffId)) return Fail("User not found. Please reload the page.");
                _repo.UpdateUser(r, StaffId);
                return Json(new { success = true, message = "User updated." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Save user failed. Staff={Staff} Edit={Edit}", r.StaffId, r.IsEdit);
                // admin-only page: show the database reason (as Module / Task Manager / Task Permission do)
                return Fail((r.IsEdit ? "Update failed. " : "Save failed. ") + DbReason(ex));
            }
        }

        // roles that the Excel bulk entry does not offer / accept (the single entry form is unchanged)
        private static readonly HashSet<string> BulkBlockedRoles = new(StringComparer.OrdinalIgnoreCase) { "superadmin", "admin", "systemadmin" };
        private static bool IsBulkBlockedRole(string? roleName) =>
            BulkBlockedRoles.Contains(new string((roleName ?? "").Where(char.IsLetterOrDigit).ToArray()));
        private List<SetupOption> BulkRoles() =>
            _repo.GetRolesForUserSetup(_repo.IsSuperAdmin(StaffId)).Where(o => !IsBulkBlockedRole(o.Text)).ToList();

        // the form's maxlength values (EM_EMPLOYEE / UC_USERS field sizes used by the page)
        private const int MaxStaffId = 50, MaxName = 100, MaxMobile = 50, MaxEmail = 100;
        private const int BulkMaxRows = 500;
        private const long BulkMaxBytes = 5 * 1024 * 1024;

        // =====================================================================================================
        // USER SETUP - EXCEL BULK ENTRY
        // =====================================================================================================
        // template with drop-downs filled from the same lists the User Setup form shows to this user
        [HttpGet]
        public IActionResult DownloadUserTemplate()
        {
            if (PageGuard("UserManagement/UserSetup") is { } guard) return guard;
            try
            {
                static List<string> Texts(List<SetupOption> list) =>
                    list.Select(o => (o.Text ?? "").Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

                byte[] bytes = UserBulkExcel.BuildTemplate(
                    Texts(BulkRoles()),                          // without Superadmin / Admin / Systemadmin
                    Texts(_repo.Lookup("Centers")),
                    Texts(_repo.Lookup("Companies")),
                    Texts(_repo.Lookup("Departments")),
                    Texts(_repo.Lookup("Designations")));
                return File(bytes, UserBulkExcel.ContentType, "UserSetup_BulkTemplate.xlsx");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "User bulk template failed.");
                TempData["msg"] = "The Excel template could not be created. Please try again.";
                return RedirectToAction("UserSetup");
            }
        }

        // upload: data is taken from the file as is (no HRIS). Every row is checked with the same rules as SaveUser
        // (+ lists, field sizes). A Staff ID that already has a user in the database, or that appears again further
        // down in the file, is SKIPPED (not saved); rows with errors are FAILED; only new valid rows are saved, one by
        // one with the same CreateUser as the single entry. checkOnly = run the same checks without saving.
        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(BulkMaxBytes + 64 * 1024)]
        public async Task<IActionResult> BulkUploadUsers(IFormFile? file, bool checkOnly = false)
        {
            if (!Allowed("UserManagement/UserSetup")) return Fail("You are not allowed to create users.");
            if (file == null || file.Length == 0) return Fail("Choose the filled Excel file (.xlsx).");
            if (!string.Equals(Path.GetExtension(file.FileName), ".xlsx", StringComparison.OrdinalIgnoreCase))
                return Fail("Only Excel .xlsx files are accepted. Please use the downloaded template.");
            if (file.Length > BulkMaxBytes) return Fail("The file is larger than 5 MB.");

            UserBulkExcel.ReadResult sheet;
            try
            {
                using var ms = new MemoryStream();
                await file.CopyToAsync(ms);
                ms.Position = 0;
                sheet = UserBulkExcel.Read(ms, BulkMaxRows);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "User bulk upload: unreadable file {File}", file.FileName);
                return Fail("The file could not be read. Please save it as Excel Workbook (.xlsx) from the downloaded template.");
            }

            if (sheet.MissingColumns.Count > 0)
                return Fail("Column(s) missing in the sheet \"Users\": " + string.Join(", ", sheet.MissingColumns) + ". Please use the downloaded template.");
            if (sheet.Rows.Count == 0) return Fail("The file has no user rows.");
            if (sheet.Rows.Count > BulkMaxRows) return Fail($"At most {BulkMaxRows} users per file. Please split the file.");

            // lists - same sources as the form (roles limited for non super admins, active centers only)
            Matcher roles, centers, companies, departments, designations;
            try
            {
                roles = new Matcher(BulkRoles());
                centers = new Matcher(_repo.Lookup("Centers"));
                companies = new Matcher(_repo.Lookup("Companies"));
                departments = new Matcher(_repo.Lookup("Departments"));
                designations = new Matcher(_repo.Lookup("Designations"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "User bulk upload: lookups failed.");
                return Fail("The lists could not be loaded. Please try again.");
            }

            var results = new List<BulkUserResultRow>();
            var toSave = new List<(BulkUserResultRow Res, SaveUserRequest Req)>();
            var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var row in sheet.Rows)
            {
                var req = new SaveUserRequest
                {
                    StaffId = FirstPart(row.Get("staffid")),
                    Name = row.Get("name"),
                    Mobile = row.Get("mobile"),
                    Email = row.Get("email"),
                    IsEdit = false
                };
                var res = new BulkUserResultRow { Row = row.RowNumber, StaffId = req.StaffId!, Name = req.Name!, Mobile = req.Mobile!, Email = req.Email! };
                results.Add(res);

                // duplicate inside the file: the first row counts, the later ones are skipped
                if (req.StaffId!.Length > 0)
                {
                    if (seen.TryGetValue(req.StaffId, out int firstRow))
                    {
                        res.Status = "Skipped"; res.Message = $"Duplicate - same Staff ID as row {firstRow} of the file.";
                        continue;
                    }
                    seen[req.StaffId] = row.RowNumber;
                }

                // same rules as SaveUser
                var errors = new List<string>();
                if (req.StaffId.Length == 0) errors.Add("Enter the Staff ID.");
                if (req.Name!.Length == 0) errors.Add("Enter the Name.");
                if (IsBulkBlockedRole(row.Get("role")))
                    errors.Add($"Role \"{row.Get("role")}\" cannot be given by Excel bulk entry - use the single entry form.");
                else
                    req.RoleId = Pick(roles, row.Get("role"), "Role", errors);
                req.CenterId = Pick(centers, row.Get("center"), "Business Center", errors);
                req.CompanyId = Pick(companies, row.Get("company"), "Company", errors);
                req.DepartmentId = Pick(departments, row.Get("department"), "Department", errors);
                req.DesignationId = Pick(designations, row.Get("designation"), "Designation", errors);

                // field sizes (as the form's maxlength) - a longer value would fail in the database
                if (req.StaffId.Length > MaxStaffId) errors.Add($"Staff ID is longer than {MaxStaffId} characters.");
                if (req.Name.Length > MaxName) errors.Add($"Name is longer than {MaxName} characters.");
                if (req.Mobile!.Length > MaxMobile) errors.Add($"Mobile is longer than {MaxMobile} characters.");
                if (req.Email!.Length > MaxEmail) errors.Add($"Email is longer than {MaxEmail} characters.");

                // existing record in the database (same check as the single entry: UC_USERS by Staff ID / username)
                if (req.StaffId.Length > 0 && req.StaffId.Length <= MaxStaffId)
                {
                    try
                    {
                        if (_repo.UserExists(req.StaffId))
                        {
                            res.Status = "Skipped"; res.Message = "Already exists in the database - not saved.";
                            continue;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "User bulk upload: exists check failed. Staff={Staff}", req.StaffId);
                        errors.Add("Could not check this Staff ID in the database. " + DbReason(ex));
                    }
                }

                if (errors.Count > 0) { res.Status = "Failed"; res.Message = string.Join(" ", errors); continue; }
                toSave.Add((res, req));
            }

            int created = 0;
            foreach (var (res, req) in toSave)
            {
                if (checkOnly) { res.Status = "Valid"; res.Message = "New - will be saved."; continue; }
                try
                {
                    if (_repo.UserExists(req.StaffId!))           // created meanwhile by someone else
                    {
                        res.Status = "Skipped"; res.Message = "Already exists in the database - not saved.";
                        continue;
                    }
                    _repo.CreateUser(req, StaffId);
                    res.Status = "Created";
                    created++;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "User bulk upload: create failed. Staff={Staff}", req.StaffId);
                    res.Status = "Failed";
                    res.Message = "Save failed. " + DbReason(ex);
                }
            }

            int skipped = results.Count(r => r.Status == "Skipped");
            int failed = results.Count(r => r.Status == "Failed");
            string message = checkOnly
                ? $"Checked {results.Count} row(s): {toSave.Count} new, {skipped} duplicate (skipped), {failed} with errors. Nothing was saved."
                : $"{created} new user(s) saved, {skipped} duplicate(s) skipped, {failed} row(s) with errors - out of {results.Count}.";
            _logger.LogInformation("User bulk upload by {By}: file={File} rows={Rows} created={Created} skipped={Skipped} failed={Failed} checkOnly={CheckOnly}",
                                   StaffId, file.FileName, results.Count, created, skipped, failed, checkOnly);

            // explicit lower-case names: Program.cs sets PropertyNamingPolicy = null (a class would be sent as Row / StaffId ...)
            return Json(new
            {
                success = true, checkOnly, total = results.Count, created, valid = toSave.Count, skipped, failed, message,
                rows = results.Select(r => new { row = r.Row, staffId = r.StaffId, name = r.Name, mobile = r.Mobile, email = r.Email, status = r.Status, message = r.Message })
            });
        }

        private static int Pick(Matcher m, string value, string label, List<string> errors)
        {
            if (value.Trim().Length == 0) { errors.Add($"Select the {label}."); return 0; }
            int id = m.Find(value, out string? problem);
            if (id <= 0) errors.Add(problem ?? $"{label} \"{value}\" is not in the list.");
            return id;
        }

        // a list value from the sheet: the text as shown in the drop-down (case / extra spaces ignored) or the ID
        private sealed class Matcher
        {
            private readonly Dictionary<string, List<int>> _byText = new();
            private readonly HashSet<int> _ids = new();

            public Matcher(IEnumerable<SetupOption> options)
            {
                foreach (var o in options)
                {
                    if (!int.TryParse(o.Value, out int id) || id <= 0) continue;
                    _ids.Add(id);
                    string key = Key(o.Text);
                    if (key.Length == 0) continue;
                    if (!_byText.TryGetValue(key, out var list)) _byText[key] = list = new List<int>();
                    if (!list.Contains(id)) list.Add(id);
                }
            }

            private static string Key(string? text) =>
                string.Join(" ", (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

            public int Find(string value, out string? problem)
            {
                problem = null;
                if (_byText.TryGetValue(Key(value), out var list))
                {
                    if (list.Count == 1) return list[0];
                    problem = $"\"{value}\" matches more than one entry - write its ID instead ({string.Join(" / ", list)}).";
                    return 0;
                }
                if (int.TryParse(value.Trim(), out int id) && _ids.Contains(id)) return id;
                return 0;
            }
        }

        // old btnActive_Command / btnInactive_Command (UserStatusUpdate page only)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult SetUserStatus(string? staffId, bool active)
        {
            if (!Allowed("UserManagement/UserStatusUpdate")) return Fail("You are not allowed to change the user status.");
            string id = FirstPart(staffId);
            if (id.Length == 0) return Fail("Staff ID is missing.");
            try
            {
                return _repo.SetUserActive(id, active) > 0
                    ? Json(new { success = true, message = active ? "User activated successfully." : "User deactivated successfully." })
                    : Fail("User not found. Please reload the page.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "User status change failed. Staff={Staff}", id);
                return Fail("The status could not be changed. Please try again.");
            }
        }

        // =====================================================================================================
        // USER ROLE (old UserRole.aspx: one user -> many roles)
        // =====================================================================================================
        [HttpGet]
        public IActionResult UserRole()
        {
            if (PageGuard("UserManagement/UserRole") is { } guard) return guard;
            ViewData["Title"] = "User Role";
            return View(new UserRoleViewModel { Roles = _repo.GetAllRoles() });
        }

        // the checkboxes of the typed user (old tbxUserName_OnTextChanged)
        [HttpGet]
        public IActionResult GetUserRoles(string? staffId)
        {
            if (!Allowed("UserManagement/UserRole")) return Json(new { found = false });
            string id = FirstPart(staffId);
            string? name = id.Length > 0 ? _repo.GetEmployeeName(id) : null;
            if (name == null) return Json(new { found = false });
            return Json(new { found = true, staffId = id, name, roleIds = _repo.GetUserRoleIds(id) });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult SaveUserRoles(string? staffId, List<int>? roleIds)
        {
            if (!Allowed("UserManagement/UserRole")) return Fail("You are not allowed to change user roles.");
            string id = FirstPart(staffId);
            if (id.Length == 0) return Fail("Enter the Staff ID.");
            if (_repo.GetEmployeeName(id) == null) return Fail("Employee not found.");
            if (roleIds == null || roleIds.Count == 0) return Fail("Please select at least one Role!");
            try
            {
                _repo.SaveUserRoles(id, roleIds, StaffId);
                return Json(new { success = true, message = "User roles saved." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Save user roles failed. Staff={Staff}", id);
                return Fail("Save failed. Please try again.");
            }
        }

        // =====================================================================================================
        // ROLE SETUP (old RoleSetup.aspx)
        // =====================================================================================================
        [HttpGet]
        public IActionResult RoleSetup()
        {
            if (PageGuard("UserManagement/RoleSetup") is { } guard) return guard;
            ViewData["Title"] = "Role Setup";
            return View(new RoleSetupViewModel { Parents = _repo.GetRoleParents(), Rows = _repo.GetRoles() });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult SaveRole(int id, string? name, string? description, int parentId)
        {
            if (!Allowed("UserManagement/RoleSetup")) return Fail("You are not allowed to change roles.");
            name = (name ?? "").Trim();
            description = (description ?? "").Trim();
            if (name.Length == 0) return Fail("Enter the Role name.");
            if (name.Length > 50) return Fail("The Role name is too long (maximum 50 characters).");
            if (description.Length > 150) return Fail("The Description is too long (maximum 150 characters).");
            try
            {
                if (_repo.RoleNameExists(name, id)) return Fail("This Role already exists. Please try another.");
                int priority = _repo.GetRolePriority(parentId) + 1;         // old: parent's priority + 1
                if (id > 0)
                {
                    if (_repo.GetRole(id) == null) return Fail("Role not found. Please reload the page.");
                    _repo.UpdateRole(id, name, description, parentId, priority, StaffId);
                    return Json(new { success = true, message = "Role updated." });
                }
                _repo.InsertRole(name, description, parentId, priority, StaffId);
                return Json(new { success = true, message = "Role saved." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Save role failed. Id={Id}", id);
                return Fail("Save failed. Please try again.");
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult DeleteRole(int id)
        {
            if (!Allowed("UserManagement/RoleSetup")) return Fail("You are not allowed to change roles.");
            try
            {
                return _repo.DeleteRole(id) > 0 ? Json(new { success = true, message = "Role deleted." })
                                                : Fail("Role not found. Please reload the page.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Delete role failed. Id={Id}", id);
                return Fail("Delete failed. The role is probably in use.");
            }
        }

        // =====================================================================================================
        // MODULE (old Module.aspx -> UC_MODULE_COPY, Admin24's own module list)
        // =====================================================================================================
        [HttpGet]
        public IActionResult Module()
        {
            if (PageGuard("UserManagement/Module") is { } guard) return guard;
            ViewData["Title"] = "Module";
            return View(_repo.GetModules());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult SaveModule(int id, string? name, string? url, string? icon, int order)
        {
            if (!Allowed("UserManagement/Module")) return Fail("You are not allowed to change modules.");
            name = (name ?? "").Trim();
            url = (url ?? "").Trim();
            icon = (icon ?? "").Trim();
            if (name.Length == 0) return Fail("Enter the Module name.");
            if (name.Length > 50) return Fail("The Module name is too long (maximum 50 characters).");
            if (url.Length > 150) return Fail("The URL is too long (maximum 150 characters).");
            if (icon.Length > 50) return Fail("The Icon is too long (maximum 50 characters).");
            try
            {
                if (_repo.ModuleNameExists(name, id)) return Fail("This Module already exists. Please try another.");
                if (id > 0)
                {
                    if (_repo.GetModule(id) == null) return Fail("Module not found. Please reload the page.");
                    _repo.UpdateModule(id, name, order, url, icon, StaffId);
                    return Json(new { success = true, message = "Module updated." });
                }
                _repo.InsertModule(name, order, url, icon, StaffId);
                return Json(new { success = true, message = "Module saved." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Save module failed. Id={Id}", id);
                return Fail("Save failed. " + DbReason(ex));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult DeleteModule(int id)
        {
            if (!Allowed("UserManagement/Module")) return Fail("You are not allowed to change modules.");
            try
            {
                return _repo.DeleteModule(id) > 0 ? Json(new { success = true, message = "Module deleted." })
                                                  : Fail("Module not found. Please reload the page.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Delete module failed. Id={Id}", id);
                return Fail("Delete failed. The module is probably in use.");
            }
        }

        // =====================================================================================================
        // TASK MANAGER (old TaskManager.aspx -> UC_TASKMANAGER_COPY, Admin24's own menu entries)
        // =====================================================================================================
        [HttpGet]
        public IActionResult TaskManager(int moduleId = 0)
        {
            if (PageGuard("UserManagement/TaskManager") is { } guard) return guard;

            var vm = new TaskSetupViewModel { Modules = _repo.GetModules().Select(m => new SetupOption { Value = m.ID.ToString(), Text = m.MODULENAME ?? "" }).ToList() };
            if (vm.Modules.All(m => m.Value != moduleId.ToString()))
                moduleId = int.TryParse(vm.Modules.FirstOrDefault()?.Value, out int first) ? first : 0;
            vm.ModuleId = moduleId;
            vm.Parents = _repo.GetRootTasks(moduleId);
            vm.Rows = moduleId > 0 ? _repo.GetTasks(moduleId) : new List<TaskRow>();

            ViewData["Title"] = "Task Manager";
            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult SaveTask(int id, string? titleEng, string? titleBan, string? url, int parentId, int order, string? icon, int moduleId)
        {
            if (!Allowed("UserManagement/TaskManager")) return Fail("You are not allowed to change menu entries.");
            titleEng = (titleEng ?? "").Trim();
            titleBan = (titleBan ?? "").Trim();
            url = (url ?? "").Trim();
            icon = (icon ?? "").Trim();
            if (titleEng.Length == 0) return Fail("Enter the Title (English).");
            if (titleEng.Length > 100 || titleBan.Length > 100) return Fail("The Title is too long (maximum 100 characters).");
            if (url.Length > 150) return Fail("The URL is too long (maximum 150 characters).");
            if (icon.Length > 50) return Fail("The Icon is too long (maximum 50 characters).");
            if (moduleId <= 0) return Fail("Select the Module.");
            try
            {
                var t = new TaskRow
                {
                    ID = id, TEXTENG = titleEng, TEXTBAN = titleBan.Length == 0 ? titleEng : titleBan,
                    URL = url, PARENTID = parentId, ORDERCOLUMN = order, ICON = icon, MODULEID = moduleId
                };
                if (id > 0)
                {
                    if (_repo.GetTask(id) == null) return Fail("Menu entry not found. Please reload the page.");
                    _repo.UpdateTask(t, StaffId);
                    return Json(new { success = true, message = "Menu entry updated." });
                }
                _repo.InsertTask(t, StaffId);
                return Json(new { success = true, message = "Menu entry saved." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Save task failed. Id={Id}", id);
                return Fail("Save failed. " + DbReason(ex));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult DeleteTask(int id)
        {
            if (!Allowed("UserManagement/TaskManager")) return Fail("You are not allowed to change menu entries.");
            try
            {
                return _repo.DeleteTask(id) > 0 ? Json(new { success = true, message = "Menu entry deleted." })
                                                : Fail("Menu entry not found. Please reload the page.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Delete task failed. Id={Id}", id);
                return Fail("Delete failed. The entry is probably in use.");
            }
        }

        // =====================================================================================================
        // TASK PERMISSION (old TaskPermission.aspx -> UC_TASKPERMISSION_COPY)
        // =====================================================================================================
        [HttpGet]
        public IActionResult TaskPermission(int roleId = 0)
        {
            if (PageGuard("UserManagement/TaskPermission") is { } guard) return guard;

            var vm = new TaskPermissionViewModel { Roles = _repo.GetRoleParents(), RoleId = roleId };
            vm.Tree = _repo.GetTaskTree(roleId);

            ViewData["Title"] = "Task Permission";
            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult SaveTaskPermission(int roleId, List<int>? taskIds)
        {
            if (!Allowed("UserManagement/TaskPermission")) return Fail("You are not allowed to change permissions.");
            if (roleId <= 0) return Fail("Select the Role.");
            try
            {
                // old rule: a parent with any checked child is stored too (the menu needs the parent row)
                var ids = (taskIds ?? new List<int>()).ToHashSet();
                foreach (var root in _repo.GetTaskTree(0))
                    if (root.Children.Any(c => ids.Contains(c.ID))) ids.Add(root.ID);

                _repo.SaveTaskPermissions(roleId, ids.ToList(), StaffId);
                return Json(new { success = true, message = "Permissions saved." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Save task permission failed. Role={RoleId}", roleId);
                return Fail("Save failed. " + DbReason(ex));
            }
        }

        // =====================================================================================================
        // CHANGE PASSWORD (old ChangePassword.aspx - resets the legacy UC_USERS password)
        // =====================================================================================================
        [HttpGet]
        public IActionResult ChangePassword(string? userId = null)
        {
            if (string.IsNullOrWhiteSpace(StaffId)) return RedirectToAction("Login", "Accounts");
            // old page: ?UserId=... resets that user, otherwise your own account (no menu permission check in YA either)
            ViewBag.UserId = string.IsNullOrWhiteSpace(userId) ? (HttpContext.Session.GetString("USERNAME") ?? "") : userId.Trim();
            ViewData["Title"] = "Change Password";
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult SaveChangePassword(string? userId, string? password, string? confirm)
        {
            if (string.IsNullOrWhiteSpace(StaffId)) return Fail("Your session has expired. Please log in again.");
            userId = (userId ?? "").Trim();
            // old rule: only the match of the two boxes was checked
            if (string.IsNullOrEmpty(password) || password != confirm) return Fail("Password and confirm password does not match");
            if (userId.Length == 0) return Fail("The user is missing.");
            // resetting someone ELSE's password still needs the page permission (YA relied on the menu link)
            string self = HttpContext.Session.GetString("USERNAME") ?? "";
            if (!userId.Equals(self, StringComparison.OrdinalIgnoreCase) && !Allowed("UserManagement/ChangePassword"))
                return Fail("You are not allowed to reset another user's password.");
            try
            {
                return _repo.ChangePassword(userId, password) > 0
                    ? Json(new { success = true, message = "Password changed successfully." })
                    : Fail("User not found.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Change password failed for {User}", userId);
                return Fail("The password could not be changed. Please try again.");
            }
        }
    }
}
