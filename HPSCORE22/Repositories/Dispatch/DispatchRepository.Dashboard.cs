// Repositories/Dispatch/DispatchRepository.Dashboard.cs
// Rows behind the clickable Dispatch dashboard cards. FROM + WHERE = DispatchDashboardSql (the counted text);
// display values come from sub-queries, so they never change which rows are returned.
using AlphaCare.Models;
using Dapper;

namespace Admin360.Repositories
{
    public partial class DispatchRepository
    {
        public List<DispatchDashboardRow>? GetDashboardDetails(string kind, string staffId, int maxRows)
        {
            var q = DispatchDashboardSql.Of(kind, staffId);
            if (q == null) return null;

            string sql = $@"
                SELECT * FROM (
                    SELECT D.ID, D.TRANSACTIONID, D.CREATEDATE, NVL(D.STATUSID, 0) STATUSID, NVL(D.GATEPASS, 0) GATEPASS,
                           (SELECT X.ISSUETYPENAME FROM DP_ISSUETYPE X WHERE X.ID = D.ISSUETYPEID) ISSUETYPENAME,
                           D.RECEIVERNAME, D.BUSINESSCENTER,
                           (SELECT X.EMPLOYEENAME FROM EM_EMPLOYEE X WHERE X.STAFFID = D.FROMUSER AND ROWNUM = 1) SENDERNAME,
                           (SELECT X.CENTERNAME FROM BS_BUSINESSCENTER X WHERE X.ID = D.SENDBUSINESSCENTERID) SENDERLOCATION,
                           TRUNC(SYSDATE) - TRUNC(D.CREATEDATE) DAYSOPEN
                    {q.Value.Sql}
                     ORDER BY D.CREATEDATE DESC)
                 WHERE ROWNUM <= {Math.Clamp(maxRows, 1, 2000)}";
            using var conn = _databaseService.GetConnection();
            return conn.Query<DispatchDashboardRow>(sql, q.Value.Args).ToList();
        }
    }
}
