// Interface/Admin/IUserLockReportRepository.cs
// Read-only queries of the user lock reports (/UserLock). Nothing here writes UC_USERS - the login / locking
// logic is untouched. Methods throw; the controller shows a friendly message like the other reports.
using AlphaCare.Models;

namespace AlphaCare.Interface
{
    public interface IUserLockReportRepository
    {
        bool HasMenuPermission(string staffId, string url);          // same rule as the other admin reports (+ super admin)
        List<SetupOption> Locations();                                 // BS_BUSINESSCENTER
        List<UserLockRow> Users(UserLockFilter f, int maxRows);
        List<LocationLockRow> ByLocation(DateTime? from, DateTime? to, int centerId, int high, bool onlyWithLocks);
    }
}
