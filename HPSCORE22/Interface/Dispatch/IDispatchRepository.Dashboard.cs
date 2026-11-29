// Interface/Dispatch/IDispatchRepository.Dashboard.cs
// Rows behind the clickable Dispatch dashboard cards (same rules as their counts - DispatchDashboardSql).
using AlphaCare.Models;

namespace AlphaCare.Interface
{
    public partial interface IDispatchRepository
    {
        /// <summary>kind = mine | waiting | approval | gate. Newest first, at most maxRows. null = unknown kind</summary>
        List<DispatchDashboardRow>? GetDashboardDetails(string kind, string staffId, int maxRows);
    }
}
