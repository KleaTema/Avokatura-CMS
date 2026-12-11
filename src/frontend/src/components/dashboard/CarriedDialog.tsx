import { Alert, Dialog, DialogContent, DialogTitle, Skeleton, Table, TableBody, TableCell, TableHead, TableRow, Typography } from '@mui/material'
import { useQuery } from '@tanstack/react-query'
import { api, unwrap } from '../../api/client'
import { sq } from '../../i18n/sq'
import { problemMessage } from '../../lib/problem'

const t = sq.dashboard

/**
 * Change request 11.12.2026: the head of a lawyer's office sees the lawyer's open cases in OTHER offices as a summary
 * only — code, owning office, court, role — never a link to the case page (it stays 404 for them). The rows are the
 * same cases the workload chart counts as "carried".
 */
export function CarriedDialog({ lawyerId, lawyerName, onClose }: { lawyerId: string; lawyerName: string; onClose: () => void }) {
  const rows = useQuery({
    queryKey: ['dashboard', 'carried', lawyerId],
    queryFn: () => api.GET('/api/dashboard/workload/{lawyerId}/carried', { params: { path: { lawyerId } } }).then(unwrap),
  })
  return (
    <Dialog open onClose={onClose} maxWidth="md" fullWidth>
      <DialogTitle>{t.carriedTitle(lawyerName)}</DialogTitle>
      <DialogContent>
        <Typography variant="body2" color="text.secondary" sx={{ mb: 1 }}>
          {t.carriedHint}
        </Typography>
        {rows.isError && <Alert severity="error">{problemMessage(rows.error)}</Alert>}
        {rows.isPending ? (
          <Skeleton variant="rectangular" height={120} />
        ) : (
          <Table size="small">
            <TableHead>
              <TableRow>
                <TableCell>{t.carriedColumns.code}</TableCell>
                <TableCell>{t.carriedColumns.office}</TableCell>
                <TableCell>{t.carriedColumns.court}</TableCell>
                <TableCell>{t.carriedColumns.role}</TableCell>
              </TableRow>
            </TableHead>
            <TableBody>
              {(rows.data ?? []).map((r) => (
                <TableRow key={`${r.caseCode}-${r.role}`}>
                  <TableCell sx={{ fontFamily: 'monospace' }}>{r.caseCode}</TableCell>
                  <TableCell>{r.officeName}</TableCell>
                  <TableCell>{r.courtName}</TableCell>
                  <TableCell>{t.carriedRoles[r.role] ?? r.role}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        )}
      </DialogContent>
    </Dialog>
  )
}
