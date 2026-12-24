// Repositories/Admin/ErrorLogRepository.cs
// APP_ERROR_LOG reads + status changes for the admin pages (/ErrorLog). Table script: App_Data/Sql/APP_ERROR_LOG.sql.
// Same stack as every other repository: DatabaseService (Oracle) + Dapper, parameterized queries only.
// ODP.NET binds by POSITION: every bind name is used once and the parameters are added in SQL order.
using AlphaCare.Interface;
using AlphaCare.Models;
using Dapper;
using QCMS.Services;

namespace Admin360.Repositories
{
    public class ErrorLogRepository : IErrorLogRepository
    {
        private readonly DatabaseService _databaseService;

        public ErrorLogRepository(DatabaseService databaseService)
        {
            _databaseService = databaseService;
        }

        // same rule as LoginLogRepository / DispatchRepository + super admin bypass (ROLEID = 1)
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

        public bool IsSuperAdmin(string staffId)
        {
            using var conn = _databaseService.GetConnection();
            return conn.ExecuteScalar<int>("SELECT COUNT(1) FROM UC_USERROLE WHERE STAFFID = :StaffId AND ROLEID = 1",
                                           new { StaffId = staffId }) > 0;
        }

        private const string ListColumns = @"
            ID, ERROR_ID, LOG_TIME, LOG_LEVEL, ERROR_TYPE, IS_HANDLED, MODULE, CONTROLLER, ACTION, HTTP_METHOD, REQUEST_URL,
            STAFF_ID, USER_NAME, EXCEPTION_TYPE, ERROR_CODE, MESSAGE, STATUS";

        public List<ErrorLogRow> Search(ErrorLogFilter f, int maxRows)
        {
            var p = new DynamicParameters();
            string sql = "SELECT " + ListColumns + " FROM APP_ERROR_LOG WHERE 1 = 1";

            if (f.From.HasValue) { sql += " AND LOG_TIME >= :FromDate"; p.Add("FromDate", f.From.Value.Date); }
            if (f.To.HasValue) { sql += " AND LOG_TIME < :ToDate"; p.Add("ToDate", f.To.Value.Date.AddDays(1)); }
            if (f.Level.Length > 0) { sql += " AND LOG_LEVEL = :Lvl"; p.Add("Lvl", f.Level); }
            if (f.Type.Length > 0) { sql += " AND ERROR_TYPE = :Typ"; p.Add("Typ", f.Type); }
            if (f.Module.Length > 0) { sql += " AND MODULE = :Mdl"; p.Add("Mdl", f.Module); }
            if (f.Status.Length > 0) { sql += " AND STATUS = :Stat"; p.Add("Stat", f.Status); }
            if (f.Handled.Length > 0) { sql += " AND IS_HANDLED = :Hnd"; p.Add("Hnd", f.Handled); }
            if (!string.IsNullOrWhiteSpace(f.Text))
            {
                string t = f.Text.Trim();
                sql += @" AND (ERROR_ID = :Txt1
                           OR UPPER(MESSAGE) LIKE '%' || UPPER(:Txt2) || '%'
                           OR UPPER(EXCEPTION_TYPE) LIKE '%' || UPPER(:Txt3) || '%'
                           OR UPPER(REQUEST_URL) LIKE '%' || UPPER(:Txt4) || '%'
                           OR UPPER(ERROR_CODE) = UPPER(:Txt5))";
                p.Add("Txt1", t.ToUpperInvariant()); p.Add("Txt2", t); p.Add("Txt3", t); p.Add("Txt4", t); p.Add("Txt5", t);
            }
            if (!string.IsNullOrWhiteSpace(f.User))
            {
                string u = f.User.Trim();
                sql += " AND (STAFF_ID = :Usr1 OR USER_ID = :Usr2 OR UPPER(USER_NAME) LIKE '%' || UPPER(:Usr3) || '%')";
                p.Add("Usr1", u); p.Add("Usr2", u); p.Add("Usr3", u);
            }
            sql += " ORDER BY LOG_TIME DESC, ID DESC";

            using var conn = _databaseService.GetConnection();
            string limited = "SELECT * FROM (" + sql + ") WHERE ROWNUM <= " + Math.Clamp(maxRows, 1, 10000);
            return conn.Query<ErrorLogRow>(limited, p).ToList();
        }

        public List<string> Modules()
        {
            using var conn = _databaseService.GetConnection();
            return conn.Query<string>("SELECT DISTINCT MODULE FROM APP_ERROR_LOG WHERE MODULE IS NOT NULL ORDER BY MODULE").ToList();
        }

        public ErrorLogDetail? Get(string errorId)
        {
            string id = (errorId ?? "").Trim();
            if (id.Length == 0 || id.Length > 30) return null;
            using var conn = _databaseService.GetConnection();
            const string cols = @"
                ID, ERROR_ID, LOG_TIME, LOG_LEVEL, ERROR_TYPE, SOURCE, IS_HANDLED, MODULE, CONTROLLER, ACTION, HTTP_METHOD,
                REQUEST_URL, STAFF_ID, USER_ID, USER_NAME, CLIENT_IP, LOGGER, EXCEPTION_TYPE, ERROR_CODE, MESSAGE, STACK_TRACE,
                TRACE_ID, MACHINE_NAME, APP_NAME, ENVIRONMENT, STATUS, RESOLVED_BY, RESOLVED_ON, REMARKS";
            if (long.TryParse(id, out long rowId))
                return conn.QueryFirstOrDefault<ErrorLogDetail>("SELECT " + cols + " FROM APP_ERROR_LOG WHERE ID = :RowId", new { RowId = rowId });
            return conn.QueryFirstOrDefault<ErrorLogDetail>("SELECT " + cols + " FROM APP_ERROR_LOG WHERE ERROR_ID = :ErrId",
                                                            new { ErrId = id.ToUpperInvariant() });
        }

        public int SetStatus(IEnumerable<string> errorIds, string status, string? remarks, string byStaffId)
        {
            using var conn = _databaseService.GetConnection();
            conn.Open();
            using var tx = conn.BeginTransaction();
            string sql = status == "NEW"
                ? "UPDATE APP_ERROR_LOG SET STATUS = 'NEW', RESOLVED_BY = NULL, RESOLVED_ON = NULL, REMARKS = :Rem WHERE ERROR_ID = :ErrId"
                : "UPDATE APP_ERROR_LOG SET STATUS = :Stat, RESOLVED_BY = :ActBy, RESOLVED_ON = SYSDATE, REMARKS = :Rem WHERE ERROR_ID = :ErrId";
            int n = 0;
            foreach (string id in errorIds)
            {
                n += status == "NEW"
                    ? conn.Execute(sql, new { Rem = remarks, ErrId = id }, tx)
                    : conn.Execute(sql, new { Stat = status, ActBy = byStaffId, Rem = remarks, ErrId = id }, tx);
            }
            tx.Commit();
            return n;
        }

        public ErrorReportViewModel Report(DateTime from, DateTime to)
        {
            var vm = new ErrorReportViewModel { From = from.Date, To = to.Date };
            using var conn = _databaseService.GetConnection();

            const string days = @"
                SELECT TRUNC(LOG_TIME) AS DAY,
                       COUNT(*) AS TOTAL,
                       SUM(CASE WHEN LOG_LEVEL = 'Critical' THEN 1 ELSE 0 END) AS CRITICAL_COUNT,
                       SUM(CASE WHEN LOG_LEVEL = 'Error' THEN 1 ELSE 0 END) AS ERROR_COUNT,
                       SUM(CASE WHEN LOG_LEVEL = 'Warning' THEN 1 ELSE 0 END) AS WARNING_COUNT,
                       SUM(CASE WHEN ERROR_TYPE = 'Database' THEN 1 ELSE 0 END) AS DB_COUNT,
                       SUM(CASE WHEN ERROR_TYPE = 'API' THEN 1 ELSE 0 END) AS API_COUNT,
                       SUM(CASE WHEN ERROR_TYPE NOT IN ('Database', 'API') THEN 1 ELSE 0 END) AS APP_COUNT,
                       SUM(CASE WHEN IS_HANDLED = 'N' THEN 1 ELSE 0 END) AS UNHANDLED_COUNT,
                       SUM(CASE WHEN STATUS = 'NEW' THEN 1 ELSE 0 END) AS OPEN_COUNT,
                       COUNT(DISTINCT STAFF_ID) AS USERS_COUNT
                  FROM APP_ERROR_LOG
                 WHERE LOG_TIME >= :FromDate AND LOG_TIME < :ToDate
                 GROUP BY TRUNC(LOG_TIME)
                 ORDER BY TRUNC(LOG_TIME)";
            vm.Days = conn.Query<ErrorDayRow>(days, new { FromDate = vm.From, ToDate = vm.To.AddDays(1) }).ToList();

            const string modules = @"
                SELECT * FROM (
                    SELECT NVL(MODULE, '-') AS MODULE, COUNT(*) AS TOTAL,
                           SUM(CASE WHEN STATUS = 'NEW' THEN 1 ELSE 0 END) AS OPEN_COUNT
                      FROM APP_ERROR_LOG
                     WHERE LOG_TIME >= :FromDate AND LOG_TIME < :ToDate
                     GROUP BY NVL(MODULE, '-')
                     ORDER BY COUNT(*) DESC
                ) WHERE ROWNUM <= 10";
            vm.Modules = conn.Query<ErrorModuleCount>(modules, new { FromDate = vm.From, ToDate = vm.To.AddDays(1) }).ToList();

            // the most frequent errors (same exception type + same beginning of the message)
            const string top = @"
                SELECT * FROM (
                    SELECT NVL(EXCEPTION_TYPE, '-') AS EXCEPTION_TYPE, SUBSTR(MESSAGE, 1, 150) AS MSG, COUNT(*) AS TOTAL,
                           MAX(LOG_TIME) AS LAST_TIME,
                           MAX(ERROR_ID) KEEP (DENSE_RANK LAST ORDER BY LOG_TIME, ID) AS LAST_ERROR_ID
                      FROM APP_ERROR_LOG
                     WHERE LOG_TIME >= :FromDate AND LOG_TIME < :ToDate
                     GROUP BY NVL(EXCEPTION_TYPE, '-'), SUBSTR(MESSAGE, 1, 150)
                     ORDER BY COUNT(*) DESC, MAX(LOG_TIME) DESC
                ) WHERE ROWNUM <= 10";
            vm.Top = conn.Query<ErrorTopRow>(top, new { FromDate = vm.From, ToDate = vm.To.AddDays(1) }).ToList();

            vm.Loaded = true;
            return vm;
        }
    }
}
