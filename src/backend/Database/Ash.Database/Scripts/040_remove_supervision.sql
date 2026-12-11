-- =====================================================================
-- Client change request of 11.12.2026: supervision ("Mbikëqyrja", task 053d, script 022) is removed — the Kryetar i
-- Zyrës Qendrore holds head rights on every case instead. The system was NOT live yet when supervision was removed:
-- only development and test databases ever had supervision rows, so no production data is affected.
-- * The table goes. Checked before writing this script (information_schema, 11.12.2026): no foreign key, view,
--   routine or trigger references supervisions; a foreign key added later would make DROP TABLE fail (MySQL refuses
--   to drop a referenced table), so this script cannot silently break one.
-- * The three permissions go: from every role first, then the permissions themselves.
-- * The SUPERVISION_ASSIGNED / SUPERVISION_ENDED notifications go, so no inbox shows a removed type or links to the
--   removed page.
-- * Case history is NOT touched: SUPERVISION_STARTED / SUPERVISION_ENDED events (none in the development database on
--   11.12.2026) stay, and the case page shows them with their Albanian label and no link.
-- =====================================================================
USE ash_core;

DROP TABLE supervisions;

DELETE rp
  FROM role_permissions rp
  JOIN permissions p ON p.id = rp.permission_id
 WHERE p.code IN ('supervision.manage', 'menu.supervision', 'case.view_supervised');

DELETE FROM permissions
 WHERE code IN ('supervision.manage', 'menu.supervision', 'case.view_supervised');

DELETE FROM notifications
 WHERE notification_type IN ('SUPERVISION_ASSIGNED', 'SUPERVISION_ENDED');
