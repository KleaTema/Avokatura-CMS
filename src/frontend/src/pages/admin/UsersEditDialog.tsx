import { zodResolver } from '@hookform/resolvers/zod'
import { Alert, Button, Dialog, DialogActions, DialogContent, DialogTitle, Stack, TextField } from '@mui/material'
import { useState } from 'react'
import { Controller, useForm, useWatch, type Path } from 'react-hook-form'
import { z } from 'zod'
import { OptionPicker } from '../../components/OptionPicker'
import { useAdminOffices, useUpdateUser, type AdminUser } from '../../features/admin/api'
import { sq } from '../../i18n/sq'
import { problemCode, problemMessage } from '../../lib/problem'
import { UsersIdentitiesSection } from './UsersIdentitiesSection'

const t = sq.adminUsers

const schema = z.object({
  email: z.string().trim().max(254, t.validation.emailInvalid).email(t.validation.emailInvalid),
  firstName: z.string().trim().min(1, t.validation.firstNameRequired).max(100, t.validation.firstNameRequired),
  lastName: z.string().trim().min(1, t.validation.lastNameRequired).max(100, t.validation.lastNameRequired),
  officeId: z.string(),
})

type FormValues = z.infer<typeof schema>

// Server error codes (ProblemDetails `code`) that belong to a single form field.
const fieldOfCode: Record<string, Path<FormValues>> = {
  'user.email_invalid': 'email',
  'user.email_exists': 'email',
  'user.first_name_invalid': 'firstName',
  'user.last_name_invalid': 'lastName',
  'user.office_not_found': 'officeId',
  'user.local_protocol_office': 'officeId',
  'user.is_office_head': 'officeId',
}

/**
 * Change request 10.12.2026: edit a user — name, e-mail and, for an office user, "Zyra". The server keeps the rules
 * (a Protokoll Vendor only to a Zyrë Vendore, the Kryetar of an office is not moved) and audits the change
 * (ADMIN_CHANGE); the cases registered before keep their office. An institution user's institution is not changed here.
 */
export function UsersEditDialog({ user, onClose }: { user: AdminUser; onClose: () => void }) {
  const isOfficeUser = user.office !== null
  const isLocalProtocol = user.roles.includes('LOCAL_PROTOCOL')
  const offices = useAdminOffices(isOfficeUser)
  const update = useUpdateUser()
  const [formError, setFormError] = useState<string | null>(null)
  const {
    control,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<FormValues>({
    resolver: zodResolver(
      schema.superRefine((v, ctx) => {
        if (isOfficeUser && !v.officeId)
          ctx.addIssue({ code: 'custom', path: ['officeId'], message: t.validation.officeRequired })
      }),
    ),
    defaultValues: {
      email: user.email,
      firstName: user.firstName,
      lastName: user.lastName,
      officeId: user.office?.publicId ?? '',
    },
  })

  const onSubmit = handleSubmit(async (v) => {
    setFormError(null)
    try {
      await update.mutateAsync({
        id: user.publicId,
        body: {
          email: v.email,
          firstName: v.firstName,
          lastName: v.lastName,
          officeId: isOfficeUser ? v.officeId : null,
          institutionId: isOfficeUser ? null : (user.institution?.publicId ?? null),
        },
      })
      onClose()
    } catch (error) {
      const field = fieldOfCode[problemCode(error) ?? '']
      if (field) setError(field, { message: problemMessage(error) }, { shouldFocus: true })
      else setFormError(problemMessage(error))
    }
  })

  const officeId = useWatch({ control, name: 'officeId' })
  // active offices, plus the current one; a Protokoll Vendor: only the Zyra Vendore
  const officeOptions = (offices.data ?? [])
    .filter((o) => o.isActive || o.publicId === user.office?.publicId)
    .filter((o) => !isLocalProtocol || o.officeType === 'LOCAL')
    .map((o) => ({ value: o.publicId, label: o.name }))

  return (
    <Dialog open onClose={onClose} fullWidth maxWidth="md" aria-labelledby="edit-user-title">
      <form onSubmit={onSubmit} noValidate>
        <DialogTitle id="edit-user-title">{t.edit.title(`${user.firstName} ${user.lastName}`)}</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ mt: 1 }}>
            {(formError ?? offices.isError) && <Alert severity="error">{formError ?? problemMessage(offices.error)}</Alert>}
            {(['email', 'firstName', 'lastName'] as const).map((name) => (
              <Controller
                key={name}
                name={name}
                control={control}
                render={({ field }) => (
                  <TextField
                    {...field}
                    label={t.create[name]}
                    type={name === 'email' ? 'email' : 'text'}
                    required
                    error={!!errors[name]}
                    helperText={errors[name]?.message}
                  />
                )}
              />
            ))}
            {isOfficeUser ? (
              <Controller
                name="officeId"
                control={control}
                render={({ field }) => (
                  <OptionPicker
                    options={officeOptions}
                    value={field.value}
                    onChange={field.onChange}
                    label={t.create.office}
                    required
                    disabled={offices.isPending}
                    error={!!errors.officeId}
                    helperText={errors.officeId?.message ?? (isLocalProtocol ? t.edit.localOfficeHint : t.edit.officeHint)}
                  />
                )}
              />
            ) : (
              <TextField label={t.edit.institution} value={user.institution?.name ?? ''} slotProps={{ input: { readOnly: true } }} />
            )}
            {/* change request 11.12.2026: a move keeps every assignment */}
            {isOfficeUser && officeId !== (user.office?.publicId ?? '') && Number(user.currentAssignments) > 0 && (
              <Alert severity="info">{t.edit.carried(Number(user.currentAssignments))}</Alert>
            )}
            {/* task 051: the sign-in identities; their actions save on their own, not with "Ruaj" */}
            <UsersIdentitiesSection user={user} />
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={onClose}>{sq.common.cancel}</Button>
          <Button type="submit" variant="contained" disabled={isSubmitting}>
            {sq.common.save}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}
