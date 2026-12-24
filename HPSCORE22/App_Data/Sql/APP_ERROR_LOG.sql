-- =====================================================================================================
-- APP_ERROR_LOG - centralized error log of Admin24/7
-- =====================================================================================================
-- RUN THIS YOURSELF after review. Claude Code does not execute DDL/DML (CLAUDE_CODE_SECURITY_AUDIT.md).
--
-- Why a database table (not only files): the admin page needs search, filters and date-wise reports
-- across all servers / app pools, which a table gives directly. The app connects to ORACLE
-- (ConnectionStrings "hps"), so the table lives there - not in SQL Server.
-- Files are kept as the safety net: when this table cannot be written (database down, table missing)
-- the entries go to App_Data/ErrorLogs/error-log-yyyyMMdd.jsonl and are imported into the table
-- automatically once the database is reachable again.
--
-- What is NEVER stored: request body / form fields, headers, cookies, passwords, tokens, keys.
-- Messages and stack traces are redacted before they are stored (passwords, tokens, keys,
-- connection-string secrets, e-mail addresses, mobile / card numbers) - see Services/ErrorLogging.
-- =====================================================================================================

-- =====================================================================================================
-- SECTION 1 - TABLE (Oracle, schema of ConnectionStrings:hps)
-- =====================================================================================================
CREATE TABLE APP_ERROR_LOG
(
    ID              NUMBER(18)                          NOT NULL,
    ERROR_ID        VARCHAR2(30 CHAR)                   NOT NULL,   -- shown to the user, e.g. E261207-K7Q2MX
    LOG_TIME        TIMESTAMP(3) DEFAULT SYSTIMESTAMP   NOT NULL,   -- server time of the error
    LOG_LEVEL       VARCHAR2(12 CHAR)                   NOT NULL,   -- Error / Critical / Warning
    ERROR_TYPE      VARCHAR2(20 CHAR)                   NOT NULL,   -- Application / Database / API
    SOURCE          VARCHAR2(20 CHAR)                   NOT NULL,   -- Request / Background
    IS_HANDLED      CHAR(1 CHAR)  DEFAULT 'Y'           NOT NULL,   -- N = unhandled exception (the user saw the error page)
    MODULE          VARCHAR2(50 CHAR),                              -- Dispatch, Meeting, Service, User Management ...
    CONTROLLER      VARCHAR2(100 CHAR),
    ACTION          VARCHAR2(100 CHAR),
    HTTP_METHOD     VARCHAR2(10 CHAR),
    REQUEST_URL     VARCHAR2(1000 CHAR),                            -- path + query, secret query values masked
    STAFF_ID        VARCHAR2(50 CHAR),                              -- session STAFFID
    USER_ID         VARCHAR2(50 CHAR),                              -- session USERID
    USER_NAME       VARCHAR2(100 CHAR),                             -- session USERNAME
    CLIENT_IP       VARCHAR2(50 CHAR),
    LOGGER          VARCHAR2(200 CHAR),                             -- the class that logged it
    EXCEPTION_TYPE  VARCHAR2(200 CHAR),
    ERROR_CODE      VARCHAR2(30 CHAR),                              -- ORA-xxxxx / HTTP status of an API call
    MESSAGE         VARCHAR2(1000 CHAR)                 NOT NULL,   -- short text (full text in STACK_TRACE)
    STACK_TRACE     CLOB,                                           -- full exception incl. inner exceptions (redacted)
    TRACE_ID        VARCHAR2(100 CHAR),                             -- ASP.NET request id
    MACHINE_NAME    VARCHAR2(100 CHAR),
    APP_NAME        VARCHAR2(50 CHAR),
    ENVIRONMENT     VARCHAR2(30 CHAR),
    STATUS          VARCHAR2(10 CHAR) DEFAULT 'NEW'     NOT NULL,   -- NEW / RESOLVED / IGNORED
    RESOLVED_BY     VARCHAR2(50 CHAR),
    RESOLVED_ON     DATE,
    REMARKS         VARCHAR2(500 CHAR),
    CONSTRAINT PK_APP_ERROR_LOG       PRIMARY KEY (ID),
    CONSTRAINT UQ_APP_ERROR_LOG_EID   UNIQUE (ERROR_ID),
    CONSTRAINT CK_APP_ERROR_STATUS    CHECK (STATUS IN ('NEW','RESOLVED','IGNORED')),
    CONSTRAINT CK_APP_ERROR_HANDLED   CHECK (IS_HANDLED IN ('Y','N'))
);

CREATE SEQUENCE SEQ_APP_ERROR_LOG START WITH 1 INCREMENT BY 1 CACHE 20;

-- search / report filters
CREATE INDEX IX_AEL_LOGTIME ON APP_ERROR_LOG (LOG_TIME);
CREATE INDEX IX_AEL_MODULE  ON APP_ERROR_LOG (MODULE, LOG_TIME);
CREATE INDEX IX_AEL_STATUS  ON APP_ERROR_LOG (STATUS, LOG_TIME);
CREATE INDEX IX_AEL_STAFF   ON APP_ERROR_LOG (STAFF_ID);

COMMENT ON TABLE APP_ERROR_LOG IS 'Admin24/7 - centralized error log (written by Services/ErrorLogging, read by /ErrorLog)';

-- =====================================================================================================
-- SECTION 2 - MENU ROWS (admin pages; permission-checked server side like every other page)
-- =====================================================================================================
-- URLs checked by the code:  'ErrorLog/Index'  (list + details + resolve)   'ErrorLog/Report' (date-wise report)
-- A super admin (UC_USERROLE.ROLEID = 1) can open both pages even without these rows.
-- Grant them ONLY to admin roles - the pages show technical details (stack traces, URLs, user ids).
--
-- TEMPLATE ONLY - copy the pattern of an existing UC_TASKMANAGER_COPY row of your Admin / User Management
-- module for PARENTID / MODULEID / ORDERCOLUMN:
--
-- INSERT INTO UC_TASKMANAGER_COPY (ID, TEXTENG, TEXTBAN, URL, PARENTID, ORDERCOLUMN, ICON, MODULEID, ISACTIVE)
-- SELECT NVL(MAX(ID),0)+1, 'Error Log', 'Error Log', 'ErrorLog/Index', <parent>, <order>, 'fa-bug', <module id>, 1 FROM UC_TASKMANAGER_COPY;
--
-- INSERT INTO UC_TASKMANAGER_COPY (ID, TEXTENG, TEXTBAN, URL, PARENTID, ORDERCOLUMN, ICON, MODULEID, ISACTIVE)
-- SELECT NVL(MAX(ID),0)+1, 'Error Report', 'Error Report', 'ErrorLog/Report', <parent>, <order>, 'fa-chart-column', <module id>, 1 FROM UC_TASKMANAGER_COPY;
--
-- INSERT INTO UC_TASKPERMISSION_COPY (TASKID, ROLEID) VALUES (<task id above>, <admin role id>);   -- admin roles only

-- =====================================================================================================
-- SECTION 3 - HOUSEKEEPING (optional, run when you decide - nothing is deleted automatically unless
--             "ErrorLog:RetentionDays" is set in appsettings)
-- =====================================================================================================
-- DELETE FROM APP_ERROR_LOG WHERE LOG_TIME < SYSTIMESTAMP - INTERVAL '180' DAY;
-- COMMIT;

-- =====================================================================================================
-- SECTION 4 - CHECK
-- =====================================================================================================
-- SELECT ERROR_ID, LOG_TIME, LOG_LEVEL, ERROR_TYPE, MODULE, CONTROLLER, ACTION, STAFF_ID, MESSAGE
--   FROM APP_ERROR_LOG ORDER BY ID DESC FETCH FIRST 20 ROWS ONLY;
