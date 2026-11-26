/** The style of a cell in a sticky column (header, body or summary): pinned left, opaque, above the scrolled cells. */
export const stickyCellSx = {
  position: 'sticky',
  left: 0,
  zIndex: 2,
  bgcolor: 'background.paper',
  borderRight: 1,
  borderRightColor: 'divider',
} as const

/**
 * Table rule 1 (27.11.2026): a chip in a table is never truncated — its label wraps (two lines for a long status such
 * as "Ankimuar — në pritje të shkallës tjetër") instead of an ellipsis. Applied to EVERY MUI Table by the theme
 * (MuiTable root, theme.ts): plain CSS, no sx shorthands.
 */
export const tableChipsSx = {
  '& .MuiChip-root': { height: 'auto', minHeight: 24, maxWidth: 'none', paddingTop: 2, paddingBottom: 2 },
  // wraps at spaces only: a case code ("2026-508275/2") stays whole on its line
  '& .MuiChip-label': { whiteSpace: 'normal', overflow: 'visible', textOverflow: 'clip', lineHeight: 1.35 },
} as const

/**
 * Table rule 2: no empty trailing column. A column marked `optional` (an actions / icon column) is kept only when at
 * least one row has something for it; the caller renders that column's cells only for the kept columns.
 */
export function withoutEmptyColumns<C extends { key: string; optional?: boolean }>(
  columns: readonly C[],
  hasContent: (key: string) => boolean,
): C[] {
  return columns.filter((c) => !c.optional || hasContent(c.key))
}

/**
 * The status column sizes to its content (rule 1): wide enough for every label on at most two lines, wrapping only at
 * spaces (its longest word — a case code — always fits on one line), never narrower than a short label needs.
 */
export function statusColumnWidth(labels: readonly string[], phone: boolean): number {
  const chars = Math.max(0, ...labels.map((l) => Math.max(Math.ceil(l.length / 2), ...l.split(' ').map((w) => w.length))))
  // ~7.6 px per character of the small chip; plus the chip's own padding (24) and the cell's (16 phone / 32 desktop)
  const text = chars * 7.6 + 24
  return phone ? Math.round(Math.min(Math.max(text + 16, 104), 180)) : Math.round(Math.min(Math.max(text + 32, 120), 280))
}
