-- =====================================================================
-- Client change request of 10.12.2026: "Protokoll Qendror" + "Protokoll Vendor".
-- * PROTOCOL keeps its code; its display name becomes "Protokoll Qendror". Existing users are not changed.
-- * LOCAL_PROTOCOL "Protokoll Vendor": sees what the Protokoll Qendror sees (the same permissions), but registers and
--   continues cases ONLY for the own office (users.office_id, a LOCAL office): case.register_own_office_only, a
--   restriction that wins over every other role the user holds.
-- * case.reroute_office (PROTOCOL only): re-route a case the office Kryetar returned ("Ktheje te Protokolli").
-- The rules "at most one of PROTOCOL / LOCAL_PROTOCOL" and "LOCAL_PROTOCOL only in a LOCAL office" live in the user
-- administration (UserAdminSupport), enforced on create, update, grant and the users import.
-- =====================================================================
USE ash_core;

UPDATE roles
   SET name = 'Protokoll Qendror',
       description = 'Regjistron fletëthirrjen për çdo zyrë, krijon çështjen, regjistron palët; ridrejton çështjet e kthyera'
 WHERE code = 'PROTOCOL';

INSERT INTO roles (code, name, description, is_system) VALUES
 ('LOCAL_PROTOCOL', 'Protokoll Vendor',
  'Shikon çështjet si Protokolli Qendror, por regjistron dhe vazhdon çështje vetëm për zyrën vendore të tij', 1);

INSERT INTO permissions (code, scope, description) VALUES
 ('case.reroute_office',          'SYSTEM', 'Ridrejton në zyrën e duhur një çështje që Kryetari e ktheu te Protokolli'),
 ('case.register_own_office_only','SYSTEM', 'Kufizim: regjistron dhe vazhdon çështje vetëm për zyrën e vet');

-- PROTOCOL: + re-routing
INSERT INTO role_permissions (role_id, permission_id)
SELECT r.id, p.id FROM roles r JOIN permissions p ON p.code = 'case.reroute_office'
 WHERE r.code = 'PROTOCOL';

-- LOCAL_PROTOCOL: every permission of PROTOCOL except the re-routing, plus the own-office restriction
INSERT INTO role_permissions (role_id, permission_id)
SELECT l.id, rp.permission_id
  FROM roles l
  JOIN roles r             ON r.code = 'PROTOCOL'
  JOIN role_permissions rp ON rp.role_id = r.id
  JOIN permissions p       ON p.id = rp.permission_id
 WHERE l.code = 'LOCAL_PROTOCOL' AND p.code <> 'case.reroute_office';

INSERT INTO role_permissions (role_id, permission_id)
SELECT r.id, p.id FROM roles r JOIN permissions p ON p.code = 'case.register_own_office_only'
 WHERE r.code = 'LOCAL_PROTOCOL';
