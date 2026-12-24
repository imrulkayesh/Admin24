// Controllers/Admin/ErrorLogController.cs
// Centralized error log - admin pages over APP_ERROR_LOG (script: App_Data/Sql/APP_ERROR_LOG.sql):
//   /ErrorLog/Index    - search + filters (date, level, type, module, status, user, text / Error ID) + Excel (CSV)
//   /ErrorLog/Details  - one error with its stack trace; mark Resolved / Ignored / New with remarks
//   /ErrorLog/Report   - date-wise counts, errors per module, most frequent errors + Excel (CSV)
// Admin only: permission-checked server side like the other admin pages (UC_TASKMANAGER_COPY URLs
// 'ErrorLog/Index' and 'ErrorLog/Report'); a super admin (ROLEID = 1) always may.
using AlphaCare.Interface;
using AlphaCare.Models;
using AlphaCare.Services;
using AlphaCare.Services.ErrorLogging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using C = AlphaCare.Models.DispatchReportColumn;

namespace QCMS.Controllers
{
    [Authorize]
    public class ErrorLogController : Controller
    {
        public const int ListMaxRows = 2000;
        private const string TableHint = "Has the APP_ERROR_LOG table been created (App_Data/Sql/APP_ERROR_LOG.sql)?";

        private static readonly string[] Levels = { "Warning", "Error", "Critical" };
        private static readonly string[] Types = { "Application", "Database", "API", "Email" };
        private static readonly string[] Statuses = { "NEW", "RESOLVED", "IGNORED" };

        private readonly IErrorLogRepository _repo;
        private readonly ErrorLogQueue _queue;
        private readonly ErrorLogOptions _options;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<ErrorLogController> _logger;

        public ErrorLogController(IErrorLogRepository repo, ErrorLogQueue queue, ErrorLogOptions options,
                                  IWebHostEnvironment env, ILogger<ErrorLogController> logger)
        {
            _repo = repo;
            _queue = queue;
            _options = options;
            _env = env;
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
                _logger.LogError(ex, "Error log page: permission check failed");
                return RedirectToAction("Denied", "Accounts");
            }
            return null;
        }

        private bool Allowed(string url)
        {
            if (string.IsNullOrWhiteSpace(StaffId)) return false;
            try { return _repo.HasMenuPermission(StaffId, url); }
            catch { return false; }
        }

        private static string Pick(string? value, string[] allowed) =>
            allowed.FirstOrDefault(a => string.Equals(a, value?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "";

        private static string? Clip(string? s, int max)
        {
            s = (s ?? "").Trim();
            return s.Length == 0 ? null : (s.Length > max ? s[..max] : s);
        }

        // =====================================================================================================
        // LIST
        // =====================================================================================================
        [HttpGet]
        public IActionResult Index(ErrorLogFilter f, int run = 0, int export = 0)
        {
            if (PageGuard("ErrorLog/Index") is { } guard) return guard;

            f ??= new ErrorLogFilter();
            f.Level = Pick(f.Level, Levels);
            f.Type = Pick(f.Type, Types);
            f.Status = Pick(f.Status, Statuses);
            f.Handled = f.Handled is "Y" or "N" ? f.Handled : "";
            f.Module = Clip(f.Module, 50) ?? "";
            f.Text = Clip(f.Text, 200);
            f.User = Clip(f.User, 100);

            bool searching = run == 1 || export == 1;
            if (!searching) { f.From = DateTime.Today.AddDays(-6); f.To = DateTime.Today; f.Status = "NEW"; }   // first opening: open errors of 7 days
            if (f.From.HasValue && f.To.HasValue && f.To < f.From) (f.From, f.To) = (f.To, f.From);

            var vm = new ErrorLogListViewModel { Filter = f, MaxRows = ListMaxRows, Dropped = _queue.Dropped, Throttled = _queue.Throttled };
            vm.PendingFiles = PendingFallbackFiles();
            try
            {
                vm.Modules = _repo.Modules();
                vm.CanTest = _repo.IsSuperAdmin(StaffId);
                vm.Rows = _repo.Search(f, ListMaxRows);
                vm.Searched = true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error log list failed");
                vm.Message = "The error log could not be loaded. " + TableHint;
            }

            if (export == 1 && vm.Searched)
            {
                var cols = new List<C>
                {
                    new("ERROR_ID", "Error ID"), new("LOG_TIME", "Time", "date"), new("LOG_LEVEL", "Level"), new("ERROR_TYPE", "Type"),
                    new("HANDLED", "Handled"), new("MODULE", "Module"), new("CONTROLLER", "Controller"), new("ACTION", "Action"),
                    new("HTTP_METHOD", "Method"), new("REQUEST_URL", "URL"), new("STAFF_ID", "Staff ID"), new("USER_NAME", "User"),
                    new("EXCEPTION_TYPE", "Exception"), new("ERROR_CODE", "Code"), new("MESSAGE", "Message"), new("STATUS", "Status")
                };
                var rows = vm.Rows.Select(r => (IDictionary<string, object?>)new Dictionary<string, object?>
                {
                    ["ERROR_ID"] = r.ERROR_ID, ["LOG_TIME"] = r.LOG_TIME, ["LOG_LEVEL"] = r.LOG_LEVEL, ["ERROR_TYPE"] = r.ERROR_TYPE,
                    ["HANDLED"] = r.IS_HANDLED == "N" ? "Unhandled" : "Handled", ["MODULE"] = r.MODULE, ["CONTROLLER"] = r.CONTROLLER,
                    ["ACTION"] = r.ACTION, ["HTTP_METHOD"] = r.HTTP_METHOD, ["REQUEST_URL"] = r.REQUEST_URL, ["STAFF_ID"] = r.STAFF_ID,
                    ["USER_NAME"] = r.USER_NAME, ["EXCEPTION_TYPE"] = r.EXCEPTION_TYPE, ["ERROR_CODE"] = r.ERROR_CODE,
                    ["MESSAGE"] = r.MESSAGE, ["STATUS"] = r.STATUS
                }).ToList();
                return File(DispatchReportCsv.Build("Error Log", cols, rows), "text/csv", $"ErrorLog_{DateTime.Now:yyyyMMddHHmm}.csv");
            }

            ViewData["Title"] = "Error Log";
            return View(vm);
        }

        private int PendingFallbackFiles()
        {
            try
            {
                string folder = ErrorLogWriter.FallbackFolder(_options, _env);
                return Directory.Exists(folder) ? Directory.GetFiles(folder, "error-log-*.jsonl").Length : 0;
            }
            catch { return 0; }
        }

        // =====================================================================================================
        // DETAILS + STATUS
        // =====================================================================================================
        [HttpGet]
        public IActionResult Details(string? id)
        {
            if (PageGuard("ErrorLog/Index") is { } guard) return guard;
            ErrorLogDetail? d = null;
            try { d = _repo.Get(id ?? ""); }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error log details failed for {ErrorId}", id);
                TempData["ErrMsg"] = "The error could not be loaded. " + TableHint;
                return RedirectToAction("Index");
            }
            if (d == null)
            {
                TempData["ErrMsg"] = $"Error ID \"{Clip(id, 30)}\" was not found.";
                return RedirectToAction("Index");
            }
            ViewData["Title"] = "Error " + d.ERROR_ID;
            return View(d);
        }

        // Resolved / Ignored / New (re-open) for one or more errors (Details page and the list's check boxes)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult SetStatus(string? ids, string? status, string? remarks)
        {
            if (!Allowed("ErrorLog/Index")) return Json(new { success = false, message = "You are not allowed to change the error log." });
            string st = Pick(status, Statuses);
            if (st.Length == 0) return Json(new { success = false, message = "Choose a status." });
            var list = (ids ?? "").Split(new[] { ',', ';', ' ', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
                                  .Select(x => x.Trim().ToUpperInvariant()).Where(x => x.Length is > 0 and <= 30).Distinct().Take(500).ToList();
            if (list.Count == 0) return Json(new { success = false, message = "Select at least one error." });
            try
            {
                int n = _repo.SetStatus(list, st, Clip(remarks, 500), StaffId);
                string word = st == "NEW" ? "re-opened" : st.ToLowerInvariant();
                return Json(new { success = true, message = $"{n} error(s) {word}." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error log status change failed");
                return Json(new { success = false, message = "The status could not be saved. Please try again." });
            }
        }

        // super admin: writes a test entry (incl. fake secrets that must come out masked) to check the whole chain
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Test()
        {
            bool ok;
            try { ok = !string.IsNullOrWhiteSpace(StaffId) && _repo.IsSuperAdmin(StaffId); }
            catch { ok = false; }
            if (!ok) return Json(new { success = false, message = "Only a super admin can log a test error." });

            try
            {
                throw new InvalidOperationException(
                    "Error log test - these values must appear masked: password=Test@123 token=abc.def.ghi test.user@example.com 01712345678");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error log test entry requested by an administrator");
            }
            string? errorId = ErrorLogCapture.GetErrorId(HttpContext);
            return Json(new
            {
                success = errorId != null,
                errorId,
                message = errorId != null
                    ? $"Test error {errorId} queued - it appears in the list within a few seconds (Search again)."
                    : "The test error was not queued (error log disabled in appsettings, or the same test was repeated too often)."
            });
        }

        // =====================================================================================================
        // DATE-WISE REPORT
        // =====================================================================================================
        [HttpGet]
        public IActionResult Report(DateTime? from, DateTime? to, int export = 0)
        {
            if (PageGuard("ErrorLog/Report") is { } guard) return guard;

            DateTime t = (to ?? DateTime.Today).Date, fr = (from ?? t.AddDays(-29)).Date;
            if (t < fr) (fr, t) = (t, fr);
            if ((t - fr).TotalDays > 366) fr = t.AddDays(-366);

            var vm = new ErrorReportViewModel { From = fr, To = t };
            try { vm = _repo.Report(fr, t); }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error log report failed");
                vm.Message = "The report could not be loaded. " + TableHint;
            }

            if (export == 1 && vm.Loaded)
            {
                var cols = new List<C>
                {
                    new("DAY", "Date"), new("TOTAL", "Total", "num"), new("CRITICAL_COUNT", "Critical", "num"), new("ERROR_COUNT", "Error", "num"),
                    new("WARNING_COUNT", "Warning", "num"), new("DB_COUNT", "Database", "num"), new("API_COUNT", "API", "num"),
                    new("APP_COUNT", "Application", "num"), new("UNHANDLED_COUNT", "Unhandled", "num"), new("OPEN_COUNT", "Open", "num"),
                    new("USERS_COUNT", "Users affected", "num")
                };
                var rows = vm.Days.Select(d => (IDictionary<string, object?>)new Dictionary<string, object?>
                {
                    ["DAY"] = d.DAY.ToString("dd-MMM-yyyy"), ["TOTAL"] = d.TOTAL, ["CRITICAL_COUNT"] = d.CRITICAL_COUNT, ["ERROR_COUNT"] = d.ERROR_COUNT,
                    ["WARNING_COUNT"] = d.WARNING_COUNT, ["DB_COUNT"] = d.DB_COUNT, ["API_COUNT"] = d.API_COUNT, ["APP_COUNT"] = d.APP_COUNT,
                    ["UNHANDLED_COUNT"] = d.UNHANDLED_COUNT, ["OPEN_COUNT"] = d.OPEN_COUNT, ["USERS_COUNT"] = d.USERS_COUNT
                }).ToList();
                return File(DispatchReportCsv.Build($"Error Report {fr:dd-MMM-yyyy} - {t:dd-MMM-yyyy}", cols, rows),
                            "text/csv", $"ErrorReport_{fr:yyyyMMdd}_{t:yyyyMMdd}.csv");
            }

            ViewData["Title"] = "Error Report";
            return View(vm);
        }
    }
}
