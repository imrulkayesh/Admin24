-- =====================================================================================================
-- Admin 24/7 HOME dashboard - Notice Board, Upcoming Events, Documents (Admin Rules / Holiday / Dress Code)
-- =====================================================================================================
-- RUN THIS YOURSELF after review, BEFORE deploying the new code. DATABASE: ORACLE, schema YA.
-- Same style as the other YA tables: INTEGER ids from a sequence, ISACTIVE = soft delete, audit columns.
-- ISPUBLISHED: 0 = draft (only managers see it), 1 = shown on the home page.
-- =====================================================================================================

-- 1. NOTICE BOARD --------------------------------------------------------------------------------------
CREATE TABLE YA.HM_NOTICE
(
  ID           INTEGER          NOT NULL,
  TITLE        NVARCHAR2(200)   NOT NULL,
  BODY         NVARCHAR2(2000),
  PRIORITY     VARCHAR2(10)     DEFAULT 'Medium' NOT NULL,      -- High | Medium | Low
  DEPARTMENT   NVARCHAR2(100),                                   -- shown on the card (e.g. HR, Admin)
  NOTICEDATE   DATE             DEFAULT TRUNC(SYSDATE) NOT NULL,
  EXPIRYDATE   DATE,                                             -- hidden from the home page after this day (empty = never)
  ISPUBLISHED  NUMBER(1)        DEFAULT 0 NOT NULL,
  ISACTIVE     NUMBER(1)        DEFAULT 1 NOT NULL,
  CREATEDBY    NVARCHAR2(50),
  CREATEDATE   DATE             DEFAULT SYSDATE NOT NULL,
  UPDATEDBY    NVARCHAR2(50),
  UPDATEDATE   DATE,
  CONSTRAINT HM_NOTICE_PK PRIMARY KEY (ID),
  CONSTRAINT HM_NOTICE_PRI_CK CHECK (PRIORITY IN ('High', 'Medium', 'Low')),
  CONSTRAINT HM_NOTICE_PUB_CK CHECK (ISPUBLISHED IN (0, 1)),
  CONSTRAINT HM_NOTICE_ACT_CK CHECK (ISACTIVE IN (0, 1))
);
CREATE SEQUENCE YA.SQ_HM_NOTICE START WITH 1 INCREMENT BY 1 NOCACHE NOCYCLE;
CREATE INDEX YA.HM_NOTICE_IX1 ON YA.HM_NOTICE (ISACTIVE, ISPUBLISHED, NOTICEDATE);

-- 2. UPCOMING EVENTS ------------------------------------------------------------------------------------
CREATE TABLE YA.HM_EVENT
(
  ID           INTEGER          NOT NULL,
  TITLE        NVARCHAR2(200)   NOT NULL,
  DESCRIPTION  NVARCHAR2(2000),
  EVENTDATE    DATE             NOT NULL,                        -- date AND start time
  LOCATION     NVARCHAR2(200),
  ATTENDEES    INTEGER,
  COLOR        VARCHAR2(7)      DEFAULT '#4f46e5',               -- #rrggbb dot colour on the time line
  ISPUBLISHED  NUMBER(1)        DEFAULT 0 NOT NULL,
  ISACTIVE     NUMBER(1)        DEFAULT 1 NOT NULL,
  CREATEDBY    NVARCHAR2(50),
  CREATEDATE   DATE             DEFAULT SYSDATE NOT NULL,
  UPDATEDBY    NVARCHAR2(50),
  UPDATEDATE   DATE,
  CONSTRAINT HM_EVENT_PK PRIMARY KEY (ID),
  CONSTRAINT HM_EVENT_PUB_CK CHECK (ISPUBLISHED IN (0, 1)),
  CONSTRAINT HM_EVENT_ACT_CK CHECK (ISACTIVE IN (0, 1))
);
CREATE SEQUENCE YA.SQ_HM_EVENT START WITH 1 INCREMENT BY 1 NOCACHE NOCYCLE;
CREATE INDEX YA.HM_EVENT_IX1 ON YA.HM_EVENT (ISACTIVE, ISPUBLISHED, EVENTDATE);

-- 3. DOCUMENTS (Admin Rules / Holiday / Dress Code / Software Manual) -----------------------------------------------------
--    the FILE is stored in the folder "Home:DocumentFolder" (default <app>/App_Data/Uploads/Documents)
CREATE TABLE YA.HM_DOCUMENT
(
  ID           INTEGER          NOT NULL,
  CATEGORY     VARCHAR2(20)     NOT NULL,                        -- ADMINRULES | HOLIDAY | DRESSCODE | SOFTWAREMANUAL
  TITLE        NVARCHAR2(200)   NOT NULL,
  FILENAME     VARCHAR2(200)    NOT NULL,                        -- stored file name
  ORIGINALNAME NVARCHAR2(200),
  CONTENTTYPE  VARCHAR2(100),
  FILESIZE     NUMBER,
  ISPUBLISHED  NUMBER(1)        DEFAULT 0 NOT NULL,
  ISACTIVE     NUMBER(1)        DEFAULT 1 NOT NULL,
  CREATEDBY    NVARCHAR2(50),
  CREATEDATE   DATE             DEFAULT SYSDATE NOT NULL,
  UPDATEDBY    NVARCHAR2(50),
  UPDATEDATE   DATE,
  CONSTRAINT HM_DOCUMENT_PK PRIMARY KEY (ID),
  CONSTRAINT HM_DOCUMENT_CAT_CK CHECK (CATEGORY IN ('ADMINRULES', 'HOLIDAY', 'DRESSCODE', 'SOFTWAREMANUAL')),
  CONSTRAINT HM_DOCUMENT_PUB_CK CHECK (ISPUBLISHED IN (0, 1)),
  CONSTRAINT HM_DOCUMENT_ACT_CK CHECK (ISACTIVE IN (0, 1))
);
CREATE SEQUENCE YA.SQ_HM_DOCUMENT START WITH 1 INCREMENT BY 1 NOCACHE NOCYCLE;
CREATE INDEX YA.HM_DOCUMENT_IX1 ON YA.HM_DOCUMENT (CATEGORY, ISACTIVE, ISPUBLISHED);

-- 4. who may manage (Create / Edit / Delete / Publish): one menu row, given to the admin roles.
--    Super admin (ROLEID 1) can always manage. Template - fill <module>, <parent>, <role id> and remove "-- ":
-- INSERT INTO UC_TASKMANAGER_COPY (ID, TEXTENG, TEXTBAN, URL, PARENTID, ORDERCOLUMN, ICON, MODULEID, ISACTIVE)
-- SELECT NVL(MAX(ID),0)+1, 'Home Dashboard Setup', 'Home Dashboard Setup', 'HomeDashboard/Manage', <parent>, 90, 'fa-bullhorn', <module>, 1 FROM UC_TASKMANAGER_COPY;
-- INSERT INTO UC_TASKPERMISSION_COPY (TASKID, ROLEID) VALUES (<task id>, <role id>);

-- 5. if the application connects with another user than YA (replace <APPUSER>):
-- GRANT SELECT, INSERT, UPDATE ON YA.HM_NOTICE TO <APPUSER>;   GRANT SELECT ON YA.SQ_HM_NOTICE TO <APPUSER>;
-- GRANT SELECT, INSERT, UPDATE ON YA.HM_EVENT TO <APPUSER>;    GRANT SELECT ON YA.SQ_HM_EVENT TO <APPUSER>;
-- GRANT SELECT, INSERT, UPDATE ON YA.HM_DOCUMENT TO <APPUSER>; GRANT SELECT ON YA.SQ_HM_DOCUMENT TO <APPUSER>;

-- ROLLBACK:
-- DROP TABLE YA.HM_NOTICE; DROP TABLE YA.HM_EVENT; DROP TABLE YA.HM_DOCUMENT;
-- DROP SEQUENCE YA.SQ_HM_NOTICE; DROP SEQUENCE YA.SQ_HM_EVENT; DROP SEQUENCE YA.SQ_HM_DOCUMENT;
