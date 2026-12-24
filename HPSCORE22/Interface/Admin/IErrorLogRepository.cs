// Interface/Admin/IErrorLogRepository.cs
// APP_ERROR_LOG reads for the admin pages (/ErrorLog). The WRITES are done by Services/ErrorLogging/ErrorLogWriter
// (background, own connection) so logging never depends on a request scope.
// The read methods throw - the controller shows a friendly message, like the other reports.
using AlphaCare.Models;

namespace AlphaCare.Interface
{
    public interface IErrorLogRepository
    {
        bool HasMenuPermission(string staffId, string url);            // same rule as the other admin pages + super admin
        bool IsSuperAdmin(string staffId);                              // UC_USERROLE.ROLEID = 1
        List<ErrorLogRow> Search(ErrorLogFilter f, int maxRows);
        List<string> Modules();
        ErrorLogDetail? Get(string errorId);                            // by Error ID (or numeric row ID)
        int SetStatus(IEnumerable<string> errorIds, string status, string? remarks, string byStaffId);
        ErrorReportViewModel Report(DateTime from, DateTime to);
    }
}
