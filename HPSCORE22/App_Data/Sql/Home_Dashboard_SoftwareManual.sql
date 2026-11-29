-- =====================================================================================================
-- Home dashboard - add the "Software Manual" document section
-- =====================================================================================================
-- RUN THIS YOURSELF, only if Home_Dashboard.sql was already run BEFORE this change (ORACLE, schema YA).
-- (A new install with the updated Home_Dashboard.sql does not need it.)
-- The check constraint of HM_DOCUMENT.CATEGORY gets the new value SOFTWAREMANUAL. No data is changed.
-- =====================================================================================================
ALTER TABLE YA.HM_DOCUMENT DROP CONSTRAINT HM_DOCUMENT_CAT_CK;
ALTER TABLE YA.HM_DOCUMENT ADD CONSTRAINT HM_DOCUMENT_CAT_CK
      CHECK (CATEGORY IN ('ADMINRULES', 'HOLIDAY', 'DRESSCODE', 'SOFTWAREMANUAL')) ENABLE VALIDATE;

-- check (expect the four values in SEARCH_CONDITION)
SELECT CONSTRAINT_NAME, SEARCH_CONDITION FROM USER_CONSTRAINTS WHERE CONSTRAINT_NAME = 'HM_DOCUMENT_CAT_CK';

-- ROLLBACK (only when no SOFTWAREMANUAL document exists):
-- ALTER TABLE YA.HM_DOCUMENT DROP CONSTRAINT HM_DOCUMENT_CAT_CK;
-- ALTER TABLE YA.HM_DOCUMENT ADD CONSTRAINT HM_DOCUMENT_CAT_CK CHECK (CATEGORY IN ('ADMINRULES', 'HOLIDAY', 'DRESSCODE')) ENABLE VALIDATE;
