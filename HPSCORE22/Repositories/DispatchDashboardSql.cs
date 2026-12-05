// Repositories/DispatchDashboardSql.cs
// The FROM + WHERE of the Dispatch dashboard cards that open a detail list. The SAME text is used for the COUNT on the card
// (DispatchDashboardProvider) and for the rows in the pop-up (DispatchRepository.GetDashboardDetails), so the number on a
// card is always the number of rows in its list. Rules = the old count queries of the dashboard (copies of the Dispatch lists).
// Binds: :StaffId1, :StaffId2 (the user) / :Approver / :GateFrom - no reserved words (ORA-01745).
namespace Admin360.Repositories
{
    public static class DispatchDashboardSql
    {
        private const string Active = " EXISTS (SELECT 1 FROM DP_TRANSITS DT WHERE DT.DISPATCHID = D.ID AND DT.ISACTIVE = 1) ";
        private const string ListFrom = @"
                  FROM DP_DISPATCH D
                 INNER JOIN EM_EMPLOYEE E ON E.USERID = D.CREATEDBY
                 INNER JOIN EM_EMPLOYEE SE ON SE.USERID = D.FROMUSER
                 INNER JOIN DP_ISSUETYPE IT ON IT.ID = D.ISSUETYPEID";

        /// <summary>My dispatches: created by me or sent from me, last 7 days (today included)</summary>
        public const string Mine = @"
                  FROM DP_DISPATCH D
                 INNER JOIN DP_ISSUETYPE IT ON IT.ID = D.ISSUETYPEID
                 WHERE NVL(D.ISOPEN, 0) = 0
                   AND NVL(D.GATEPASS, 0) >= 0
                   AND D.CREATEDATE >= TRUNC(SYSDATE) - 6
                   AND D.CREATEDATE <  TRUNC(SYSDATE) + 1
                   AND (D.CREATEDBY = :StaffId1 OR D.FROMUSER = :StaffId2)";

        /// <summary>My dispatches waiting for approval (STATUSID 1), last 7 days</summary>
        public const string WaitingMine = ListFrom + @"
                 WHERE D.STATUSID = 1 AND D.GATEPASS >= 0 AND (D.CREATEDBY = :StaffId1 OR D.FROMUSER = :StaffId2)
                   AND D.CREATEDATE >= TRUNC(SYSDATE) - 6";

        /// <summary>Dispatches waiting for MY approval (approver of the creator's location / department / company at this step), last 7 days</summary>
        public const string ForMyApproval = ListFrom + @"
                 WHERE NVL(D.ISOPEN, 0) = 0 AND" + Active + @"AND EXISTS (SELECT 1 FROM DP_APPROVER A
                          WHERE A.APPROVERID = :Approver
                            AND TRIM(A.APPROVERID) <> TRIM(D.CREATEDBY)
                            AND A.BUSINESSCENTERID = E.BUSINESSCENTERID
                            AND A.DEPARTMENTID = E.DEPARTMENTID
                            AND A.COMPANYID = E.COMPANYID
                            AND A.PRIORITY = D.STATUSID)
                   AND D.CREATEDATE >= TRUNC(SYSDATE) - 6";

        /// <summary>
        /// My dispatches with the gate pass still pending: approved (STATUSID 2), not gate passed, sent from an active location
        /// that is not a depot / sales office, created from GateFrom on. Same rule as the login "Dispatch Gate check pending" list
        /// (UserRepository.GetPendingGateCheckDispatches) - keep both the same.
        /// </summary>
        public const string GatePassPending = @"
                  FROM DP_DISPATCH D
                 INNER JOIN BS_BUSINESSCENTER SB ON SB.ID = D.SENDBUSINESSCENTERID
                 WHERE D.CREATEDATE < SYSDATE
                   AND D.STATUSID IN (2)
                   AND TRUNC(D.CREATEDATE) >= :GateFrom
                   AND D.GATEPASS = 0
                   AND SB.ISDEPOTORSALESOFFICE = 0
                   AND SB.LOCATIONSTATUS = 1
                   AND D.CREATEDBY = :StaffId1";

        /// <summary>
        /// Dispatches sent TO me that I still have to receive: same rule as the Receive page (DispatchRepository.GetMyReceiveList:
        /// MyReceiveRule + created from 01/08/2024) - keep both the same.
        /// </summary>
        public const string WaitingReceive = ListFrom + @"
                 WHERE NVL(D.ISOPEN, 0) = 0 AND" + Active + @"AND D.STATUSID IN (2, 4, 8) AND IT.ISPERSONAL = 0 AND D.TOUSER = :StaffId1
                   AND TRUNC(D.CREATEDATE) >= DATE '2024-08-01'";

        /// <summary>First day the gate check rule counts from (= UserRepository.GateCheckFromDate of the login page)</summary>
        public static readonly DateTime GateFrom = new DateTime(2026, 10, 5);

        /// <summary>The FROM + WHERE of a card ("mine" | "waiting" | "approval" | "gate" | "receive") and its bind values, null = unknown card</summary>
        public static (string Sql, object Args)? Of(string kind, string staffId) => (kind ?? "").ToLowerInvariant() switch
        {
            "mine" => (Mine, new { StaffId1 = staffId, StaffId2 = staffId }),
            "waiting" => (WaitingMine, new { StaffId1 = staffId, StaffId2 = staffId }),
            "approval" => (ForMyApproval, new { Approver = staffId }),
            "gate" => (GatePassPending, new { GateFrom, StaffId1 = staffId }),
            "receive" => (WaitingReceive, new { StaffId1 = staffId }),
            _ => null
        };
    }
}
