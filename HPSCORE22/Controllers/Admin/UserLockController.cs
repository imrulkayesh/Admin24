// Controllers/Admin/UserLockController.cs
// User lock monitoring (read-only, admin):
//   /UserLock/Report          - User Lock Count Report: user id, login, name, location, lock count, last lock date,
//                               account status (ISACTIVE = 0 locked, INACTIVETYPE = 'Dispatch' gate-check lock),
//                               live pending gate-check dispatches; high lock counts highlighted; Excel (CSV)
//   /UserLock/LocationReport  - Location-wise: total / locked / gate-check pending users per location (BS_BUSINESSCENTER);
//                               every number drills down to the user report filtered on that location; Excel (CSV)
// Permission: UC_TASKMANAGER_COPY URLs 'UserLock/Report' and 'UserLock/LocationReport' (script
// App_Data/Sql/UserLockReports_Menu.sql); a super admin always may. Nothing here changes UC_USERS.
using AlphaCare.Interface;
using AlphaCare.Models;
using AlphaCare.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using C = AlphaCare.Models.DispatchReportColumn;

namespace QCMS.Controllers
{
    [Authorize]
    public class UserLockController : Controller
    {
        public const int MaxRows = 5000;

        private readonly IUserLockReportRepository _repo;
        private readonly ILogger<UserLockController> _logger;

        public UserLockController(IUserLockReportRepository repo, ILogger<UserLockController> logger)
        {
            _repo = repo;
            _logger = logger;
        }

        private string StaffId => HttpContext.Session.GetString("STAFFID") ?? "";

        private IActionResult? PageGuard(string url)
        {
            if (string.IsNullOrWhiteSpace(StaffId)) return RedirectToAction("Login", "Accounts");
            try
            {
                if (!_repo.HasMenuPermission(StaffId, url)) return RedirectToAction("Denied", "Accounts");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "User lock report: permission check failed");
                return RedirectToAction("Denied", "Accounts");
            }
            return null;
        }

        private static (DateTime? From, DateTime? To) Range(DateTime? from, DateTime? to)
        {
            if (from.HasValue && to.HasValue && to < from) return (to, from);
            return (from, to);
        }

        private static int High(int high) => high is >= 1 and <= 1000 ? high : 3;

        // =====================================================================================================
        // 1. USER LOCK COUNT REPORT
        // =====================================================================================================
        [HttpGet]
        public IActionResult Report(UserLockFilter f, int export = 0)
        {
            if (PageGuard("UserLock/Report") is { } guard) return guard;

            f ??= new UserLockFilter();
            (f.From, f.To) = Range(f.From, f.To);
            f.High = High(f.High);
            f.Status = UserLockStatus.Values.Contains(f.Status) ? f.Status : UserLockStatus.LockedOrEver;
            f.User = string.IsNullOrWhiteSpace(f.User) ? null : f.User.Trim()[..Math.Min(f.User.Trim().Length, 100)];

            var vm = new UserLockReportViewModel { Filter = f, MaxRows = MaxRows };
            try
            {
                vm.Locations = _repo.Locations();
                vm.LocationName = f.CenterId > 0 ? vm.Locations.FirstOrDefault(l => l.Value == f.CenterId.ToString())?.Text
                                : f.CenterId == -1 ? "No location" : null;
                vm.Rows = _repo.Users(f, MaxRows);        // opens with the default filter: locked now or ever locked
                vm.Searched = true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "User lock report failed");
                vm.Message = "The report could not be loaded. Please try again.";
            }

            if (export == 1 && vm.Searched)
            {
                var cols = new List<C>
                {
                    new("USER_ID", "User ID"), new("USERNAME", "Login"), new("EMPLOYEENAME", "User Name"), new("CENTERNAME", "Location"),
                    new("DEPARTMENT", "Department"), new("DESIGNATION", "Designation"), new("LOCKCOUNT", "Lock Count", "num"),
                    new("LASTLOCKDATE", "Last Lock Date", "date"), new("STATUS", "Account Status"), new("INACTIVETYPE", "Lock Type"),
                    new("PENDING_GATE", "Pending Gate Check (now)", "num"), new("HIGH", "High Lock Count")
                };
                var rows = vm.Rows.Select(r => (IDictionary<string, object?>)new Dictionary<string, object?>
                {
                    ["USER_ID"] = r.USER_ID, ["USERNAME"] = r.USERNAME, ["EMPLOYEENAME"] = r.EMPLOYEENAME,
                    ["CENTERNAME"] = r.CENTERNAME ?? "No location", ["DEPARTMENT"] = r.DEPARTMENT, ["DESIGNATION"] = r.DESIGNATION,
                    ["LOCKCOUNT"] = r.LOCKCOUNT, ["LASTLOCKDATE"] = r.LASTLOCKDATE, ["STATUS"] = r.AccountStatus,
                    ["INACTIVETYPE"] = r.INACTIVETYPE, ["PENDING_GATE"] = r.PENDING_GATE, ["HIGH"] = r.LOCKCOUNT >= f.High ? "Yes" : ""
                }).ToList();
                string title = "User Lock Count Report" + (vm.LocationName != null ? " - " + vm.LocationName : "");
                return File(DispatchReportCsv.Build(title, cols, rows), "text/csv", $"UserLockReport_{DateTime.Now:yyyyMMddHHmm}.csv");
            }

            ViewData["Title"] = "User Lock Count Report";
            return View(vm);
        }

        // =====================================================================================================
        // 2. LOCATION-WISE USER LOCK REPORT
        // =====================================================================================================
        [HttpGet]
        public IActionResult LocationReport(DateTime? from, DateTime? to, int centerId = 0, int high = 3, int all = 0, int export = 0)
        {
            if (PageGuard("UserLock/LocationReport") is { } guard) return guard;

            (from, to) = Range(from, to);
            var vm = new LocationLockViewModel { From = from, To = to, CenterId = centerId, High = High(high), OnlyWithLocks = all != 1 };
            try
            {
                vm.Locations = _repo.Locations();
                vm.Rows = _repo.ByLocation(from, to, centerId, vm.High, vm.OnlyWithLocks);
                vm.Searched = true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Location-wise user lock report failed");
                vm.Message = "The report could not be loaded. Please try again.";
            }

            if (export == 1 && vm.Searched)
            {
                var cols = new List<C>
                {
                    new("CENTERCODE", "Code"), new("CENTERNAME", "Location"), new("TOTAL_USERS", "Total Users", "num"),
                    new("ACTIVE_USERS", "Active", "num"), new("LOCKED_USERS", "Locked Users", "num"),
                    new("GATE_USERS", "Dispatch Gate Check Pending Users", "num"), new("OTHER_LOCKED", "Other Locked", "num"),
                    new("EVER_LOCKED", "Ever Locked", "num"), new("HIGH_USERS", $"Lock Count >= {vm.High}", "num"),
                    new("TOTAL_LOCKS", "Total Locks", "num"), new("LAST_LOCK", "Last Lock", "date")
                };
                var rows = vm.Rows.Select(r => (IDictionary<string, object?>)new Dictionary<string, object?>
                {
                    ["CENTERCODE"] = r.CENTERCODE, ["CENTERNAME"] = r.CENTERNAME ?? "No location", ["TOTAL_USERS"] = r.TOTAL_USERS,
                    ["ACTIVE_USERS"] = r.ACTIVE_USERS, ["LOCKED_USERS"] = r.LOCKED_USERS, ["GATE_USERS"] = r.GATE_USERS,
                    ["OTHER_LOCKED"] = r.OTHER_LOCKED, ["EVER_LOCKED"] = r.EVER_LOCKED, ["HIGH_USERS"] = r.HIGH_USERS,
                    ["TOTAL_LOCKS"] = r.TOTAL_LOCKS, ["LAST_LOCK"] = r.LAST_LOCK
                }).ToList();
                string period = from.HasValue || to.HasValue ? $" ({from:dd-MMM-yyyy} - {to:dd-MMM-yyyy})" : "";
                return File(DispatchReportCsv.Build("Location-wise User Lock Report" + period, cols, rows),
                            "text/csv", $"UserLockByLocation_{DateTime.Now:yyyyMMddHHmm}.csv");
            }

            ViewData["Title"] = "Location-wise User Lock Report";
            return View(vm);
        }
    }
}
