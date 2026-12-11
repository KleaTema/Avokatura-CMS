import { sq } from '../i18n/sq'

/**
 * Labels for codes stored in rows (history events, notifications). A code this version does not know — a removed
 * feature's old rows, or a newer server — shows a generic label and never breaks the list.
 */
export const historyEventLabel = (type: string): string =>
  sq.cases.page.history.events[type] ?? sq.cases.page.history.unknownEvent

/** The notification's own title (written by the server); a generic label when it is missing. */
export const notificationTitle = (n: { title?: string | null }): string =>
  n.title && n.title.trim() !== '' ? n.title : sq.notifications.unknownType
