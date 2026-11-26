import {
  Alert,
  Button,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  MenuItem,
  Stack,
  TextField,
} from '@mui/material'
import { CornerUpLeft } from 'lucide-react'
import { useState } from 'react'
import { useNavigate } from 'react-router'
import {
  useChangeCaseOffice,
  useRegistrationOffices,
  useUndoAction,
  type CaseDetail,
  type UndoAction,
} from '../features/cases/api'
import { sq } from '../i18n/sq'
import { formatTiraneDate } from '../lib/dates'
import { useSaveOutcome } from './caseData/useSaveOutcome'
import { useFullScreenDialog } from './ui/dialog'
import { SuccessToast } from './ui/SuccessToast'

const t = sq.cases.undo
export const MAX_REASON = 500

/**
 * Feedback 26.11.2026 item 1: the ONE dialog of every undo / return — a short explanation and the required reason
 * (1–500 characters); the server's answer (409 for a stale page, the field messages) shows inside it.
 */
export function ReasonDialog({
  caseId,
  title,
  explain,
  confirmLabel,
  onConfirm,
  onClose,
}: {
  caseId: string
  title: string
  explain: string
  confirmLabel: string
  onConfirm: (reason: string) => Promise<unknown>
  onClose: () => void
}) {
  const fullScreen = useFullScreenDialog()
  const outcome = useSaveOutcome(caseId)
  const [reason, setReason] = useState('')
  const [touched, setTouched] = useState(false)
  const [busy, setBusy] = useState(false)
  const text = reason.trim()
  const error = text.length === 0 ? t.reasonRequired : text.length > MAX_REASON ? t.reasonTooLong : null

  const submit = async () => {
    setTouched(true)
    if (busy || error) return
    outcome.reset()
    setBusy(true)
    try {
      await onConfirm(text)
    } catch (e) {
      outcome.fail(e)
    } finally {
      setBusy(false)
    }
  }

  return (
    <Dialog open onClose={onClose} fullWidth maxWidth="sm" fullScreen={fullScreen} aria-labelledby="reason-dialog-title">
      <DialogTitle id="reason-dialog-title">{title}</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          {outcome.feedback}
          <DialogContentText>{explain}</DialogContentText>
          <TextField
            label={t.reason}
            value={reason}
            onChange={(e) => setReason(e.target.value)}
            onBlur={() => setTouched(true)}
            required
            multiline
            minRows={2}
            autoFocus
            error={touched && error !== null}
            helperText={touched && error ? error : `${text.length}/${MAX_REASON}`}
          />
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose}>{sq.common.cancel}</Button>
        <Button variant="contained" color="error" onClick={() => void submit()} disabled={busy || outcome.refreshing}>
          {confirmLabel}
        </Button>
      </DialogActions>
    </Dialog>
  )
}

/** The reason dialog of one undo / return action of the case. */
export function UndoActionDialog({
  detail,
  action,
  title,
  explain,
  confirmLabel,
  onDone,
  onClose,
}: {
  detail: CaseDetail
  action: UndoAction
  title: string
  explain: string
  confirmLabel: string
  onDone: () => void
  onClose: () => void
}) {
  const caseId = detail.header.publicId
  const undo = useUndoAction(caseId, action)
  return (
    <ReasonDialog
      caseId={caseId}
      title={title}
      explain={explain}
      confirmLabel={confirmLabel}
      onClose={onClose}
      onConfirm={async (reason) => {
        await undo.mutateAsync({ reason, rowVersion: Number(detail.header.rowVersion) })
        onDone()
      }}
    />
  )
}

type HeaderAction = 'returnAssignment' | 'returnToRegistry' | 'returnDelegation'

/**
 * The case header's undo / return buttons — each exactly when its code is in the case's permissions (CaseAccessService):
 * "Ktheje çështjen" (assignment.return), "Ktheje te Protokolli" (case.return_to_registry), "Ktheje delegimin"
 * (delegation.return). Whoever gives the case back loses it: the page goes back to the list.
 */
export function CaseUndoButtons({ detail }: { detail: CaseDetail }) {
  const navigate = useNavigate()
  const [open, setOpen] = useState<HeaderAction | null>(null)
  const [toast, setToast] = useState<string | null>(null)
  const has = (code: string) => detail.permissions.includes(code)
  // item 4: a related case says "relatim" — the same action
  const related = detail.data.category?.code === 'RELATIM'
  const actions: { action: HeaderAction; permission: string; label: string; explain: string; done: string; leaves: boolean }[] = [
    { action: 'returnAssignment', permission: 'assignment.return', label: t.returnCase, explain: t.returnExplain, done: t.returned, leaves: true },
    {
      action: 'returnToRegistry',
      permission: 'case.return_to_registry',
      label: t.returnToRegistry,
      explain: t.returnToRegistryExplain,
      done: t.returnedToRegistry,
      leaves: false,
    },
    {
      action: 'returnDelegation',
      permission: 'delegation.return',
      label: related ? t.returnRelation : t.returnDelegation,
      explain: related ? t.returnRelationExplain : t.returnDelegationExplain,
      done: related ? t.relationReturned : t.delegationReturned,
      leaves: false,
    },
  ]
  const shown = actions.filter((a) => has(a.permission))
  const current = shown.find((a) => a.action === open)

  return (
    <>
      {shown.map((a) => (
        <Button
          key={a.action}
          variant="outlined"
          color="warning"
          startIcon={<CornerUpLeft size={18} aria-hidden />}
          onClick={() => setOpen(a.action)}
        >
          {a.label}
        </Button>
      ))}
      {current && (
        <UndoActionDialog
          detail={detail}
          action={current.action}
          title={current.label}
          explain={current.explain}
          confirmLabel={current.label}
          onClose={() => setOpen(null)}
          onDone={() => {
            setOpen(null)
            if (current.leaves) navigate('/cases', { replace: true })
            else setToast(current.done)
          }}
        />
      )}
      <SuccessToast message={toast} onClose={() => setToast(null)} />
    </>
  )
}

/**
 * Item 1a: the case the Kryetar returned to the Protokoll — the reason on top of the page, and for the Protokoll who
 * registered it (case.change_office) "Ndrysho zyrën".
 */
export function ReturnedToRegistryBanner({ detail }: { detail: CaseDetail }) {
  const [changing, setChanging] = useState(false)
  const [toast, setToast] = useState<string | null>(null)
  const returned = detail.returnedToRegistry
  if (!returned) return <SuccessToast message={toast} onClose={() => setToast(null)} />
  const canChange = detail.permissions.includes('case.change_office')
  return (
    <>
      <Alert
        severity="warning"
        role="status"
        action={
          canChange ? (
            <Button color="inherit" size="small" onClick={() => setChanging(true)}>
              {t.changeOffice}
            </Button>
          ) : undefined
        }
      >
        {t.returnedBanner(returned.byName, formatTiraneDate(returned.at), returned.reason)}
      </Alert>
      {changing && (
        <ChangeOfficeDialog
          detail={detail}
          currentOffice={returned.officeName}
          onClose={() => setChanging(false)}
          onChanged={() => {
            setChanging(false)
            setToast(t.officeChanged)
          }}
        />
      )}
      <SuccessToast message={toast} onClose={() => setToast(null)} />
    </>
  )
}

function ChangeOfficeDialog({
  detail,
  currentOffice,
  onClose,
  onChanged,
}: {
  detail: CaseDetail
  currentOffice: string
  onClose: () => void
  onChanged: () => void
}) {
  const caseId = detail.header.publicId
  const fullScreen = useFullScreenDialog()
  const outcome = useSaveOutcome(caseId)
  const offices = useRegistrationOffices(null)
  const change = useChangeCaseOffice(caseId)
  const [office, setOffice] = useState('')
  const [touched, setTouched] = useState(false)

  const submit = async () => {
    setTouched(true)
    if (!office || change.isPending) return
    outcome.reset()
    try {
      await change.mutateAsync({ officePublicId: office, rowVersion: Number(detail.header.rowVersion) })
      onChanged()
    } catch (e) {
      outcome.fail(e)
    }
  }

  return (
    <Dialog open onClose={onClose} fullWidth maxWidth="sm" fullScreen={fullScreen} aria-labelledby="change-office-title">
      <DialogTitle id="change-office-title">{t.changeOfficeTitle}</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          {outcome.feedback}
          <DialogContentText>{t.changeOfficeExplain(currentOffice)}</DialogContentText>
          <TextField
            select
            label={t.office}
            value={office}
            onChange={(e) => setOffice(e.target.value)}
            required
            error={touched && !office}
            helperText={touched && !office ? t.officeRequired : undefined}
          >
            {(offices.data?.offices ?? []).map((o) => (
              <MenuItem key={o.publicId} value={o.publicId}>
                {o.name}
              </MenuItem>
            ))}
          </TextField>
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose}>{sq.common.cancel}</Button>
        <Button variant="contained" onClick={() => void submit()} disabled={change.isPending || outcome.refreshing}>
          {t.changeOffice}
        </Button>
      </DialogActions>
    </Dialog>
  )
}
