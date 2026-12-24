-- =====================================================================================================
-- User lock reports (/UserLock/Report, /UserLock/LocationReport) - checks + menu
-- =====================================================================================================
-- RUN THIS YOURSELF after review. No table change is needed: the reports only READ
-- UC_USERS (ISACTIVE, INACTIVETYPE, LOCKCOUNT, LASTLOCKDATE), EM_EMPLOYEE, BS_BUSINESSCENTER, BS_DEPARTMENT,
-- BS_DESIGNATION and DP_DISPATCH. Login and locking logic are not touched.
--
-- User -> location (as in the code):
--   EM_EMPLOYEE.USERID -> UC_USERS.USERNAME (the FK of EM_EMPLOYEE; newest employee row when several), else
--   EM_EMPLOYEE.STAFFID = UC_USERS.ID;  EM_EMPLOYEE.BUSINESSCENTERID -> BS_BUSINESSCENTER (the app's "Location").
-- Rules: ISACTIVE = 0 = locked; INACTIVETYPE = 'Dispatch' = locked for a pending Dispatch Gate Check.
-- =====================================================================================================

-- =====================================================================================================
-- SECTION 1 - CHECK THE REAL DATA FIRST (read-only)
-- =====================================================================================================

-- 1a. lock overview (what the tiles should show for "All users")
SELECT COUNT(*)                                                                  AS TOTAL_USERS,
       SUM(CASE WHEN ISACTIVE = 0 THEN 1 ELSE 0 END)                             AS LOCKED,
       SUM(CASE WHEN ISACTIVE = 0 AND INACTIVETYPE = 'Dispatch' THEN 1 ELSE 0 END) AS GATE_CHECK_LOCKED,
       SUM(CASE WHEN NVL(LOCKCOUNT, 0) > 0 THEN 1 ELSE 0 END)                    AS EVER_LOCKED,
       MAX(LOCKCOUNT)                                                            AS MAX_LOCKCOUNT,
       MAX(LASTLOCKDATE)                                                         AS LAST_LOCK
  FROM UC_USERS;

-- 1b. which INACTIVETYPE values exist (the report treats exactly 'Dispatch' as the gate-check lock)
SELECT INACTIVETYPE, ISACTIVE, COUNT(*) AS USERS
  FROM UC_USERS
 GROUP BY INACTIVETYPE, ISACTIVE
 ORDER BY ISACTIVE, INACTIVETYPE;

-- 1c. how users match an employee row (by FK USERID = USERNAME / only by STAFFID = ID / none -> "No location")
SELECT SUM(CASE WHEN EXISTS (SELECT 1 FROM EM_EMPLOYEE E WHERE E.USERID = U.USERNAME) THEN 1 ELSE 0 END) AS BY_USERID,
       SUM(CASE WHEN NOT EXISTS (SELECT 1 FROM EM_EMPLOYEE E WHERE E.USERID = U.USERNAME)
                 AND EXISTS (SELECT 1 FROM EM_EMPLOYEE E WHERE E.STAFFID = U.ID) THEN 1 ELSE 0 END)     AS BY_STAFFID_ONLY,
       SUM(CASE WHEN NOT EXISTS (SELECT 1 FROM EM_EMPLOYEE E WHERE E.USERID = U.USERNAME)
                 AND NOT EXISTS (SELECT 1 FROM EM_EMPLOYEE E WHERE E.STAFFID = U.ID) THEN 1 ELSE 0 END) AS NO_EMPLOYEE
  FROM UC_USERS U;

-- 1d. users that have more than one employee row by USERID (the report takes the newest = highest EM_EMPLOYEE.ID)
SELECT E.USERID, COUNT(*) AS ROWS_
  FROM EM_EMPLOYEE E
 WHERE E.USERID IS NOT NULL
 GROUP BY E.USERID
HAVING COUNT(*) > 1
 ORDER BY ROWS_ DESC;

-- 1e. Location-wise - the same numbers as /UserLock/LocationReport without a date filter
WITH EMP_U AS (
    SELECT E.USERID, E.BUSINESSCENTERID,
           ROW_NUMBER() OVER (PARTITION BY E.USERID ORDER BY E.ID DESC NULLS LAST, E.STAFFID DESC) AS RN
      FROM EM_EMPLOYEE E WHERE E.USERID IS NOT NULL),
USR AS (
    SELECT NVL(U.ISACTIVE, 1) AS ISACTIVE, U.INACTIVETYPE, NVL(U.LOCKCOUNT, 0) AS LOCKCOUNT, U.LASTLOCKDATE,
           CASE WHEN E1.USERID IS NOT NULL THEN E1.BUSINESSCENTERID ELSE E2.BUSINESSCENTERID END AS CENTERID
      FROM UC_USERS U
      LEFT JOIN EMP_U E1 ON E1.USERID = U.USERNAME AND E1.RN = 1
      LEFT JOIN EM_EMPLOYEE E2 ON E2.STAFFID = U.ID)
SELECT NVL(B.CENTERNAME, '(No location)') AS LOCATION, COUNT(*) AS TOTAL_USERS,
       SUM(CASE WHEN X.ISACTIVE = 0 THEN 1 ELSE 0 END) AS LOCKED_USERS,
       SUM(CASE WHEN X.ISACTIVE = 0 AND X.INACTIVETYPE = 'Dispatch' THEN 1 ELSE 0 END) AS GATE_CHECK_PENDING_USERS,
       SUM(X.LOCKCOUNT) AS TOTAL_LOCKS, MAX(X.LASTLOCKDATE) AS LAST_LOCK
  FROM USR X
  LEFT JOIN BS_BUSINESSCENTER B ON B.ID = X.CENTERID
 GROUP BY B.CENTERNAME
HAVING SUM(CASE WHEN X.ISACTIVE = 0 THEN 1 ELSE 0 END) > 0
 ORDER BY LOCKED_USERS DESC;

-- 1f. the 20 users with the most locks
SELECT * FROM (
    SELECT U.ID, U.USERNAME, NVL(U.LOCKCOUNT, 0) AS LOCKCOUNT, U.LASTLOCKDATE, U.ISACTIVE, U.INACTIVETYPE
      FROM UC_USERS U
     ORDER BY NVL(U.LOCKCOUNT, 0) DESC, U.LASTLOCKDATE DESC NULLS LAST)
 WHERE ROWNUM <= 20;

-- =====================================================================================================
-- SECTION 2 - MENU ROWS (TEMPLATE - copy PARENTID / MODULEID / ORDERCOLUMN from an existing Admin report row,
--             e.g. 'UserActivity/Report'). Grant to admin roles only. A super admin (ROLEID = 1) sees both anyway.
-- =====================================================================================================
-- INSERT INTO UC_TASKMANAGER_COPY (ID, TEXTENG, TEXTBAN, URL, PARENTID, ORDERCOLUMN, ICON, MODULEID, ISACTIVE)
-- SELECT NVL(MAX(ID),0)+1, 'User Lock Report', 'User Lock Report', 'UserLock/Report', <parent>, <order>, 'fa-user-lock', <module id>, 1 FROM UC_TASKMANAGER_COPY;
--
-- INSERT INTO UC_TASKMANAGER_COPY (ID, TEXTENG, TEXTBAN, URL, PARENTID, ORDERCOLUMN, ICON, MODULEID, ISACTIVE)
-- SELECT NVL(MAX(ID),0)+1, 'Location-wise Lock Report', 'Location-wise Lock Report', 'UserLock/LocationReport', <parent>, <order>, 'fa-location-dot', <module id>, 1 FROM UC_TASKMANAGER_COPY;
--
-- INSERT INTO UC_TASKPERMISSION_COPY (TASKID, ROLEID) VALUES (<task id above>, <admin role id>);
-- COMMIT;
