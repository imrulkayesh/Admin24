// Models/DispatchDashboardModels.cs
// One row of a Dispatch dashboard card list (pop-up). Names / issue type / sender location are read with small
// sub-queries so the card's FROM + WHERE (DispatchDashboardSql) stays exactly the counted one.
namespace AlphaCare.Models
{
    public class DispatchDashboardRow
    {
        public long ID { get; set; }
        public string? TRANSACTIONID { get; set; }
        public DateTime? CREATEDATE { get; set; }
        public int STATUSID { get; set; }
        public int GATEPASS { get; set; }
        public string? ISSUETYPENAME { get; set; }
        public string? RECEIVERNAME { get; set; }
        public string? BUSINESSCENTER { get; set; }      // receiver location (text)
        public string? SENDERNAME { get; set; }
        public string? SENDERLOCATION { get; set; }
        public int DAYSOPEN { get; set; }                // days since the dispatch was created
    }
}
