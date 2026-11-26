-- =====================================================================
-- Client feedback of 26.11.2026 (item 3): the Monitor (MONITOR) has no chat. The main menu "Chat" (menu.chat) is
-- taken from the role; the menu, the /chat route and /api/me follow it. The case chat stays refused by the API
-- (chat.case is a CASE permission the Monitor's access basis never had).
-- =====================================================================
USE ash_core;

DELETE rp
  FROM role_permissions rp
  JOIN roles r       ON r.id = rp.role_id
  JOIN permissions p ON p.id = rp.permission_id
 WHERE r.code = 'MONITOR' AND p.code = 'menu.chat';
