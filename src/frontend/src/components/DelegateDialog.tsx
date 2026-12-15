import {
  Alert,
  Box,
  Button,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  FormControl,
  FormControlLabel,
  FormHelperText,
  FormLabel,
  Radio,
  Stack,
  Typography,
} from '@mui/material'
import { useState } from 'react'
import { useDelegateCase, useUndelegateCase, type CaseDetail } from '../features/cases/api'
import { ReasonDialog } from './UndoDialogs'
import { sq } from '../i18n/sq'
import { useSaveOutcome } from './caseData/useSaveOutcome'
import { AppSelect } from './ui/AppSelect'
import { preventEnterSubmit, useFullScreenDialog } from './ui/dialog'
import { AppRadioGroup } from './ui/AppRadioGroup'

const t = sq.cases.institutions
/** Feedback 26.11.2026 item 4: Delegim (default) or Relatim — functionally identical, only the category and the words. */
const MODES = ['DELEGIM', 'RELATIM'] as const
type DelegationMode = (typeof MODES)[number]

/**
 * "Delego ose relato çështjen" (case.delegate, the primary lawyer): Delegim / Relatim, the institution is one of the
 * case's MONITORING institutions (a party), with what the chosen mode means. The API decides the rest — a court level
 * without delegation (Gjykata e Lartë) comes back as its message; a 409 offers "Rifresko".
 */
export function DelegateDialog({
  detail,
  onClose,
  onDone,
}: {
  detail: CaseDetail
  onClose: () => void
  onDone: (institutionName: string, mode: DelegationMode) => void
}) {
  const [mode, setMode] = useState<DelegationMode | ''>('DELEGIM')
  const [modeMissing, setModeMissing] = useState(false)
  const caseId = detail.header.publicId
  const delegate = useDelegateCase(caseId)
  const outcome = useSaveOutcome(caseId)
  const fullScreen = useFullScreenDialog()
  const monitoring = detail.institutions.filter((i) => i.mode === 'MONITORING')
  const [institution, setInstitution] = useState(monitoring.length === 1 ? monitoring[0].institutionPublicId : '')
  const [missing, setMissing] = useState(false)

  const submit = async () => {
    if (delegate.isPending) return
    outcome.reset()
    if (!mode) setModeMissing(true)
    if (!institution) setMissing(true)
    if (!mode || !institution) return
    try {
      const result = await delegate.mutateAsync({ institutionPublicId: institution, mode, rowVersion: Number(detail.header.rowVersion) })
      onDone(result.institutionName, mode)
    } catch (error) {
      outcome.fail(error)
    }
  }

  return (
    <Dialog open onClose={onClose} fullWidth maxWidth="sm" fullScreen={fullScreen} aria-labelledby="delegate-title">
      <Box
        component="form"
        noValidate
        onKeyDown={preventEnterSubmit}
        onSubmit={(e) => {
          e.preventDefault()
          void submit()
        }}
      >
        <DialogTitle id="delegate-title">{t.delegateTitle}</DialogTitle>
        <DialogContent>
          <Stack spacing={2.5} sx={{ pt: 1 }}>
            {outcome.feedback}
            <FormControl required error={modeMissing}>
              <FormLabel id="delegation-mode">{t.mode}</FormLabel>
              <AppRadioGroup
                row
                aria-labelledby="delegation-mode"
                value={mode}
                onChange={(value) => {
                  setMode(value === 'RELATIM' || value === 'DELEGIM' ? value : '')
                  setModeMissing(false)
                }}
              >
                {MODES.map((m) => (
                  <FormControlLabel key={m} value={m} control={<Radio />} label={t.modes2[m]} />
                ))}
              </AppRadioGroup>
              {modeMissing && <FormHelperText>{sq.common.chooseOption}</FormHelperText>}
            </FormControl>
            {mode && (
              <Typography variant="body2" color="text.secondary">
                {t.modeExplain[mode]}
              </Typography>
            )}
            {monitoring.length === 0 ? (
              <Alert severity="info">{t.noMonitoring}</Alert>
            ) : (
              <>
                <AppSelect
                  required
                  label={t.institution}
                  value={institution}
                  onChange={(value) => {
                    setInstitution(value)
                    setMissing(false)
                  }}
                  error={missing}
                  helperText={missing ? t.institutionRequired : undefined}
                  options={monitoring.map((i) => ({ value: i.institutionPublicId, label: i.name }))}
                />
              </>
            )}
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={onClose}>{sq.common.cancel}</Button>
          <Button
            type="submit"
            variant="contained"
            color="secondary"
            disabled={delegate.isPending || outcome.refreshing || monitoring.length === 0}
          >
            {t.confirmDelegate[mode || 'DELEGIM']}
          </Button>
        </DialogActions>
      </Box>
    </Dialog>
  )
}

/** "Anulo delegimin": the institution monitors the case again; the reason is required (feedback 26.11.2026 item 1). */
export function UndelegateDialog({
  detail,
  institutionName,
  onClose,
  onDone,
}: {
  detail: CaseDetail
  institutionName: string
  onClose: () => void
  onDone: () => void
}) {
  const caseId = detail.header.publicId
  const undelegate = useUndelegateCase(caseId)
  // item 4: "Anulo delegimin" / "Anulo relatimin" by the case's category
  const label = t.undelegate[detail.data.category?.code === 'RELATIM' ? 'RELATIM' : 'DELEGIM']
  return (
    <ReasonDialog
      caseId={caseId}
      title={label}
      explain={t.undelegateExplain(institutionName)}
      confirmLabel={label}
      onClose={onClose}
      onConfirm={async (reason) => {
        await undelegate.mutateAsync({ reason, rowVersion: Number(detail.header.rowVersion) })
        onDone()
      }}
    />
  )
}
