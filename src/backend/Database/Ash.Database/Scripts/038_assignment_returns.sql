-- =====================================================================
-- Client feedback of 26.11.2026 (item 1): every assignment can be undone by the one who made it (REVOKED) or given
-- back by the one who got it (RETURNED), always with a reason (1–500 characters):
--   a) the office Kryetar returns a REGISTERED case to the Protokoll ("Ktheje te Protokolli", e.g. the wrong office);
--      the Protokoll then corrects the office ("Ndrysho zyrën");
--   b) / c) the primary / the secondary lawyer: the Kryetar "Anulo caktimin", the lawyer "Ktheje çështjen";
--   d) the legal assistant: the primary removes (REVOKED), the assistant "Ktheje çështjen" (RETURNED);
--   e) the delegation: the primary cancels (REVOKED), the delegated institution "Ktheje delegimin" (RETURNED).
-- * case_assignments: the end reasons REVOKED and RETURNED, and end_note (the reason text). The old reasons stay.
--   Statistics keep counting by assignment periods: a returned assignment ends at the return time (ended_at).
-- * case_institutions: end_reason / end_note for an ended DELEGATED link (NULL for the links ended before).
-- * cases: the return to the Protokoll (a), cleared when the office is corrected.
-- =====================================================================
USE ash_core;

ALTER TABLE case_assignments
  DROP CHECK ck_ca_reason,
  MODIFY end_reason VARCHAR(20) NULL COMMENT 'TRANSFERRED | REMOVED | CASE_CLOSED | REVOKED | RETURNED',
  ADD COLUMN end_note VARCHAR(500) NULL COMMENT 'the reason given for REVOKED / RETURNED' AFTER end_reason,
  ADD CONSTRAINT ck_ca_reason CHECK (end_reason IS NULL OR end_reason IN ('TRANSFERRED','REMOVED','CASE_CLOSED','REVOKED','RETURNED'));

ALTER TABLE case_institutions
  ADD COLUMN end_reason VARCHAR(20) NULL COMMENT 'REVOKED (cancelled by the lawyer) | RETURNED (given back by the institution)' AFTER ended_by,
  ADD COLUMN end_note VARCHAR(500) NULL COMMENT 'the reason given' AFTER end_reason,
  ADD CONSTRAINT ck_ci_reason CHECK (end_reason IS NULL OR end_reason IN ('REVOKED','RETURNED'));

ALTER TABLE cases
  ADD COLUMN returned_to_registry_at DATETIME(3) NULL COMMENT 'the office Kryetar returned the case to the Protokoll' AFTER registered_by,
  ADD COLUMN returned_to_registry_by INT UNSIGNED NULL AFTER returned_to_registry_at,
  ADD COLUMN return_note VARCHAR(500) NULL COMMENT 'the Kryetar''s reason' AFTER returned_to_registry_by,
  ADD CONSTRAINT fk_cases_returned_by FOREIGN KEY (returned_to_registry_by) REFERENCES users (id),
  ADD CONSTRAINT ck_cases_returned CHECK ((returned_to_registry_at IS NULL) = (returned_to_registry_by IS NULL));
