// Controllers/HomeDashboardController.cs
// Data and management of the Admin 24/7 HOME page (Views/Home/Index.cshtml):
//   GET  /HomeDashboard/Data              notices, events, documents and the module KPI cards of the logged in user (JSON)
//   GET  /HomeDashboard/Details?kind=...  rows behind a KPI card (same JSON shape as /Dispatch/DashboardDetails)
//   GET  /HomeDashboard/Document/{id}     view (PDF inline) or ?download=1
//   GET  /HomeDashboard/Manage            Create / Edit / Delete / Publish notices, events, documents  (menu "HomeDashboard/Manage")
// Everybody who is logged in sees PUBLISHED items; only managers (menu permission, super admin always) change them.
// KPIs use the modules' own rules: Dispatch = DispatchDashboardSql (cards only, no recent list), Service = IServiceRepository.GetList,
// Meeting = the Meeting dashboard rules, Register Khata = its registers / open issues. A module's KPIs are shown only to
// users who have that module.
using AlphaCare.Interface;
using AlphaCare.Models;
using AlphaCare.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using System.Globalization;
using System.Text.RegularExpressions;

namespace QCMS.Controllers
{
    [Authorize]
    public class HomeDashboardController : Controller
    {
        private const string ManageUrl = "HomeDashboard/Manage";
        private const int MaxRows = 500;

        private readonly IHomeDashboardRepository _repo;
        private readonly IModuleRepository _modules;
        private readonly IServiceRepository _service;
        private readonly HomeDocumentStore _files;
        private readonly IMemoryCache _cache;
        private readonly ILogger<HomeDashboardController> _logger;

        public HomeDashboardController(IHomeDashboardRepository repo, IModuleRepository modules,
                                       IServiceRepository service, HomeDocumentStore files, IMemoryCache cache,
                                       ILogger<HomeDashboardController> logger)
        {
            _repo = repo;
            _modules = modules;
            _service = service;
            _files = files;
            _cache = cache;
            _logger = logger;
        }

        private string StaffId => HttpContext.Session.GetString("STAFFID") ?? "";
        private int RoleId => HttpContext.Session.GetInt32("RoleId") ?? 0;
        private int CenterId => HttpContext.Session.GetInt32("BusinessCenterID") ?? 0;
        private bool CanManage => !string.IsNullOrWhiteSpace(StaffId) && _repo.HasMenuPermission(StaffId, ManageUrl);
        private JsonResult Fail(string message) => Json(new { success = false, message });

        private static string D(DateTime? d) => d?.ToString("dd/MM/yyyy") ?? "";
        private static string DT(DateTime? d) => d?.ToString("dd/MM/yyyy hh:mm tt") ?? "";

        // =====================================================================================================
        // HOME DATA
        // =====================================================================================================
        [HttpGet]
        public IActionResult Data(int refresh = 0)
        {
            if (string.IsNullOrWhiteSpace(StaffId)) return Unauthorized();
            try
            {
                var notices = SafeList(() => _repo.GetNotices(true), "notices");
                var events = SafeList(() => _repo.GetEvents(true), "events");
                var docs = SafeList(() => _repo.GetDocuments(true), "documents");

                // module KPIs: per user, kept 60 seconds (Refresh button = fresh numbers)
                string key = "hm-kpi:" + StaffId;
                if (refresh == 1 || !_cache.TryGetValue(key, out List<object>? kpis) || kpis == null)
                {
                    kpis = BuildKpis();
                    _cache.Set(key, kpis, TimeSpan.FromSeconds(60));
                }

                return Json(new
                {
                    success = true,
                    canManage = CanManage,
                    manageUrl = Url.Action(nameof(Manage)),
                    updatedAt = DateTime.Now.ToString("dd MMM yyyy, hh:mm tt"),
                    notices = notices.Select(n => new
                    {
                        id = n.ID, title = n.TITLE, text = n.BODY, pri = n.PRIORITY ?? "Medium", dept = n.DEPARTMENT,
                        date = n.NOTICEDATE?.ToString("yyyy-MM-dd")
                    }),
                    events = events.Select(e => new
                    {
                        id = e.ID, t = e.TITLE, info = e.DESCRIPTION, loc = e.LOCATION, n = e.ATTENDEES,
                        c = SafeColor(e.COLOR), date = e.EVENTDATE?.ToString("yyyy-MM-dd"), time = e.EVENTDATE?.ToString("HH:mm")
                    }),
                    documents = HmCategories.All.Select(c => new
                    {
                        key = c.Key, name = c.Name, icon = c.Icon, color = c.Color,
                        items = docs.Where(d => d.CATEGORY == c.Key).Select(d => new
                        {
                            id = d.ID, title = d.TITLE, file = d.ORIGINALNAME, size = d.FILESIZE, date = D(d.CREATEDATE),
                            pdf = (d.CONTENTTYPE ?? "").Contains("pdf"),
                            viewUrl = Url.Action(nameof(Document), new { id = d.ID }),
                            downloadUrl = Url.Action(nameof(Document), new { id = d.ID, download = 1 })
                        })
                    }),
                    // after the document sections: Create Dispatch, Service Ticket - only clickable when the user's role has the page
                    quickLinks = new[]
                    {
                        new { title = "Create Dispatch", sub = "Create", icon = "fa-truck-fast", color = "#16a34a",
                              url = Url.Action("CreateDispatch", "Dispatch"), allowed = SafeAllowed("Dispatch/CreateDispatch") },
                        new { title = "Service Ticket", sub = "Create", icon = "fa-ticket", color = "#f5b324",
                              url = Url.Action("NewService", "Service"), allowed = SafeAllowed("Service/NewService") }
                    },
                    kpis
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Home dashboard data failed.");
                return StatusCode(500, new { success = false, message = "The dashboard could not be loaded." });
            }
        }

        // a missing table (script not run yet) must not hide the whole home page
        private List<T> SafeList<T>(Func<List<T>> load, string what)
        {
            try { return load(); }
            catch (Exception ex) { _logger.LogError(ex, "Home dashboard: {What} could not be loaded.", what); return new List<T>(); }
        }

        // page in the user's role menu (UC_*_COPY), super admin always; an error = not allowed
        private bool SafeAllowed(string url)
        {
            try { return _repo.HasMenuPermission(StaffId, url); }
            catch (Exception ex) { _logger.LogError(ex, "Permission check failed for {Url}", url); return false; }
        }

        private static string SafeColor(string? c) => Regex.IsMatch(c ?? "", "^#[0-9a-fA-F]{6}$") ? c! : "#4f46e5";

        // ---------- module KPI groups (only the user's modules) ----------
        private List<object> BuildKpis()
        {
            var mods = _modules.GetModules(StaffId);
            ModuleModel? Mod(string part) => mods.FirstOrDefault(m => (m.MODULENAME ?? "").Replace(" ", "").IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0);
            string? ModUrl(ModuleModel? m) => m == null ? null : Url.Action("Module", "Home", new { id = m.ID });
            string Det(string kind) => Url.Action(nameof(Details), new { kind })!;
            object Card(string title, int value, string sub, string icon, string color, string? detail, bool hot = false) =>
                new { title, value, sub, icon, color, detail, highlight = hot && value > 0 };
            var groups = new List<object>();

            // ---------- DISPATCH: same numbers as the Dispatch dashboard ----------
            var dm = Mod("dispatch");
            if (dm != null)
                groups.Add(Group("dispatch", "Dispatch", "fa-truck-fast", "#4f46e5", ModUrl(dm), () =>
                {
                    int mine = _repo.CountDispatch("mine", StaffId), waiting = _repo.CountDispatch("waiting", StaffId);
                    int approval = _repo.CountDispatch("approval", StaffId), gate = _repo.CountDispatch("gate", StaffId);
                    string dd(string k) => Url.Action("DashboardDetails", "Dispatch", new { kind = k })!;
                    return (new List<object>
                    {
                        Card("Total Dispatches", mine, "mine · last 7 days", "fa-truck-fast", "#4f46e5", dd("mine")),
                        Card("Pending Approval", waiting + approval, $"my {waiting} · for my approval {approval}", "fa-hourglass-half", "#d97706", dd(approval > 0 ? "approval" : "waiting"), approval > 0),
                        Card("Gate Pass Pending", gate, "approved · gate pass not done", "fa-door-closed", "#e11d48", dd("gate"), true)
                    }, new List<object>(), null);
                }));

            // ---------- SERVICE: lists of the Service pages ----------
            var sm = Mod("service");
            if (sm != null)
                groups.Add(Group("service", "Service", "fa-screwdriver-wrench", "#ea580c", ModUrl(sm), () =>
                {
                    int total = _repo.CountMyServiceRequests(StaffId);
                    int approval = _service.GetList(ServiceList.ApprovalPending, StaffId, RoleId).Count;
                    int assigned = _service.GetList(ServiceList.MyTasks, StaffId, RoleId).Count;
                    int pending = _service.GetList(ServiceList.MyRequests, StaffId, RoleId).Count;
                    return (new List<object>
                    {
                        Card("Total Service Requests", total, "raised by me", "fa-ticket", "#ea580c", Det("svc-total")),
                        Card("Pending Approval", approval, "waiting for my approval", "fa-user-check", "#7c3aed", Det("svc-approval"), true),
                        Card("Assigned", assigned, "assigned to me · on process", "fa-user-gear", "#0891b2", Det("svc-assigned"), true),
                        Card("Pending Services", pending, "my requests not completed", "fa-clock", "#d97706", Det("svc-pending"))
                    }, new List<object>(), null);
                }));

            // ---------- MEETING: rules of the Meeting dashboard ----------
            var mm = Mod("meeting");
            if (mm != null)
                groups.Add(Group("meeting", "Meeting", "fa-people-group", "#7c3aed", ModUrl(mm), () =>
                {
                    var now = DateTime.Now; var today = now.Date;
                    var rows = _repo.GetMyMeetings(StaffId, today, today.AddDays(8)).Where(r => r.ISAPPROVED == 0 || r.ISAPPROVED == 1).ToList();
                    int todayCount = rows.Count(r => r.STARTTIME.Date == today);
                    int upcoming = rows.Count(r => r.STARTTIME > now);
                    int actions = _repo.GetMeetingsForMyApproval(StaffId).Count;
                    var next = rows.Where(r => r.STARTTIME > now).OrderBy(r => r.STARTTIME).FirstOrDefault();
                    return (new List<object>
                    {
                        Card("Today's Meetings", todayCount, next != null && next.STARTTIME.Date == today ? "next at " + next.STARTTIME.ToString("hh:mm tt") : "today", "fa-calendar-day", "#7c3aed", Det("mtg-today")),
                        Card("Upcoming Meetings", upcoming, "next 7 days", "fa-calendar-week", "#2563eb", Det("mtg-upcoming")),
                        Card("Pending Meeting Actions", actions, "waiting for my approval", "fa-clipboard-check", "#d97706", Det("mtg-actions"), true)
                    }, new List<object>(), null);
                }));

            // ---------- REGISTER KHATA: registers of my location + open issues of my warehouse ----------
            var rm = Mod("registerkhata") ?? Mod("register");
            if (rm != null)
                groups.Add(Group("registerkhata", "Register Khata", "fa-book", "#059669", ModUrl(rm), () =>
                {
                    int center = CenterId > 0 ? CenterId : _repo.GetUserCenterId(StaffId);
                    int todayCount = center > 0 ? _repo.CountRegisterEntries(center, DateTime.Today) : 0;
                    int weekCount = center > 0 ? _repo.CountRegisterEntries(center, DateTime.Today.AddDays(-6)) : 0;
                    int open = _repo.GetOpenIssues(StaffId, MaxRows).Count;
                    var recent = center > 0 ? _repo.GetRegisterEntries(center, DateTime.Today.AddDays(-6), 5) : new List<HmRegisterRow>();
                    return (new List<object>
                    {
                        Card("Total Entries", weekCount, "guest · document · vehicle · last 7 days", "fa-book-open", "#059669", Det("rk-week")),
                        Card("Today's Entries", todayCount, "at my location", "fa-pen-to-square", "#0d9488", Det("rk-today")),
                        Card("Pending Items", open, "issued items not returned yet", "fa-box-open", "#d97706", Det("rk-pending"), true)
                    },
                    recent.Select(r => (object)new
                    {
                        title = r.KIND + " · " + r.NAME,
                        sub = DT(r.CREATEDATE) + (string.IsNullOrWhiteSpace(r.DETAIL) ? "" : " · " + r.DETAIL),
                        url = RegisterPage(r.KIND)
                    }).ToList(), "Recent Entries");
                }));

            return groups;
        }

        // one module group; a failing module shows "could not load" and never breaks the others
        private object Group(string key, string title, string icon, string color, string? url,
                             Func<(List<object> Cards, List<object> Recent, string? RecentTitle)> build)
        {
            try
            {
                var g = build();
                return new { key, title, icon, color, url, cards = g.Cards, recent = g.Recent, recentTitle = g.RecentTitle, error = (string?)null };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Home dashboard KPIs of {Module} failed.", title);
                return new { key, title, icon, color, url, cards = new List<object>(), recent = new List<object>(), recentTitle = (string?)null,
                             error = "The figures of this module could not be loaded." };
            }
        }

        private string? RegisterPage(string? kind) => kind switch
        {
            "Guest" => Url.Action("GuestKhata", "RegisterKhata"),
            "Document" => Url.Action("Documents", "RegisterKhata"),
            _ => Url.Action("VehicleInOut", "RegisterKhata")
        };

        // =====================================================================================================
        // KPI DETAILS (Service / Meeting / Register Khata - Dispatch cards use /Dispatch/DashboardDetails)
        // =====================================================================================================
        [HttpGet]
        public IActionResult Details(string kind)
        {
            if (string.IsNullOrWhiteSpace(StaffId)) return Unauthorized();
            kind = (kind ?? "").Trim().ToLowerInvariant();
            try
            {
                (string title, string sub, string[] cols, List<HmDetailRow> rows, string? more, string? moreText)? res = kind switch
                {
                    "svc-total" => ("Total Service Requests", "All service requests raised by me", new[] { "tx", "date", "type", "receiver", "status" },
                                    _repo.GetMyServiceRequests(StaffId, MaxRows).Select(ServiceRow).ToList(), Url.Action("MyServiceRequest", "Service"), "Open My Service Request"),
                    "svc-approval" => SvcList(ServiceList.ApprovalPending, "Pending Approval", "Service requests waiting for my approval (service center admin)", "Approver", "Open Service Approval"),
                    "svc-assigned" => SvcList(ServiceList.MyTasks, "Assigned", "Service requests assigned to me", "MyServiceList", "Open My Service List"),
                    "svc-pending" => SvcList(ServiceList.MyRequests, "Pending Services", "My service requests that are not completed", "MyServiceRequest", "Open My Service Request"),
                    "mtg-today" => Meetings("Today's Meetings", "My meetings today", m => m.STARTTIME.Date == DateTime.Today),
                    "mtg-upcoming" => Meetings("Upcoming Meetings", "My meetings in the next 7 days", m => m.STARTTIME > DateTime.Now),
                    "mtg-actions" => ("Pending Meeting Actions", "Meetings waiting for my approval as room admin", new[] { "tx", "date", "type", "status" },
                                      _repo.GetMeetingsForMyApproval(StaffId).Select(MeetingRow).ToList(), Url.Action("RoomAdmin", "Meeting"), "Open Room Admin"),
                    "rk-week" => Registers("Total Entries", "Guest, document and vehicle entries of my location - last 7 days", DateTime.Today.AddDays(-6)),
                    "rk-today" => Registers("Today's Entries", "Guest, document and vehicle entries of my location today", DateTime.Today),
                    "rk-pending" => ("Pending Items", "Register Khata issues of my warehouse with items still to come back",
                                     new[] { "tx", "date", "receiver", "type", "days" },
                                     _repo.GetOpenIssues(StaffId, MaxRows).Select(IssueRow).ToList(), Url.Action("Receive", "RegisterKhata"), "Open Receive"),
                    _ => null
                };
                if (res == null) return Fail("Unknown list.");
                var v = res.Value;
                var headers = new Dictionary<string, string>
                {
                    ["tx"] = kind.StartsWith("mtg") ? "Meeting" : kind.StartsWith("rk-p") ? "TR No" : kind.StartsWith("rk") ? "Entry" : "Service ID",
                    ["date"] = "Date", ["type"] = kind.StartsWith("mtg") ? "Room" : kind.StartsWith("rk-p") ? "Purpose" : kind.StartsWith("rk") ? "Register" : "Category",
                    ["receiver"] = kind.StartsWith("rk-p") ? "Staff / Warehouse" : kind.StartsWith("rk") ? "Details" : "Service Center",
                    ["sender"] = "Requester", ["status"] = "Status", ["days"] = kind.StartsWith("rk-p") ? "Days open" : "Days"
                };
                return Json(new
                {
                    success = true, title = v.title, subtitle = v.sub, total = v.rows.Count, truncated = v.rows.Count >= MaxRows,
                    moreUrl = v.more, moreText = v.moreText,
                    columns = v.cols.Select(c => new { key = c, header = headers[c] }),
                    rows = v.rows.Select(x => new
                    {
                        url = x.Url, tx = x.Tx, date = x.Date, type = x.Type, receiver = x.Receiver, receiverSub = x.ReceiverSub,
                        sender = x.Sender, senderSub = x.SenderSub, status = x.Status, statusColor = x.StatusColor, days = x.Days
                    })
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Home dashboard details failed. Kind={Kind}", kind);
                return Fail("The list could not be loaded. Please try again.");
            }
        }

        private (string, string, string[], List<HmDetailRow>, string?, string?) SvcList(ServiceList list, string title, string sub, string page, string pageText) =>
            (title, sub, new[] { "tx", "date", "sender", "type", "receiver", "status" },
             _service.GetList(list, StaffId, RoleId).Take(MaxRows).Select(s => new HmDetailRow
             {
                 Url = Url.Action("ViewService", "Service", new { id = s.ID }),
                 Tx = s.SERVICEID ?? "#" + s.ID, Date = DT(s.CREATEDATE), Type = s.CATEGORYNAME,
                 Sender = s.EMPLOYEENAME, SenderSub = s.CENTERCODE, Receiver = s.SERVICECENTERNAME, ReceiverSub = s.SERVICEMAN,
                 Status = ServiceText(s.STATUS, s.ISAPPROVED), StatusColor = ServiceColor(s.STATUS, s.ISAPPROVED)
             }).ToList(), Url.Action(page, "Service"), pageText);

        private HmDetailRow ServiceRow(HmServiceRow s) => new()
        {
            Url = Url.Action("ViewService", "Service", new { id = s.ID }),
            Tx = s.SERVICEID ?? "#" + s.ID, Date = DT(s.CREATEDATE), Type = s.CATEGORYNAME, Receiver = s.SERVICECENTERNAME,
            Status = ServiceText(s.STATUS, s.ISAPPROVED), StatusColor = ServiceColor(s.STATUS, s.ISAPPROVED)
        };

        private static string ServiceText(int status, int approved) =>
            approved == 2 ? "Rejected" : approved == 0 && status == 0 ? "Waiting for Approval" : ServiceStatus.Text(status);
        private static string ServiceColor(int status, int approved) =>
            approved == 2 ? "#dc2626" : approved == 0 && status == 0 ? "#d97706" : status == ServiceStatus.Completed ? "#16a34a" : "#0891b2";

        private (string, string, string[], List<HmDetailRow>, string?, string?) Meetings(string title, string sub, Func<HmMeetingRow, bool> filter)
        {
            var today = DateTime.Today;
            var rows = _repo.GetMyMeetings(StaffId, today, today.AddDays(8)).Where(r => (r.ISAPPROVED == 0 || r.ISAPPROVED == 1) && filter(r));
            return (title, sub, new[] { "tx", "date", "type", "status" }, rows.Select(MeetingRow).ToList(), Url.Action("MeetingList", "Meeting"), "Open Meeting List");
        }

        private HmDetailRow MeetingRow(HmMeetingRow m) => new()
        {
            Url = Url.Action("ViewMeeting", "Meeting", new { id = m.ID }),
            Tx = m.MEETINGTITLE, Date = m.STARTTIME.ToString("dd/MM/yyyy hh:mm tt") + " - " + m.ENDTIME.ToString("hh:mm tt"),
            Type = (m.ROOMTITLE ?? "") + (string.IsNullOrWhiteSpace(m.CENTERCODE) ? "" : " (" + m.CENTERCODE + ")"),
            Status = m.ISAPPROVED == 1 ? "Approved" : "Waiting Approval", StatusColor = m.ISAPPROVED == 1 ? "#16a34a" : "#d97706"
        };

        private (string, string, string[], List<HmDetailRow>, string?, string?) Registers(string title, string sub, DateTime since)
        {
            int center = CenterId > 0 ? CenterId : _repo.GetUserCenterId(StaffId);
            var rows = center > 0 ? _repo.GetRegisterEntries(center, since, MaxRows) : new List<HmRegisterRow>();
            return (title, sub, new[] { "tx", "type", "receiver", "date" }, rows.Select(r => new HmDetailRow
            {
                Url = RegisterPage(r.KIND), Tx = r.NAME, Type = r.KIND, Receiver = r.DETAIL, ReceiverSub = r.CENTERNAME, Date = DT(r.CREATEDATE)
            }).ToList(), null, null);
        }

        private HmDetailRow IssueRow(HmIssueRow i) => new()
        {
            Url = Url.Action("Receive", "RegisterKhata"),
            Tx = i.TRNO, Date = D(i.ISSUEDATE) + (i.RETURNDATE.HasValue ? " · return " + D(i.RETURNDATE) : ""), Type = i.PURPOSE,
            Receiver = i.STAFFID, ReceiverSub = i.WAREHOUSENAME,
            Days = i.ISSUEDATE.HasValue ? (int)(DateTime.Today - i.ISSUEDATE.Value.Date).TotalDays : null
        };

        // =====================================================================================================
        // DOCUMENTS: view / download
        // =====================================================================================================
        [HttpGet]
        public IActionResult Document(int id, int download = 0)
        {
            if (string.IsNullOrWhiteSpace(StaffId)) return RedirectToAction("Login", "Accounts");
            var d = _repo.GetDocument(id);
            if (d == null || (d.ISPUBLISHED != 1 && !CanManage)) return NotFound();
            string? path = _files.Find(d.FILENAME);
            if (path == null) return NotFound("The file was not found.");
            string name = string.IsNullOrWhiteSpace(d.ORIGINALNAME) ? d.FILENAME! : d.ORIGINALNAME!;
            string type = string.IsNullOrWhiteSpace(d.CONTENTTYPE) ? "application/octet-stream" : d.CONTENTTYPE!;
            // PDF opens in the browser unless a download is asked; Word is always a download
            if (download == 1 || !type.Contains("pdf")) return PhysicalFile(path, type, name);
            Response.Headers["Content-Disposition"] = "inline; filename*=UTF-8''" + Uri.EscapeDataString(name);
            return PhysicalFile(path, type);
        }

        // =====================================================================================================
        // MANAGE (Create / Edit / Delete / Publish)
        // =====================================================================================================
        [HttpGet]
        public IActionResult Manage(string tab = "notices")
        {
            if (string.IsNullOrWhiteSpace(StaffId)) return RedirectToAction("Login", "Accounts");
            if (!CanManage) return RedirectToAction("Denied", "Accounts");
            ViewData["Title"] = "Home Dashboard Setup";
            ViewBag.Tab = tab;
            ViewBag.Notices = SafeList(() => _repo.GetNotices(false), "notices");
            ViewBag.Events = SafeList(() => _repo.GetEvents(false), "events");
            ViewBag.Documents = SafeList(() => _repo.GetDocuments(false), "documents");
            ViewBag.FilesEnabled = _files.Enabled;
            return View("~/Views/HomeDashboard/Manage.cshtml");
        }

        private static readonly string[] DateFormats = { "yyyy-MM-dd", "dd/MM/yyyy" };
        private static readonly string[] DateTimeFormats = { "yyyy-MM-ddTHH:mm", "yyyy-MM-dd HH:mm", "dd/MM/yyyy HH:mm", "dd/MM/yyyy hh:mm tt" };
        private static DateTime? ParseDate(string? s, string[] formats) =>
            DateTime.TryParseExact((s ?? "").Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult SaveNotice(HmNoticeSave r)
        {
            if (!CanManage) return Fail("You are not allowed to manage notices.");
            r.Title = (r.Title ?? "").Trim(); r.Body = (r.Body ?? "").Trim(); r.Department = (r.Department ?? "").Trim();
            string pri = r.Priority is "High" or "Medium" or "Low" ? r.Priority : "";
            var errors = new List<string>();
            if (r.Title.Length == 0) errors.Add("Enter the Title.");
            if (r.Title.Length > 200) errors.Add("Title: maximum 200 characters.");
            if (r.Body.Length > 2000) errors.Add("Notice text: maximum 2000 characters.");
            if (r.Department.Length > 100) errors.Add("Department: maximum 100 characters.");
            if (pri.Length == 0) errors.Add("Select the Priority.");
            var nd = ParseDate(r.NoticeDate, DateFormats);
            if (nd == null) errors.Add("Enter the Notice Date.");
            DateTime? xd = null;
            if (!string.IsNullOrWhiteSpace(r.ExpiryDate))
            {
                xd = ParseDate(r.ExpiryDate, DateFormats);
                if (xd == null) errors.Add("Expiry Date is not a valid date.");
                else if (nd != null && xd < nd) errors.Add("Expiry Date must not be before the Notice Date.");
            }
            if (errors.Count > 0) return Fail(string.Join(" ", errors));
            return Run(() => _repo.SaveNotice(r, nd!.Value, xd, pri, StaffId), r.Id > 0 ? "Notice updated." : "Notice saved.", "notice");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult PublishNotice(int id, bool publish) =>
            !CanManage ? Fail("Not allowed.") : Run(() => _repo.SetNoticePublished(id, publish, StaffId), publish ? "Notice published." : "Notice unpublished.", "notice");

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult DeleteNotice(int id) =>
            !CanManage ? Fail("Not allowed.") : Run(() => _repo.DeleteNotice(id, StaffId), "Notice deleted.", "notice");

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult SaveEvent(HmEventSave r)
        {
            if (!CanManage) return Fail("You are not allowed to manage events.");
            r.Title = (r.Title ?? "").Trim(); r.Description = (r.Description ?? "").Trim(); r.Location = (r.Location ?? "").Trim();
            var errors = new List<string>();
            if (r.Title.Length == 0) errors.Add("Enter the Title.");
            if (r.Title.Length > 200) errors.Add("Title: maximum 200 characters.");
            if (r.Description.Length > 2000) errors.Add("Details: maximum 2000 characters.");
            if (r.Location.Length > 200) errors.Add("Location: maximum 200 characters.");
            var ed = ParseDate(r.EventDate, DateTimeFormats);
            if (ed == null) errors.Add("Enter the Event Date and Time.");
            int? att = null;
            if (!string.IsNullOrWhiteSpace(r.Attendees))
            {
                if (int.TryParse(r.Attendees.Trim(), out int a) && a >= 0 && a <= 1_000_000) att = a;
                else errors.Add("Attendees must be a whole number.");
            }
            if (errors.Count > 0) return Fail(string.Join(" ", errors));
            return Run(() => _repo.SaveEvent(r, ed!.Value, att, SafeColor(r.Color), StaffId), r.Id > 0 ? "Event updated." : "Event saved.", "event");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult PublishEvent(int id, bool publish) =>
            !CanManage ? Fail("Not allowed.") : Run(() => _repo.SetEventPublished(id, publish, StaffId), publish ? "Event published." : "Event unpublished.", "event");

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult DeleteEvent(int id) =>
            !CanManage ? Fail("Not allowed.") : Run(() => _repo.DeleteEvent(id, StaffId), "Event deleted.", "event");

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(HomeDocumentStore.MaxBytes + 1024 * 1024)]
        public async Task<IActionResult> UploadDocument(string? category, string? title, bool publish, IFormFile? file)
        {
            if (!CanManage) return Fail("You are not allowed to upload documents.");
            category = (category ?? "").Trim().ToUpperInvariant(); title = (title ?? "").Trim();
            if (!HmCategories.IsValid(category)) return Fail("Select the Section (Admin Rules, Holiday, Dress Code or Software Manual).");
            if (title.Length == 0) return Fail("Enter the Title.");
            if (title.Length > 200) return Fail("Title: maximum 200 characters.");
            if (file == null || file.Length == 0) return Fail("Choose a PDF or Word file.");

            var saved = await _files.SaveAsync(file, category);
            if (saved.Error != null) return Fail(saved.Error);
            string original = Path.GetFileName(file.FileName ?? "");
            if (original.Length > 200) original = original[^200..];
            return Run(() => _repo.InsertDocument(category, title, saved.FileName!, original, saved.ContentType!, file.Length, publish, StaffId),
                       "Document uploaded" + (publish ? " and published." : " (not published yet)."), "document");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult UpdateDocument(int id, string? category, string? title)
        {
            if (!CanManage) return Fail("Not allowed.");
            category = (category ?? "").Trim().ToUpperInvariant(); title = (title ?? "").Trim();
            if (!HmCategories.IsValid(category)) return Fail("Select the Section.");
            if (title.Length == 0 || title.Length > 200) return Fail("Enter the Title (maximum 200 characters).");
            return Run(() => _repo.UpdateDocument(id, category, title, StaffId), "Document updated.", "document");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult PublishDocument(int id, bool publish) =>
            !CanManage ? Fail("Not allowed.") : Run(() => _repo.SetDocumentPublished(id, publish, StaffId), publish ? "Document published." : "Document unpublished.", "document");

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult DeleteDocument(int id) =>
            !CanManage ? Fail("Not allowed.") : Run(() => _repo.DeleteDocument(id, StaffId), "Document deleted.", "document");

        private IActionResult Run(Func<int> action, string ok, string what)
        {
            try
            {
                return action() > 0 ? Json(new { success = true, message = ok }) : Fail($"The {what} was not found. Please reload the page.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Home dashboard {What} change failed.", what);
                string m = (ex.GetBaseException().Message ?? "").Split('\n')[0];
                return Fail("Save failed. " + (m.Contains("ORA-00942") ? "Run App_Data/Sql/Home_Dashboard.sql first." : m));
            }
        }
    }
}
