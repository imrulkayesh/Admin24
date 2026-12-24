// Models/Admin/UserLockReportModels.cs
// User lock monitoring reports (read-only):
//   /UserLock/Report          - User Lock Count Report (one row per user)
//   /UserLock/LocationReport  - Location-wise User Lock Report (one row per location, drill-down to the users)
// Source: UC_USERS (LOCKCOUNT, LASTLOCKDATE, ISACTIVE, INACTIVETYPE) + EM_EMPLOYEE (E.USERID = U.ID) +
//         BS_BUSINESSCENTER (the "Location" of the app). Property names = SQL column aliases (Dapper).
// Business rules: ISACTIVE = 0 -> account locked; INACTIVETYPE = 'Dispatch' -> locked for pending Dispatch Gate Check.
namespace AlphaCare.Models
{
    public static class UserLockStatus
    {
        public const string LockedOrEver = "ANY";       // locked now, or locked at least once (LOCKCOUNT > 0) - default
        public const string Locked = "LOCKED";          // ISACTIVE = 0
        public const string Gate = "GATE";              // ISACTIVE = 0 AND INACTIVETYPE = 'Dispatch'
        public const string Other = "OTHER";            // ISACTIVE = 0, any other / no INACTIVETYPE
        public const string Active = "ACTIVE";          // ISACTIVE <> 0
        public const string High = "HIGH";              // LOCKCOUNT >= the "high" threshold
        public const string All = "ALL";

        public static readonly string[] Values = { LockedOrEver, Locked, Gate, Other, Active, High, All };
    }

    public class UserLockFilter
    {
        public DateTime? From { get; set; }              // on LASTLOCKDATE (optional)
        public DateTime? To { get; set; }
        public string? User { get; set; }                // user id / login name / employee name (contains)
        public string Status { get; set; } = UserLockStatus.LockedOrEver;
        public int CenterId { get; set; }                // 0 = all locations, -1 = users without a location
        public int High { get; set; } = 3;               // lock count from which a user is "high"
    }

    public class UserLockRow
    {
        public string USER_ID { get; set; } = "";        // UC_USERS.ID
        public string? USERNAME { get; set; }            // UC_USERS.USERNAME (login)
        public string? EMPLOYEENAME { get; set; }
        public int? CENTERID { get; set; }
        public string? CENTERCODE { get; set; }
        public string? CENTERNAME { get; set; }
        public string? DEPARTMENT { get; set; }
        public string? DESIGNATION { get; set; }
        public int LOCKCOUNT { get; set; }
        public DateTime? LASTLOCKDATE { get; set; }
        public int ISACTIVE { get; set; }
        public string? INACTIVETYPE { get; set; }
        public int PENDING_GATE { get; set; }           // dispatches still waiting for the gate check (same rule as the login)

        public bool IsLocked => ISACTIVE == 0;
        public bool IsGateLock => ISACTIVE == 0 && INACTIVETYPE == "Dispatch";
        public string AccountStatus => ISACTIVE != 0 ? "Active" : IsGateLock ? "Locked - Dispatch Gate Check" : "Locked";
    }

    public class UserLockReportViewModel
    {
        public UserLockFilter Filter { get; set; } = new();
        public List<UserLockRow> Rows { get; set; } = new();
        public List<SetupOption> Locations { get; set; } = new();
        public int MaxRows { get; set; }
        public bool Truncated => Rows.Count >= MaxRows;
        public bool Searched { get; set; }
        public string? Message { get; set; }
        public string? LocationName { get; set; }        // title of a drill-down
    }

    public class LocationLockRow
    {
        public int? CENTERID { get; set; }               // null = users without a location
        public string? CENTERCODE { get; set; }
        public string? CENTERNAME { get; set; }
        public int TOTAL_USERS { get; set; }
        public int ACTIVE_USERS { get; set; }
        public int LOCKED_USERS { get; set; }            // ISACTIVE = 0 (in the date range when one is given)
        public int GATE_USERS { get; set; }              // ... AND INACTIVETYPE = 'Dispatch'
        public int OTHER_LOCKED { get; set; }
        public int EVER_LOCKED { get; set; }             // LOCKCOUNT > 0
        public int HIGH_USERS { get; set; }              // LOCKCOUNT >= threshold
        public int TOTAL_LOCKS { get; set; }             // SUM(LOCKCOUNT)
        public DateTime? LAST_LOCK { get; set; }
    }

    public class LocationLockViewModel
    {
        public DateTime? From { get; set; }
        public DateTime? To { get; set; }
        public int CenterId { get; set; }
        public bool OnlyWithLocks { get; set; } = true;
        public int High { get; set; } = 3;
        public List<LocationLockRow> Rows { get; set; } = new();
        public List<SetupOption> Locations { get; set; } = new();
        public bool Searched { get; set; }
        public string? Message { get; set; }
    }
}
