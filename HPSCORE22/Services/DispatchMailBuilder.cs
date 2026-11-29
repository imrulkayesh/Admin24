// Services/DispatchMailBuilder.cs
// Subject + HTML body of the dispatch mails. Same mails / subjects as YA (dalDispatch.SendInitialMail, SendUpdateMail,
// dalApprover.SendApprovedMail, SendRejectMail). Every value is HTML-encoded (the old code pasted raw text into the HTML).
using System.Net;
using System.Text;
using AlphaCare.Models;

namespace AlphaCare.Services
{
    public static class DispatchMailBuilder
    {
        private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

        // after SAVE -> to the approvers
        public static (string Subject, string Body) NewForApprover(DispatchMailInfoModel m, string link) =>
            ("New Dispatch for approval",
             Wrap($"<h3>New dispatch-{E(m.TRANSACTIONID)} waiting for approval</h3>" + SenderBlock(m) + "<hr>" + ReceiverBlock(m), m, link));

        // after SAVE -> to the sender
        public static (string Subject, string Body) NewForSender(DispatchMailInfoModel m, string link) =>
            ("New dispatch created for you",
             Wrap($"<h3>Your dispatch-{E(m.TRANSACTIONID)} is waiting for approval</h3>" + ReceiverBlock(m), m, link));

        // after SAVE -> to the receiver (new in Admin24: YA mailed the receiver only at the dispatch steps)
        public static (string Subject, string Body) NewForReceiver(DispatchMailInfoModel m, string link)
        {
            string status = (m.DIRECTSEND ?? 0) == 1 ? "Direct send" : "Waiting for approval";
            var sb = new StringBuilder();
            sb.Append("<div style=\"font-family:Segoe UI,Arial,sans-serif;color:#1e293b;font-size:14px;line-height:1.5\">");
            sb.Append($"<p>Dear {E(string.IsNullOrWhiteSpace(m.TONAME) ? m.RECEIVERNAME : m.TONAME)},</p>");
            sb.Append($"<h3 style=\"margin:0 0 8px\">A new dispatch-{E(m.TRANSACTIONID)} has been created for you</h3>");

            sb.Append("<h4 style=\"margin:14px 0 4px\">Dispatch Details :</h4>");
            sb.Append("<table cellspacing=\"0\" cellpadding=\"4\" style=\"border-collapse:collapse\">");
            Row(sb, "Transaction ID", m.TRANSACTIONID);
            Row(sb, "Date", m.CREATEDATE?.ToString("dd/MM/yyyy hh:mm tt"));
            Row(sb, "Issue Type", m.ISSUETYPENAME);
            Row(sb, "Status", status);
            sb.Append("</table>");

            sb.Append("<h4 style=\"margin:14px 0 4px\">Sender :</h4>");
            sb.Append("<table cellspacing=\"0\" cellpadding=\"4\" style=\"border-collapse:collapse\">");
            Row(sb, "Name", m.EMPLOYEENAME);
            Row(sb, "Location", m.SENDERLOCATION);
            Row(sb, "Mobile", m.OFFICEMOBILE);
            Row(sb, "E-mail", m.OFFICEMAIL);
            sb.Append("</table>");

            sb.Append("<h4 style=\"margin:14px 0 4px\">Receiver :</h4>");
            sb.Append("<table cellspacing=\"0\" cellpadding=\"4\" style=\"border-collapse:collapse\">");
            Row(sb, "Name", m.RECEIVERNAME);
            Row(sb, "Location", m.BUSINESSCENTER);
            Row(sb, "Department", m.RECEIVERDEPARTMENT);
            Row(sb, "Address", m.RECEIVERADDRESS);
            Row(sb, "Mobile", m.RECEIVERMOBILE);
            sb.Append("</table>");

            sb.Append("<h4 style=\"margin:14px 0 4px\">Item Details :</h4>");
            sb.Append("<table border=\"1\" cellspacing=\"0\" cellpadding=\"4\" style=\"border-collapse:collapse;min-width:400px\">");
            sb.Append("<tr><th>#</th><th>Item</th><th>Quantity</th><th>Unit</th><th>Notes</th><th>Attachment</th></tr>");
            int n = 0;
            foreach (var i in m.Items)
                sb.Append($"<tr><td>{++n}</td><td>{E(i.ITEMNAME)}</td><td>{E(i.QUANTITY?.ToString("0.##"))}</td><td>{E(i.UNIT)}</td><td>{E(i.NOTES)}</td>" +
                          $"<td>{(string.IsNullOrWhiteSpace(i.ATTACHMENT) ? "-" : "Yes (see Admin 24/7)")}</td></tr>");
            sb.Append("</table>");

            sb.Append($"<h3>NB: Please login to <a href=\"{E(link)}\" target=\"_blank\">Admin 24/7</a> to see the dispatch and its attachments</h3>");
            sb.Append("<span style=\"color:#64748b;font-size:12px\">This is an automatic message from Admin Management Software. Please do not reply.</span>");
            sb.Append("</div>");
            return ($"New dispatch for you - {m.TRANSACTIONID}", sb.ToString());
        }

        private static void Row(StringBuilder sb, string label, string? value) =>
            sb.Append($"<tr><td style=\"color:#64748b;padding-right:14px\"><b>{E(label)}</b></td><td>{E(string.IsNullOrWhiteSpace(value) ? "-" : value)}</td></tr>");

        // old SendUpdateMail (from DispatchStatus) -> to the receiver
        public static (string Subject, string Body) StepForReceiver(DispatchMailInfoModel m, string step, string link) =>
            ("Dispatch for you",
             Wrap($"<h3>Dispatch-{E(m.TRANSACTIONID)} sent to you is in : {E(step)}</h3>" + SenderBlock(m), m, link));

        // old SendUpdateMail -> to the sender
        public static (string Subject, string Body) StepForSender(DispatchMailInfoModel m, string step, string link) =>
            ("Your dispatch status updated",
             Wrap($"<h3>Your dispatch-{E(m.TRANSACTIONID)} is in : {E(step)}</h3>" + ReceiverBlock(m), m, link));

        // old SendApprovedMail / SendRejectMail -> approvers and sender
        public static (string Subject, string Body) DecisionForApprover(DispatchMailInfoModel m, bool approved, string by, string link) =>
            ($"Dispatch-{m.TRANSACTIONID} {(approved ? "Approved" : "rejected")}",
             Wrap($"<h3>Dispatch-{E(m.TRANSACTIONID)} {(approved ? "Approved" : "rejected")} by {E(by)}</h3>" + SenderBlock(m) + "<hr>" + ReceiverBlock(m), m, link));

        public static (string Subject, string Body) DecisionForSender(DispatchMailInfoModel m, bool approved, string by, string link) =>
            ($"Dispatch-{m.TRANSACTIONID} {(approved ? "Approved" : "rejected")}",
             Wrap($"<h3>Your dispatch-{E(m.TRANSACTIONID)} {(approved ? "approved" : "rejected")} by {E(by)}</h3>" + ReceiverBlock(m), m, link));

        // ---------------------------------------------------------------- helpers
        private static string SenderBlock(DispatchMailInfoModel m) =>
            $"<b>Sender : </b>{E(m.EMPLOYEENAME)}<br><b>Mobile : </b>{E(m.OFFICEMOBILE)}";

        private static string ReceiverBlock(DispatchMailInfoModel m) =>
            $"<b>Receiver : </b>{E(m.BUSINESSCENTER)}-{E(m.RECEIVERNAME)}<br><b>Mobile : </b>{E(m.RECEIVERMOBILE)}";

        private static string Wrap(string top, DispatchMailInfoModel m, string link)
        {
            var sb = new StringBuilder();
            sb.Append("<div style=\"font-family:Segoe UI,Arial,sans-serif;color:#1e293b;font-size:14px;line-height:1.5\">");
            sb.Append(top);
            sb.Append("<h4>Item Details :</h4>");
            sb.Append("<table border=\"1\" cellspacing=\"0\" cellpadding=\"4\" style=\"border-collapse:collapse;min-width:400px\">");
            sb.Append("<tr><th>Item</th><th>Quantity</th><th>Unit</th><th>Notes</th></tr>");
            foreach (var i in m.Items)
                sb.Append($"<tr><td>{E(i.ITEMNAME)}</td><td>{E(i.QUANTITY?.ToString("0.##"))}</td><td>{E(i.UNIT)}</td><td>{E(i.NOTES)}</td></tr>");
            sb.Append("</table>");
            sb.Append($"<h3>NB: Please login to <a href=\"{E(link)}\" target=\"_blank\">Admin 24/7</a> for more details</h3>");
            sb.Append("<span style=\"color:#64748b;font-size:12px\">This is an automatic message from Admin Management Software. Please do not reply.</span>");
            sb.Append("</div>");
            return sb.ToString();
        }
    }
}
