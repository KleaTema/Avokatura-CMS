import {
  Alert,
  Box,
  Button,
  Chip,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  TableCell,
  TableRow,
} from '@mui/material'
import { useState } from 'react'
import { matchesFilters } from '../../components/filters/clientFilter'
import { TableFilterBar } from '../../components/filters/TableFilterBar'
import { useUrlFilters } from '../../components/filters/useUrlFilters'
import { CodeText } from '../../components/ui/CodeText'
import { useTableFilters } from '../../features/filters/api'
import { DataTable, PaginationFooter, type DataColumn } from '../../components/ui/DataTable'
import { withoutEmptyColumns } from '../../components/ui/tableStyles'
import { useClientPaging } from '../../lib/paging'
import { EmptyState } from '../../components/ui/EmptyState'
import { PageHeader } from '../../components/ui/PageHeader'
import { useActivateCodeFormat, useAdminCodeFormats, type AdminCodeFormat } from '../../features/admin/api'
import { sq } from '../../i18n/sq'
import { formatDateTime } from '../../lib/dates'
import { isForbidden, problemMessage } from '../../lib/problem'
import { ForbiddenPage } from '../ErrorPages'
import { CodeFormatCreateDialog } from './CodeFormatCreateDialog'
import { rowSx, useForbiddenRedirect } from './lists/helpers'

const t = sq.adminCodeFormat

export function CodeFormatPage() {
  const formats = useAdminCodeFormats()
  const [creating, setCreating] = useState(false)
  const [activating, setActivating] = useState<AdminCodeFormat | null>(null)
  // task 053m: the shared FilterBar (GET /api/filters/code-formats), kept in the URL, applied in the browser
  const meta = useTableFilters('code-formats')
  const url = useUrlFilters(meta.data ?? [])
  const field = (f: AdminCodeFormat, key: string): unknown => {
    const fields: Record<string, unknown> = { q: [f.template, f.note], active: f.isActive, created: f.createdAt }
    return fields[key]
  }
  const paging = useClientPaging((formats.data ?? []).filter((f) => matchesFilters(f, url.filters, url.values, field)))
  // table rule 2: "Veprime" only when a row of the page can be activated (the active format has no action)
  const hasActions = paging.items.some((f) => !f.isActive)
  const columns = withoutEmptyColumns<DataColumn>(
    [
      { key: 'template', label: t.columns.template },
      { key: 'digits', label: t.columns.randomDigits, align: 'right' },
      { key: 'note', label: t.columns.note },
      { key: 'createdAt', label: t.columns.createdAt },
      { key: 'status', label: t.columns.status },
      { key: 'actions', label: sq.common.actions, align: 'right', optional: true },
    ],
    () => hasActions,
  )

  if (isForbidden(formats.error)) return <ForbiddenPage />

  return (
    <Box>
      <PageHeader
        title={t.title}
        actions={
          <Button variant="contained" color="secondary" onClick={() => setCreating(true)}>
            {t.add}
          </Button>
        }
      />

      <TableFilterBar meta={meta} url={url} />
      {formats.isError && (
        <Alert severity="error" sx={{ mb: 2 }}>
          {problemMessage(formats.error)}
        </Alert>
      )}

      <DataTable
        label={t.title}
        loading={formats.isPending}
        columns={columns}
        empty={formats.isSuccess && formats.data.length === 0 && <EmptyState title={t.empty} />}
        footer={<PaginationFooter mode="numbered" paging={paging} />}
      >
              {paging.items.map((f) => (
                <TableRow key={f.id} hover sx={rowSx(f.isActive)}>
                  <TableCell>
                    <CodeText>{f.template}</CodeText>
                  </TableCell>
                  <TableCell align="right">{f.randomDigits}</TableCell>
                  <TableCell>{f.note ?? ''}</TableCell>
                  <TableCell>{formatDateTime(f.createdAt)}</TableCell>
                  <TableCell>
                    {f.isActive ? <Chip size="small" color="success" label={t.activeChip} /> : t.inactive}
                  </TableCell>
                  {hasActions && (
                    <TableCell align="right">
                      {!f.isActive && (
                        <Button size="small" onClick={() => setActivating(f)} aria-label={`${t.activate}: ${f.template}`}>
                          {t.activate}
                        </Button>
                      )}
                    </TableCell>
                  )}
                </TableRow>
              ))}
      </DataTable>

      {creating && <CodeFormatCreateDialog onClose={() => setCreating(false)} />}
      {activating && <ActivateDialog format={activating} onClose={() => setActivating(null)} />}
    </Box>
  )
}

function ActivateDialog({ format, onClose }: { format: AdminCodeFormat; onClose: () => void }) {
  const activate = useActivateCodeFormat()
  const redirectIfForbidden = useForbiddenRedirect()

  const confirm = () =>
    activate.mutate(Number(format.id), {
      onSuccess: onClose,
      onError: redirectIfForbidden,
    })

  return (
    <Dialog open onClose={onClose} aria-labelledby="activate-format-title" aria-describedby="activate-format-note">
      <DialogTitle id="activate-format-title">{t.activateTitle}</DialogTitle>
      <DialogContent>
        {activate.isError && !isForbidden(activate.error) && (
          <Alert severity="error" sx={{ mb: 2 }}>
            {problemMessage(activate.error)}
          </Alert>
        )}
        <DialogContentText sx={{ mb: 1 }}>{t.activateQuestion(format.template)}</DialogContentText>
        <DialogContentText id="activate-format-note">{t.activateNote}</DialogContentText>
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose}>{sq.common.cancel}</Button>
        <Button variant="contained" onClick={confirm} disabled={activate.isPending}>
          {t.activate}
        </Button>
      </DialogActions>
    </Dialog>
  )
}
