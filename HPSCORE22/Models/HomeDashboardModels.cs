// Models/HomeDashboardModels.cs
// Home dashboard: Notice Board (HM_NOTICE), Upcoming Events (HM_EVENT), Documents (HM_DOCUMENT) and the KPI cards of the modules.
namespace AlphaCare.Models
{
    public class HmNotice
    {
        public int ID { get; set; }
        public string? TITLE { get; set; }
        public string? BODY { get; set; }
        public string? PRIORITY { get; set; }
        public string? DEPARTMENT { get; set; }
        public DateTime? NOTICEDATE { get; set; }
        public DateTime? EXPIRYDATE { get; set; }
        public int ISPUBLISHED { get; set; }
        public string? CREATEDBY { get; set; }
        public DateTime? CREATEDATE { get; set; }
        public string? CREATEDBYNAME { get; set; }
    }

    public class HmEvent
    {
        public int ID { get; set; }
        public string? TITLE { get; set; }
        public string? DESCRIPTION { get; set; }
        public DateTime? EVENTDATE { get; set; }
        public string? LOCATION { get; set; }
        public int? ATTENDEES { get; set; }
        public string? COLOR { get; set; }
        public int ISPUBLISHED { get; set; }
        public string? CREATEDBY { get; set; }
        public string? CREATEDBYNAME { get; set; }
    }

    public class HmDocument
    {
        public int ID { get; set; }
        public string? CATEGORY { get; set; }
        public string? TITLE { get; set; }
        public string? FILENAME { get; set; }
        public string? ORIGINALNAME { get; set; }
        public string? CONTENTTYPE { get; set; }
        public long? FILESIZE { get; set; }
        public int ISPUBLISHED { get; set; }
        public DateTime? CREATEDATE { get; set; }
        public string? CREATEDBYNAME { get; set; }
    }

    public static class HmCategories
    {
        public static readonly (string Key, string Name, string Icon, string Color)[] All =
        {
            ("ADMINRULES", "Admin Rules", "fa-scale-balanced", "#2563eb"),
            ("HOLIDAY", "Holiday", "fa-umbrella-beach", "#ec4899"),
            ("DRESSCODE", "Dress Code", "fa-shirt", "#0891b2"),
            ("SOFTWAREMANUAL", "Software Manual", "fa-book-open-reader", "#7c3aed")
        };
        public static bool IsValid(string? key) => All.Any(c => c.Key == key);
        public static string NameOf(string? key) => All.FirstOrDefault(c => c.Key == key).Name ?? key ?? "";
    }

    // posted by the Manage page
    public class HmNoticeSave
    {
        public int Id { get; set; }
        public string? Title { get; set; }
        public string? Body { get; set; }
        public string? Priority { get; set; }
        public string? Department { get; set; }
        public string? NoticeDate { get; set; }     // yyyy-MM-dd
        public string? ExpiryDate { get; set; }
        public bool Publish { get; set; }
    }

    public class HmEventSave
    {
        public int Id { get; set; }
        public string? Title { get; set; }
        public string? Description { get; set; }
        public string? EventDate { get; set; }      // yyyy-MM-ddTHH:mm (datetime-local) or dd/MM/yyyy HH:mm
        public string? Location { get; set; }
        public string? Attendees { get; set; }
        public string? Color { get; set; }
        public bool Publish { get; set; }
    }

    /// <summary>One row of a KPI detail list (same JSON shape as Dispatch/DashboardDetails)</summary>
    public class HmDetailRow
    {
        public string? Url { get; set; }
        public string? Tx { get; set; }              // first column (id / number / name)
        public string? Date { get; set; }
        public string? Type { get; set; }
        public string? Receiver { get; set; }
        public string? ReceiverSub { get; set; }
        public string? Sender { get; set; }
        public string? SenderSub { get; set; }
        public string? Status { get; set; }
        public string? StatusColor { get; set; }
        public int? Days { get; set; }
    }

    public class HmMeetingRow
    {
        public long ID { get; set; }
        public string? MEETINGTITLE { get; set; }
        public DateTime STARTTIME { get; set; }
        public DateTime ENDTIME { get; set; }
        public int ISAPPROVED { get; set; }
        public string? ROOMTITLE { get; set; }
        public string? CENTERCODE { get; set; }
    }

    public class HmRegisterRow
    {
        public string? KIND { get; set; }            // Guest | Document | Vehicle
        public long ID { get; set; }
        public string? NAME { get; set; }
        public string? DETAIL { get; set; }
        public DateTime? CREATEDATE { get; set; }
        public string? CENTERNAME { get; set; }
    }

    public class HmIssueRow
    {
        public long ID { get; set; }
        public string? TRNO { get; set; }
        public string? STAFFID { get; set; }
        public string? PURPOSE { get; set; }
        public DateTime? ISSUEDATE { get; set; }
        public DateTime? RETURNDATE { get; set; }
        public string? WAREHOUSENAME { get; set; }
    }

    public class HmServiceRow
    {
        public long ID { get; set; }
        public string? SERVICEID { get; set; }
        public DateTime? CREATEDATE { get; set; }
        public int STATUS { get; set; }
        public int ISAPPROVED { get; set; }
        public string? CATEGORYNAME { get; set; }
        public string? SERVICECENTERNAME { get; set; }
    }
}
