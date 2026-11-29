// Interface/IHomeDashboardRepository.cs
// Home dashboard data: Notice Board, Upcoming Events, Documents (manage + show) and the KPI numbers / lists of
// Service (all my requests), Meeting and Register Khata. Dispatch KPIs use DispatchDashboardSql / IDispatchRepository,
// the other Service KPIs use IServiceRepository.GetList (same rules as their own pages).
using AlphaCare.Models;

namespace AlphaCare.Interface
{
    public interface IHomeDashboardRepository
    {
        /// <summary>Menu permission (UC_*_COPY), super admin (ROLEID 1) always</summary>
        bool HasMenuPermission(string staffId, string url);

        // ---------- notices ----------
        /// <summary>publishedOnly = home page (published, not expired, newest first); false = manage list (all active)</summary>
        List<HmNotice> GetNotices(bool publishedOnly);
        HmNotice? GetNotice(int id);
        int SaveNotice(HmNoticeSave r, DateTime noticeDate, DateTime? expiryDate, string priority, string staffId);
        int SetNoticePublished(int id, bool publish, string staffId);
        int DeleteNotice(int id, string staffId);

        // ---------- events ----------
        /// <summary>publishedOnly = home page (published, from today on, nearest first); false = manage list</summary>
        List<HmEvent> GetEvents(bool publishedOnly);
        HmEvent? GetEvent(int id);
        int SaveEvent(HmEventSave r, DateTime eventDate, int? attendees, string color, string staffId);
        int SetEventPublished(int id, bool publish, string staffId);
        int DeleteEvent(int id, string staffId);

        // ---------- documents ----------
        List<HmDocument> GetDocuments(bool publishedOnly);
        HmDocument? GetDocument(int id);
        int InsertDocument(string category, string title, string fileName, string originalName, string contentType, long size, bool publish, string staffId);
        int UpdateDocument(int id, string category, string title, string staffId);
        int SetDocumentPublished(int id, bool publish, string staffId);
        int DeleteDocument(int id, string staffId);

        // ---------- KPIs ----------
        /// <summary>COUNT of a Dispatch dashboard card (DispatchDashboardSql: mine | waiting | approval | gate | receive)</summary>
        int CountDispatch(string kind, string staffId);
        int CountMyServiceRequests(string staffId);
        List<HmServiceRow> GetMyServiceRequests(string staffId, int maxRows);
        /// <summary>My meetings (participant / chairperson / creator, not cancelled) between two times - same rule as the Meeting dashboard</summary>
        List<HmMeetingRow> GetMyMeetings(string staffId, DateTime from, DateTime to);
        /// <summary>Meetings waiting for MY approval as room admin (Meeting dashboard "Waiting For My Approval")</summary>
        List<HmMeetingRow> GetMeetingsForMyApproval(string staffId);
        int GetUserCenterId(string staffId);
        /// <summary>Guest / document / vehicle entries of a location created since a date, newest first</summary>
        List<HmRegisterRow> GetRegisterEntries(int centerId, DateTime since, int maxRows);
        int CountRegisterEntries(int centerId, DateTime since);
        /// <summary>Open Register Khata issues (ISSUESTATUS 1) of the user's warehouse = items still to come back</summary>
        List<HmIssueRow> GetOpenIssues(string staffId, int maxRows);
    }
}
