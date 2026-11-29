// Controllers/Dispatch/DispatchController.Dashboard.cs
// Detail list of a clickable Dispatch dashboard card (Home/Module dashboard pop-up):
//   GET /Dispatch/DashboardDetails?kind=mine | waiting | approval | gate | receive
// Always the logged in user's own scope (session STAFFID) - same rules as the card counts (DispatchDashboardSql).
using AlphaCare.Models;
using Microsoft.AspNetCore.Mvc;

namespace QCMS.Controllers
{
    public partial class DispatchController
    {
        private const int DashboardMaxRows = 500;

        [HttpGet]
        public IActionResult DashboardDetails(string kind)
        {
            if (string.IsNullOrWhiteSpace(StaffId)) return Unauthorized();
            kind = (kind ?? "").Trim().ToLowerInvariant();

            List<DispatchDashboardRow>? rows;
            try
            {
                rows = _repo.GetDashboardDetails(kind, StaffId, DashboardMaxRows);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Dispatch dashboard details failed. Kind={Kind}", kind);
                return Fail("The list could not be loaded. Please try again.");
            }
            if (rows == null) return Fail("Unknown list.");

            // title, columns and "open the full page" link per card
            (string title, string sub, string[] cols, string? moreUrl, string? moreText) def = kind switch
            {
                "mine" => ("My Dispatches", "Created by me or sent from me - last 7 days",
                           new[] { "tx", "date", "type", "receiver", "status" }, null, null),
                "waiting" => ("Waiting Approval", "My dispatches waiting for approval - last 7 days",
                           new[] { "tx", "date", "type", "receiver", "days" }, Url.Action(nameof(CreateDispatch)), "Open New Dispatch"),
                "approval" => ("Pending For My Approval", "Dispatches waiting for my approval - last 7 days",
                           new[] { "tx", "date", "type", "sender", "receiver", "days" }, Url.Action(nameof(Approval)), "Open Approval"),
                "receive" => ("Waiting For Received", "Dispatches sent to me that I still have to receive",
                           new[] { "tx", "date", "type", "sender", "status", "days" }, Url.Action(nameof(Receive)), "Open Receive"),
                _ => ("Gate Pass Pending", "My approved dispatches still waiting for the gate pass",
                           new[] { "tx", "date", "type", "receiver", "days" },
                           Url.Action(nameof(ReportGatePassPending), new { Staff = StaffId, run = 1 }), "Open Gate Pass Pending report")
            };

            var headers = new Dictionary<string, string>
            {
                ["tx"] = "Transaction ID", ["date"] = "Date", ["type"] = "Issue Type", ["receiver"] = "Receiver",
                ["sender"] = "Sender", ["status"] = "Status", ["days"] = "Days"
            };

            return Json(new
            {
                success = true,
                title = def.title,
                subtitle = def.sub,
                total = rows.Count,
                truncated = rows.Count >= DashboardMaxRows,
                moreUrl = def.moreUrl,
                moreText = def.moreText,
                columns = def.cols.Select(c => new { key = c, header = headers[c] }),
                rows = rows.Select(r => new
                {
                    id = r.ID,
                    url = Url.Action(nameof(ViewDispatch), new { id = r.ID }),
                    tx = r.TRANSACTIONID ?? ("#" + r.ID),
                    date = r.CREATEDATE?.ToString("dd/MM/yyyy hh:mm tt"),
                    type = r.ISSUETYPENAME,
                    receiver = r.RECEIVERNAME,
                    receiverSub = r.BUSINESSCENTER,
                    sender = r.SENDERNAME,
                    senderSub = r.SENDERLOCATION,
                    status = StatusText(r.STATUSID, r.GATEPASS),
                    statusColor = StatusColor(r.STATUSID),
                    days = r.DAYSOPEN
                })
            });
        }

        // same texts / colours as the dashboard (DispatchDashboardProvider): 1 waiting | 2..98 approved / on the way | 99+ rejected
        private static string StatusText(int status, int gatePass) =>
            status >= 99 ? "Rejected" : status == 1 ? "Waiting Approval" : status == 2 ? (gatePass == 1 ? "Approved · gate checked" : "Approved") : "In Process";

        private static string StatusColor(int status) =>
            status >= 99 ? "#dc2626" : status == 1 ? "#d97706" : status == 2 ? "#16a34a" : "#0891b2";
    }
}
