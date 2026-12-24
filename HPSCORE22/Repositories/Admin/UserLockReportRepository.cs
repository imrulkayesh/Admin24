// Repositories/Admin/UserLockReportRepository.cs
// User lock monitoring reports - READ ONLY (no UPDATE of UC_USERS anywhere: login and locking logic untouched).
//
// Schema (YA):
//   UC_USERS     ID (PK) / USERNAME (unique) / ISACTIVE INTEGER / INACTIVETYPE VARCHAR2(10) / LOCKCOUNT INTEGER (nullable)
//                / LASTLOCKDATE DATE
//   EM_EMPLOYEE  STAFFID (PK) / USERID -> UC_USERS.USERNAME (FK, DISABLE NOVALIDATE) / BUSINESSCENTERID -> BS_BUSINESSCENTER
//   "Location" of the app = BS_BUSINESSCENTER (CENTERCODE / CENTERNAME), as in Dispatch and User Management.
// User -> employee: by the FK (E.USERID = U.USERNAME; the newest employee row when several point to one user),
//   else by staff id (E.STAFFID = U.ID). Users without an employee row are kept ("No location"), never dropped.
// Rules: ISACTIVE = 0 -> locked; INACTIVETYPE = 'Dispatch' -> locked for pending Dispatch Gate Check.
// PENDING_GATE = dispatches still waiting for the gate check, same rule as the login's pending-gate-check list
//   (UserRepository.GetPendingGateCheckDispatches): STATUSID = 2, GATEPASS = 0, sender location active and not a
//   depot / sales office, created from 05-Oct-2026, matched on DP_DISPATCH.CREATEDBY = UC_USERS.USERNAME.
// ODP.NET binds by POSITION: every bind name is used once and the parameters are added in SQL order.
using AlphaCare.Interface;
using AlphaCare.Models;
using Dapper;
using QCMS.Services;

namespace Admin360.Repositories
{
    public class UserLockReportRepository : IUserLockReportRepository
    {
        private static readonly DateTime GateCheckFromDate = new DateTime(2026, 10, 5);   // = UserRepository.GateCheckFromDate

        private readonly DatabaseService _databaseService;

        public UserLockReportRepository(DatabaseService databaseService)
        {
            _databaseService = databaseService;
        }

        // same rule as LoginLogRepository / ErrorLogRepository + super admin (ROLEID = 1)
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

        public List<SetupOption> Locations()
        {
            using var conn = _databaseService.GetConnection();
            return conn.Query<SetupOption>(@"
                SELECT TO_CHAR(ID) AS ""Value"", CENTERNAME || NVL2(CENTERCODE, ' (' || CENTERCODE || ')', '') AS ""Text""
                  FROM BS_BUSINESSCENTER ORDER BY CENTERNAME").ToList();
        }

        // one row per user with his location (see the header for the matching)
        private const string UserBase = @"
            WITH EMP_U AS (
                SELECT E.USERID, E.BUSINESSCENTERID, E.EMPLOYEENAME, E.DEPARTMENTID, E.DESIGNATIONID,
                       ROW_NUMBER() OVER (PARTITION BY E.USERID ORDER BY E.ID DESC NULLS LAST, E.STAFFID DESC) AS RN
                  FROM EM_EMPLOYEE E
                 WHERE E.USERID IS NOT NULL),
            PEND AS (
                SELECT D.CREATEDBY, COUNT(*) AS CNT
                  FROM DP_DISPATCH D
                 INNER JOIN BS_BUSINESSCENTER SB ON SB.ID = D.SENDBUSINESSCENTERID
                 WHERE D.STATUSID = 2
                   AND D.GATEPASS = 0
                   AND D.CREATEDATE < SYSDATE
                   AND TRUNC(D.CREATEDATE) >= :GateFrom
                   AND SB.ISDEPOTORSALESOFFICE = 0
                   AND SB.LOCATIONSTATUS = 1
                 GROUP BY D.CREATEDBY),
            USR AS (
                SELECT U.ID AS USER_ID, U.USERNAME,
                       NVL(U.ISACTIVE, 1) AS ISACTIVE, U.INACTIVETYPE,
                       NVL(U.LOCKCOUNT, 0) AS LOCKCOUNT, U.LASTLOCKDATE,
                       CASE WHEN E1.USERID IS NOT NULL THEN E1.EMPLOYEENAME ELSE E2.EMPLOYEENAME END AS EMPLOYEENAME,
                       CASE WHEN E1.USERID IS NOT NULL THEN E1.BUSINESSCENTERID ELSE E2.BUSINESSCENTERID END AS CENTERID,
                       CASE WHEN E1.USERID IS NOT NULL THEN E1.DEPARTMENTID ELSE E2.DEPARTMENTID END AS DEPTID,
                       CASE WHEN E1.USERID IS NOT NULL THEN E1.DESIGNATIONID ELSE E2.DESIGNATIONID END AS DESIGID,
                       NVL(P.CNT, 0) AS PENDING_GATE
                  FROM UC_USERS U
                  LEFT JOIN EMP_U E1 ON E1.USERID = U.USERNAME AND E1.RN = 1
                  LEFT JOIN EM_EMPLOYEE E2 ON E2.STAFFID = U.ID
                  LEFT JOIN PEND P ON P.CREATEDBY = U.USERNAME)";

        // location filter (shared by both reports): > 0 one location, -1 users without a location
        private static string LocationCondition(DynamicParameters p, int centerId, string alias)
        {
            string sql = "";
            if (centerId > 0) { sql += $" AND {alias}CENTERID = :CenterId"; p.Add("CenterId", centerId); }
            else if (centerId == -1) sql += $" AND {alias}CENTERID IS NULL";
            return sql;
        }

        public List<UserLockRow> Users(UserLockFilter f, int maxRows)
        {
            var p = new DynamicParameters();
            p.Add("GateFrom", GateCheckFromDate);

            string sql = UserBase + @"
            SELECT X.USER_ID, X.USERNAME, X.EMPLOYEENAME, X.CENTERID, B.CENTERCODE, B.CENTERNAME,
                   D.DEPARTMENTNAME AS DEPARTMENT, DE.DESIGNATIONNAME AS DESIGNATION,
                   X.LOCKCOUNT, X.LASTLOCKDATE, X.ISACTIVE, X.INACTIVETYPE, X.PENDING_GATE
              FROM USR X
              LEFT JOIN BS_BUSINESSCENTER B ON B.ID = X.CENTERID
              LEFT JOIN BS_DEPARTMENT D ON D.ID = X.DEPTID
              LEFT JOIN BS_DESIGNATION DE ON DE.ID = X.DESIGID
             WHERE 1 = 1";

            sql += LocationCondition(p, f.CenterId, "X.");
            if (f.From.HasValue) { sql += " AND X.LASTLOCKDATE >= :FromDate"; p.Add("FromDate", f.From.Value.Date); }
            if (f.To.HasValue) { sql += " AND X.LASTLOCKDATE < :ToDate"; p.Add("ToDate", f.To.Value.Date.AddDays(1)); }
            if (!string.IsNullOrWhiteSpace(f.User))
            {
                string u = f.User.Trim();
                sql += @" AND (UPPER(X.USER_ID) LIKE '%' || UPPER(:Usr1) || '%'
                            OR UPPER(X.USERNAME) LIKE '%' || UPPER(:Usr2) || '%'
                            OR UPPER(X.EMPLOYEENAME) LIKE '%' || UPPER(:Usr3) || '%')";
                p.Add("Usr1", u); p.Add("Usr2", u); p.Add("Usr3", u);
            }
            switch (f.Status)
            {
                case UserLockStatus.Locked: sql += " AND X.ISACTIVE = 0"; break;
                case UserLockStatus.Gate: sql += " AND X.ISACTIVE = 0 AND X.INACTIVETYPE = 'Dispatch'"; break;
                case UserLockStatus.Other: sql += " AND X.ISACTIVE = 0 AND (X.INACTIVETYPE IS NULL OR X.INACTIVETYPE <> 'Dispatch')"; break;
                case UserLockStatus.Active: sql += " AND X.ISACTIVE <> 0"; break;
                case UserLockStatus.High: sql += " AND X.LOCKCOUNT >= :High"; p.Add("High", Math.Max(1, f.High)); break;
                case UserLockStatus.All: break;
                default: sql += " AND (X.ISACTIVE = 0 OR X.LOCKCOUNT > 0)"; break;          // ANY
            }
            sql += " ORDER BY X.LOCKCOUNT DESC, X.LASTLOCKDATE DESC NULLS LAST, X.USER_ID";

            using var conn = _databaseService.GetConnection();
            return conn.Query<UserLockRow>("SELECT * FROM (" + sql + ") WHERE ROWNUM <= " + Math.Clamp(maxRows, 1, 20000), p).ToList();
        }

        // one row per location. TOTAL / ACTIVE / EVER_LOCKED / HIGH / TOTAL_LOCKS = all users of the location;
        // with a date range LOCKED / GATE / OTHER count only users whose LASTLOCKDATE is in the range.
        public List<LocationLockRow> ByLocation(DateTime? from, DateTime? to, int centerId, int high, bool onlyWithLocks)
        {
            var p = new DynamicParameters();
            p.Add("GateFrom", GateCheckFromDate);

            // the range flag is computed once per user, so the date binds are used once (positional binding)
            string inRange = "1";
            if (from.HasValue && to.HasValue) inRange = "CASE WHEN X.LASTLOCKDATE >= :FromDate AND X.LASTLOCKDATE < :ToDate THEN 1 ELSE 0 END";
            else if (from.HasValue) inRange = "CASE WHEN X.LASTLOCKDATE >= :FromDate THEN 1 ELSE 0 END";
            else if (to.HasValue) inRange = "CASE WHEN X.LASTLOCKDATE < :ToDate THEN 1 ELSE 0 END";

            string sql = UserBase + @",
            FLAGGED AS (
                SELECT X.*, " + inRange + @" AS IN_RANGE, CASE WHEN X.LOCKCOUNT >= :High THEN 1 ELSE 0 END AS IS_HIGH
                  FROM USR X)
            SELECT X.CENTERID, B.CENTERCODE, B.CENTERNAME,
                   COUNT(*) AS TOTAL_USERS,
                   SUM(CASE WHEN X.ISACTIVE <> 0 THEN 1 ELSE 0 END) AS ACTIVE_USERS,
                   SUM(CASE WHEN X.ISACTIVE = 0 AND X.IN_RANGE = 1 THEN 1 ELSE 0 END) AS LOCKED_USERS,
                   SUM(CASE WHEN X.ISACTIVE = 0 AND X.INACTIVETYPE = 'Dispatch' AND X.IN_RANGE = 1 THEN 1 ELSE 0 END) AS GATE_USERS,
                   SUM(CASE WHEN X.ISACTIVE = 0 AND (X.INACTIVETYPE IS NULL OR X.INACTIVETYPE <> 'Dispatch') AND X.IN_RANGE = 1 THEN 1 ELSE 0 END) AS OTHER_LOCKED,
                   SUM(CASE WHEN X.LOCKCOUNT > 0 THEN 1 ELSE 0 END) AS EVER_LOCKED,
                   SUM(X.IS_HIGH) AS HIGH_USERS,
                   SUM(X.LOCKCOUNT) AS TOTAL_LOCKS,
                   MAX(X.LASTLOCKDATE) AS LAST_LOCK
              FROM FLAGGED X
              LEFT JOIN BS_BUSINESSCENTER B ON B.ID = X.CENTERID
             WHERE 1 = 1";

            if (from.HasValue) p.Add("FromDate", from.Value.Date);
            if (to.HasValue) p.Add("ToDate", to.Value.Date.AddDays(1));
            p.Add("High", Math.Max(1, high));
            sql += LocationCondition(p, centerId, "X.");
            sql += " GROUP BY X.CENTERID, B.CENTERCODE, B.CENTERNAME";
            if (onlyWithLocks) sql += " HAVING SUM(CASE WHEN X.ISACTIVE = 0 AND X.IN_RANGE = 1 THEN 1 ELSE 0 END) > 0";
            sql += " ORDER BY LOCKED_USERS DESC, GATE_USERS DESC, B.CENTERNAME NULLS LAST";

            using var conn = _databaseService.GetConnection();
            return conn.Query<LocationLockRow>(sql, p).ToList();
        }
    }
}
