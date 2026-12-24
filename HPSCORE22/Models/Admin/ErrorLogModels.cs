// Models/Admin/ErrorLogModels.cs
// Centralized error log - admin pages /ErrorLog/Index, /ErrorLog/Details, /ErrorLog/Report.
// Table: APP_ERROR_LOG (script: App_Data/Sql/APP_ERROR_LOG.sql). Property names = Oracle column names (Dapper).
namespace AlphaCare.Models
{
    // filter of the list (all optional; travels in the URL like the other reports)
    public class ErrorLogFilter
    {
        public DateTime? From { get; set; }
        public DateTime? To { get; set; }
        public string Level { get; set; } = "";        // "" | Warning | Error | Critical
        public string Type { get; set; } = "";         // "" | Application | Database | API | Email
        public string Module { get; set; } = "";
        public string Status { get; set; } = "";       // "" | NEW | RESOLVED | IGNORED
        public string Handled { get; set; } = "";      // "" | N (unhandled only) | Y (handled only)
        public string? Text { get; set; }              // Error ID, or contained in message / exception / URL / error code
        public string? User { get; set; }              // staff id / user id (exact) or user name (contains)
    }

    public class ErrorLogRow
    {
        public long ID { get; set; }
        public string ERROR_ID { get; set; } = "";
        public DateTime LOG_TIME { get; set; }
        public string LOG_LEVEL { get; set; } = "";
        public string ERROR_TYPE { get; set; } = "";
        public string IS_HANDLED { get; set; } = "Y";
        public string? MODULE { get; set; }
        public string? CONTROLLER { get; set; }
        public string? ACTION { get; set; }
        public string? HTTP_METHOD { get; set; }
        public string? REQUEST_URL { get; set; }
        public string? STAFF_ID { get; set; }
        public string? USER_NAME { get; set; }
        public string? EXCEPTION_TYPE { get; set; }
        public string? ERROR_CODE { get; set; }
        public string MESSAGE { get; set; } = "";
        public string STATUS { get; set; } = "NEW";
    }

    public class ErrorLogDetail : ErrorLogRow
    {
        public string SOURCE { get; set; } = "";
        public string? USER_ID { get; set; }
        public string? CLIENT_IP { get; set; }
        public string? LOGGER { get; set; }
        public string? STACK_TRACE { get; set; }
        public string? TRACE_ID { get; set; }
        public string? MACHINE_NAME { get; set; }
        public string? APP_NAME { get; set; }
        public string? ENVIRONMENT { get; set; }
        public string? RESOLVED_BY { get; set; }
        public DateTime? RESOLVED_ON { get; set; }
        public string? REMARKS { get; set; }
    }

    public class ErrorLogListViewModel
    {
        public ErrorLogFilter Filter { get; set; } = new();
        public List<ErrorLogRow> Rows { get; set; } = new();
        public List<string> Modules { get; set; } = new();
        public bool Searched { get; set; }
        public int MaxRows { get; set; }
        public bool Truncated => Rows.Count >= MaxRows;
        public string? Message { get; set; }
        public bool CanTest { get; set; }                      // super admin: "Log a test error" button
        public int PendingFiles { get; set; }                  // fallback files waiting for the import (DB was down)
        public long Dropped { get; set; }                      // queue overflow since the app started
        public long Throttled { get; set; }                    // flood guard since the app started
    }

    // ---- date-wise report ----
    public class ErrorDayRow
    {
        public DateTime DAY { get; set; }
        public int TOTAL { get; set; }
        public int CRITICAL_COUNT { get; set; }
        public int ERROR_COUNT { get; set; }
        public int WARNING_COUNT { get; set; }
        public int DB_COUNT { get; set; }
        public int API_COUNT { get; set; }
        public int APP_COUNT { get; set; }
        public int UNHANDLED_COUNT { get; set; }
        public int OPEN_COUNT { get; set; }
        public int USERS_COUNT { get; set; }
    }

    public class ErrorModuleCount
    {
        public string MODULE { get; set; } = "";
        public int TOTAL { get; set; }
        public int OPEN_COUNT { get; set; }
    }

    public class ErrorTopRow
    {
        public string EXCEPTION_TYPE { get; set; } = "";
        public string MSG { get; set; } = "";
        public int TOTAL { get; set; }
        public DateTime LAST_TIME { get; set; }
        public string LAST_ERROR_ID { get; set; } = "";
    }

    public class ErrorReportViewModel
    {
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public List<ErrorDayRow> Days { get; set; } = new();
        public List<ErrorModuleCount> Modules { get; set; } = new();
        public List<ErrorTopRow> Top { get; set; } = new();
        public string? Message { get; set; }
        public bool Loaded { get; set; }
    }
}
