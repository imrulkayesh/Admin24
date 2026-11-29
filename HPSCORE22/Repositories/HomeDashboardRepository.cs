// Repositories/HomeDashboardRepository.cs
// Home dashboard: HM_NOTICE / HM_EVENT / HM_DOCUMENT (App_Data/Sql/Home_Dashboard.sql) and the KPI queries of
// Service (all my requests), Meeting (same rules as MeetingDashboardProvider) and Register Khata.
// Bind variables: never Oracle reserved words (ORA-01745); parameters are given in the same order as in the SQL
// (ODP.NET binds by position here).
using AlphaCare.Interface;
using AlphaCare.Models;
using Dapper;
using QCMS.Services;

namespace Admin360.Repositories
{
    public class HomeDashboardRepository : IHomeDashboardRepository
    {
        private readonly DatabaseService _databaseService;

        public HomeDashboardRepository(DatabaseService databaseService)
        {
            _databaseService = databaseService;
        }

        public bool HasMenuPermission(string staffId, string url)
        {
            using var conn = _databaseService.GetConnection();
            const string sql = @"
                SELECT COUNT(1) FROM UC_USERROLE R
                 WHERE R.STAFFID = :StaffId
                   AND (R.ROLEID = 1 OR R.ROLEID IN (
                        SELECT TP.ROLEID
                          FROM UC_TASKPERMISSION_COPY TP
                         INNER JOIN UC_TASKMANAGER_COPY T ON T.ID = TP.TASKID
                         WHERE LOWER(LTRIM(TRIM(T.URL), '~/')) = :Url))";
            string u = (url ?? "").Trim().TrimStart('~', '/').ToLowerInvariant();
            return conn.ExecuteScalar<int>(sql, new { StaffId = staffId, Url = u }) > 0;
        }

        // ================================================================ NOTICES

        private const string NoticeSelect = @"
            SELECT N.ID, N.TITLE, N.BODY, N.PRIORITY, N.DEPARTMENT, N.NOTICEDATE, N.EXPIRYDATE, N.ISPUBLISHED,
                   N.CREATEDBY, N.CREATEDATE, E.EMPLOYEENAME CREATEDBYNAME
              FROM HM_NOTICE N
              LEFT JOIN EM_EMPLOYEE E ON E.STAFFID = N.CREATEDBY";

        public List<HmNotice> GetNotices(bool publishedOnly)
        {
            using var conn = _databaseService.GetConnection();
            string sql = publishedOnly
                ? "SELECT * FROM (" + NoticeSelect + @"
                     WHERE N.ISACTIVE = 1 AND N.ISPUBLISHED = 1 AND N.NOTICEDATE < TRUNC(SYSDATE) + 1
                       AND (N.EXPIRYDATE IS NULL OR N.EXPIRYDATE >= TRUNC(SYSDATE))
                     ORDER BY N.NOTICEDATE DESC, N.ID DESC) WHERE ROWNUM <= 30"
                : NoticeSelect + " WHERE N.ISACTIVE = 1 ORDER BY N.NOTICEDATE DESC, N.ID DESC";
            return conn.Query<HmNotice>(sql).ToList();
        }

        public HmNotice? GetNotice(int id)
        {
            using var conn = _databaseService.GetConnection();
            return conn.QueryFirstOrDefault<HmNotice>(NoticeSelect + " WHERE N.ID = :Id AND N.ISACTIVE = 1", new { Id = id });
        }

        public int SaveNotice(HmNoticeSave r, DateTime noticeDate, DateTime? expiryDate, string priority, string staffId)
        {
            using var conn = _databaseService.GetConnection();
            if (r.Id > 0)
                return conn.Execute(@"
                    UPDATE HM_NOTICE
                       SET TITLE = :Title, BODY = :Body, PRIORITY = :Pri, DEPARTMENT = :Dept, NOTICEDATE = :NDate, EXPIRYDATE = :XDate,
                           ISPUBLISHED = :Pub, UPDATEDBY = :ActBy, UPDATEDATE = SYSDATE
                     WHERE ID = :Id AND ISACTIVE = 1",
                    new { Title = r.Title, Body = r.Body, Pri = priority, Dept = r.Department, NDate = noticeDate, XDate = expiryDate,
                          Pub = r.Publish ? 1 : 0, ActBy = staffId, Id = r.Id });
            return conn.Execute(@"
                INSERT INTO HM_NOTICE (ID, TITLE, BODY, PRIORITY, DEPARTMENT, NOTICEDATE, EXPIRYDATE, ISPUBLISHED, ISACTIVE, CREATEDBY, CREATEDATE)
                VALUES (SQ_HM_NOTICE.NEXTVAL, :Title, :Body, :Pri, :Dept, :NDate, :XDate, :Pub, 1, :ActBy, SYSDATE)",
                new { Title = r.Title, Body = r.Body, Pri = priority, Dept = r.Department, NDate = noticeDate, XDate = expiryDate,
                      Pub = r.Publish ? 1 : 0, ActBy = staffId });
        }

        public int SetNoticePublished(int id, bool publish, string staffId) => SetFlag("HM_NOTICE", "ISPUBLISHED", publish ? 1 : 0, id, staffId);
        public int DeleteNotice(int id, string staffId) => SetFlag("HM_NOTICE", "ISACTIVE", 0, id, staffId);

        // table / column names are constants of this class (never user input)
        private int SetFlag(string table, string column, int value, int id, string staffId)
        {
            using var conn = _databaseService.GetConnection();
            return conn.Execute($"UPDATE {table} SET {column} = :Val, UPDATEDBY = :ActBy, UPDATEDATE = SYSDATE WHERE ID = :Id AND ISACTIVE = 1",
                                new { Val = value, ActBy = staffId, Id = id });
        }

        // ================================================================ EVENTS

        private const string EventSelect = @"
            SELECT V.ID, V.TITLE, V.DESCRIPTION, V.EVENTDATE, V.LOCATION, V.ATTENDEES, V.COLOR, V.ISPUBLISHED, V.CREATEDBY,
                   E.EMPLOYEENAME CREATEDBYNAME
              FROM HM_EVENT V
              LEFT JOIN EM_EMPLOYEE E ON E.STAFFID = V.CREATEDBY";

        public List<HmEvent> GetEvents(bool publishedOnly)
        {
            using var conn = _databaseService.GetConnection();
            string sql = publishedOnly
                ? "SELECT * FROM (" + EventSelect + @"
                     WHERE V.ISACTIVE = 1 AND V.ISPUBLISHED = 1 AND V.EVENTDATE >= TRUNC(SYSDATE)
                     ORDER BY V.EVENTDATE) WHERE ROWNUM <= 30"
                : EventSelect + " WHERE V.ISACTIVE = 1 ORDER BY V.EVENTDATE DESC";
            return conn.Query<HmEvent>(sql).ToList();
        }

        public HmEvent? GetEvent(int id)
        {
            using var conn = _databaseService.GetConnection();
            return conn.QueryFirstOrDefault<HmEvent>(EventSelect + " WHERE V.ID = :Id AND V.ISACTIVE = 1", new { Id = id });
        }

        public int SaveEvent(HmEventSave r, DateTime eventDate, int? attendees, string color, string staffId)
        {
            using var conn = _databaseService.GetConnection();
            if (r.Id > 0)
                return conn.Execute(@"
                    UPDATE HM_EVENT
                       SET TITLE = :Title, DESCRIPTION = :Descr, EVENTDATE = :EDate, LOCATION = :Loc, ATTENDEES = :Att, COLOR = :Col,
                           ISPUBLISHED = :Pub, UPDATEDBY = :ActBy, UPDATEDATE = SYSDATE
                     WHERE ID = :Id AND ISACTIVE = 1",
                    new { Title = r.Title, Descr = r.Description, EDate = eventDate, Loc = r.Location, Att = attendees, Col = color,
                          Pub = r.Publish ? 1 : 0, ActBy = staffId, Id = r.Id });
            return conn.Execute(@"
                INSERT INTO HM_EVENT (ID, TITLE, DESCRIPTION, EVENTDATE, LOCATION, ATTENDEES, COLOR, ISPUBLISHED, ISACTIVE, CREATEDBY, CREATEDATE)
                VALUES (SQ_HM_EVENT.NEXTVAL, :Title, :Descr, :EDate, :Loc, :Att, :Col, :Pub, 1, :ActBy, SYSDATE)",
                new { Title = r.Title, Descr = r.Description, EDate = eventDate, Loc = r.Location, Att = attendees, Col = color,
                      Pub = r.Publish ? 1 : 0, ActBy = staffId });
        }

        public int SetEventPublished(int id, bool publish, string staffId) => SetFlag("HM_EVENT", "ISPUBLISHED", publish ? 1 : 0, id, staffId);
        public int DeleteEvent(int id, string staffId) => SetFlag("HM_EVENT", "ISACTIVE", 0, id, staffId);

        // ================================================================ DOCUMENTS

        private const string DocSelect = @"
            SELECT D.ID, D.CATEGORY, D.TITLE, D.FILENAME, D.ORIGINALNAME, D.CONTENTTYPE, D.FILESIZE, D.ISPUBLISHED, D.CREATEDATE,
                   E.EMPLOYEENAME CREATEDBYNAME
              FROM HM_DOCUMENT D
              LEFT JOIN EM_EMPLOYEE E ON E.STAFFID = D.CREATEDBY";

        public List<HmDocument> GetDocuments(bool publishedOnly)
        {
            using var conn = _databaseService.GetConnection();
            return conn.Query<HmDocument>(DocSelect + " WHERE D.ISACTIVE = 1" + (publishedOnly ? " AND D.ISPUBLISHED = 1" : "") +
                                          " ORDER BY D.CATEGORY, D.CREATEDATE DESC").ToList();
        }

        public HmDocument? GetDocument(int id)
        {
            using var conn = _databaseService.GetConnection();
            return conn.QueryFirstOrDefault<HmDocument>(DocSelect + " WHERE D.ID = :Id AND D.ISACTIVE = 1", new { Id = id });
        }

        public int InsertDocument(string category, string title, string fileName, string originalName, string contentType, long size, bool publish, string staffId)
        {
            using var conn = _databaseService.GetConnection();
            return conn.Execute(@"
                INSERT INTO HM_DOCUMENT (ID, CATEGORY, TITLE, FILENAME, ORIGINALNAME, CONTENTTYPE, FILESIZE, ISPUBLISHED, ISACTIVE, CREATEDBY, CREATEDATE)
                VALUES (SQ_HM_DOCUMENT.NEXTVAL, :Cat, :Title, :Fn, :Orig, :Ct, :Sz, :Pub, 1, :ActBy, SYSDATE)",
                new { Cat = category, Title = title, Fn = fileName, Orig = originalName, Ct = contentType, Sz = size, Pub = publish ? 1 : 0, ActBy = staffId });
        }

        public int UpdateDocument(int id, string category, string title, string staffId)
        {
            using var conn = _databaseService.GetConnection();
            return conn.Execute("UPDATE HM_DOCUMENT SET CATEGORY = :Cat, TITLE = :Title, UPDATEDBY = :ActBy, UPDATEDATE = SYSDATE WHERE ID = :Id AND ISACTIVE = 1",
                                new { Cat = category, Title = title, ActBy = staffId, Id = id });
        }

        public int SetDocumentPublished(int id, bool publish, string staffId) => SetFlag("HM_DOCUMENT", "ISPUBLISHED", publish ? 1 : 0, id, staffId);
        public int DeleteDocument(int id, string staffId) => SetFlag("HM_DOCUMENT", "ISACTIVE", 0, id, staffId);

        // ================================================================ KPI: DISPATCH (same rules as the Dispatch dashboard cards)

        public int CountDispatch(string kind, string staffId)
        {
            var q = DispatchDashboardSql.Of(kind, staffId);
            if (q == null) return 0;
            using var conn = _databaseService.GetConnection();
            return conn.ExecuteScalar<int>("SELECT COUNT(*)" + q.Value.Sql, q.Value.Args);
        }

        // ================================================================ KPI: SERVICE (all my requests)

        public int CountMyServiceRequests(string staffId)
        {
            using var conn = _databaseService.GetConnection();
            return conn.ExecuteScalar<int>("SELECT COUNT(*) FROM SC_SERVICEREQUEST WHERE ISOPEN = 0 AND FROMSTAFFID = :Staff", new { Staff = staffId });
        }

        public List<HmServiceRow> GetMyServiceRequests(string staffId, int maxRows)
        {
            using var conn = _databaseService.GetConnection();
            string sql = $@"
                SELECT * FROM (
                    SELECT S.ID, S.SERVICEID, S.CREATEDATE, NVL(S.STATUS, 0) STATUS, NVL(S.ISAPPROVED, 0) ISAPPROVED,
                           C.CATEGORYNAME, SC.SERVICECENTERNAME
                      FROM SC_SERVICEREQUEST S
                      LEFT JOIN SC_CATEGORY C ON C.ID = S.CATEGORYID
                      LEFT JOIN SC_SERVICECENTER SC ON SC.ID = S.SERVICECENTERID
                     WHERE S.ISOPEN = 0 AND S.FROMSTAFFID = :Staff
                     ORDER BY S.CREATEDATE DESC)
                 WHERE ROWNUM <= {Math.Clamp(maxRows, 1, 2000)}";
            return conn.Query<HmServiceRow>(sql, new { Staff = staffId }).ToList();
        }

        // ================================================================ KPI: MEETING (rules of MeetingDashboardProvider)

        public List<HmMeetingRow> GetMyMeetings(string staffId, DateTime from, DateTime to)
        {
            using var conn = _databaseService.GetConnection();
            const string sql = @"
                SELECT M.ID, M.MEETINGTITLE, M.STARTTIME, M.ENDTIME, NVL(M.ISAPPROVED, 0) AS ISAPPROVED, MR.ROOMTITLE, B.CENTERCODE
                  FROM MT_MEETING M
                 INNER JOIN MT_MEETINGROOM MR ON MR.ID = M.MROOMID
                 INNER JOIN BS_BUSINESSCENTER B ON B.ID = MR.BUSINESSCENTERID
                 WHERE NVL(M.STATUS, 0) = 0
                   AND M.STARTTIME >= :FromDate
                   AND M.STARTTIME <  :ToDate
                   AND ( EXISTS (SELECT 1 FROM MT_PERTICIPANT MP WHERE MP.MEETINGID = M.ID AND MP.STAFFID = :StaffId1)
                         OR M.CHAIRPERSONSTAFFID = :StaffId2
                         OR M.CREATEDBY = :StaffId3 )
                 ORDER BY M.STARTTIME";
            return conn.Query<HmMeetingRow>(sql, new { FromDate = from, ToDate = to, StaffId1 = staffId, StaffId2 = staffId, StaffId3 = staffId }).ToList();
        }

        public List<HmMeetingRow> GetMeetingsForMyApproval(string staffId)
        {
            using var conn = _databaseService.GetConnection();
            const string sql = @"
                SELECT M.ID, M.MEETINGTITLE, M.STARTTIME, M.ENDTIME, NVL(M.ISAPPROVED, 0) AS ISAPPROVED, MR.ROOMTITLE, B.CENTERCODE
                  FROM MT_MEETING M
                 INNER JOIN MT_MEETINGROOM MR ON MR.ID = M.MROOMID
                 INNER JOIN BS_BUSINESSCENTER B ON B.ID = MR.BUSINESSCENTERID
                 WHERE MR.ADMINSTAFFID = :StaffId
                   AND NVL(M.ISAPPROVED, 0) = 0
                   AND NVL(M.STATUS, 0) = 0
                   AND M.ENDTIME >= SYSDATE
                 ORDER BY M.STARTTIME";
            return conn.Query<HmMeetingRow>(sql, new { StaffId = staffId }).ToList();
        }

        // ================================================================ KPI: REGISTER KHATA

        public int GetUserCenterId(string staffId)
        {
            using var conn = _databaseService.GetConnection();
            return conn.ExecuteScalar<int?>("SELECT BUSINESSCENTERID FROM EM_EMPLOYEE WHERE STAFFID = :StaffId AND ROWNUM = 1", new { StaffId = staffId }) ?? 0;
        }

        // the three registers of a location (TO_NCHAR: the columns may be VARCHAR2 or NVARCHAR2 - UNION needs one type)
        public List<HmRegisterRow> GetRegisterEntries(int centerId, DateTime since, int maxRows)
        {
            using var conn = _databaseService.GetConnection();
            string sql = $@"
                SELECT * FROM (
                    SELECT 'Guest' KIND, G.ID, TO_NCHAR(G.GUESTNAME) NAME, TO_NCHAR(G.REASON) DETAIL, G.CREATEDATE, TO_NCHAR(B.CENTERNAME) CENTERNAME
                      FROM RK_GUESTKHATA G INNER JOIN BS_BUSINESSCENTER B ON B.ID = G.LOCATIONID
                     WHERE G.LOCATIONID = :Loc1 AND G.CREATEDATE >= :Since1
                    UNION ALL
                    SELECT 'Document', D.ID, TO_NCHAR(D.DOCUMENTNAME), TO_NCHAR(D.SENDERNAME) || TO_NCHAR(' to ') || TO_NCHAR(D.RECEIVERNAME), D.CREATEDATE, TO_NCHAR(B.CENTERNAME)
                      FROM RK_DOCUMENT D INNER JOIN BS_BUSINESSCENTER B ON B.ID = D.LOCATIONID
                     WHERE D.LOCATIONID = :Loc2 AND D.CREATEDATE >= :Since2
                    UNION ALL
                    SELECT 'Vehicle', V.ID, TO_NCHAR(V.VEHICLENO), TO_NCHAR(V.DRIVERNAME), V.CREATEDATE, TO_NCHAR(B.CENTERNAME)
                      FROM RK_VEHICLEINOUT V INNER JOIN BS_BUSINESSCENTER B ON B.ID = V.LOCATIONID
                     WHERE V.LOCATIONID = :Loc3 AND V.CREATEDATE >= :Since3
                     ORDER BY 5 DESC)
                 WHERE ROWNUM <= {Math.Clamp(maxRows, 1, 2000)}";
            return conn.Query<HmRegisterRow>(sql, new { Loc1 = centerId, Since1 = since, Loc2 = centerId, Since2 = since, Loc3 = centerId, Since3 = since }).ToList();
        }

        public int CountRegisterEntries(int centerId, DateTime since)
        {
            using var conn = _databaseService.GetConnection();
            const string sql = @"
                SELECT (SELECT COUNT(*) FROM RK_GUESTKHATA WHERE LOCATIONID = :Loc1 AND CREATEDATE >= :Since1)
                     + (SELECT COUNT(*) FROM RK_DOCUMENT WHERE LOCATIONID = :Loc2 AND CREATEDATE >= :Since2)
                     + (SELECT COUNT(*) FROM RK_VEHICLEINOUT WHERE LOCATIONID = :Loc3 AND CREATEDATE >= :Since3)
                  FROM DUAL";
            return conn.ExecuteScalar<int>(sql, new { Loc1 = centerId, Since1 = since, Loc2 = centerId, Since2 = since, Loc3 = centerId, Since3 = since });
        }

        public List<HmIssueRow> GetOpenIssues(string staffId, int maxRows)
        {
            using var conn = _databaseService.GetConnection();
            string sql = $@"
                SELECT * FROM (
                    SELECT IM.ID, IM.TRNO, IM.STAFFID, IM.PURPOSE, IM.ISSUEDATE, IM.RETURNDATE, W.WAREHOUSENAME
                      FROM RK_ISSUEMASTER IM
                     INNER JOIN RK_WAREHOUSE W ON W.ID = IM.WAREHOUSEID
                     WHERE IM.ISSUESTATUS = 1 AND IM.ACTIVESTATUS = 1
                       AND IM.WAREHOUSEID IN (SELECT E.WAREHOUSEID FROM EM_EMPLOYEE E WHERE E.STAFFID = :StaffId)
                     ORDER BY IM.ISSUEDATE)
                 WHERE ROWNUM <= {Math.Clamp(maxRows, 1, 2000)}";
            return conn.Query<HmIssueRow>(sql, new { StaffId = staffId }).ToList();
        }
    }
}
