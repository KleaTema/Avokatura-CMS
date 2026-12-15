import { zodResolver } from '@hookform/resolvers/zod'
import {
  Alert,
  Button,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  FormControlLabel,
  FormControl,
  FormHelperText,
  FormLabel,
  Radio,
  Stack,
  TextField,
} from '@mui/material'
import { useState } from 'react'
import { Controller, useForm, useWatch, type Path } from 'react-hook-form'
import { z } from 'zod'
import { InstitutionPicker, type PickedInstitution } from '../../components/InstitutionPicker'
import { OptionPicker } from '../../components/OptionPicker'
import { useAdminOffices, useAdminRoles, useCreateUser } from '../../features/admin/api'
import { sq } from '../../i18n/sq'
import { problemCode, problemMessage } from '../../lib/problem'
import { AppRadioGroup } from '../../components/ui/AppRadioGroup'

const t = sq.adminUsers

/** "Protokoll Vendor": the office is required and must be a Zyrë Vendore (the server checks it too). */
const LOCAL_PROTOCOL = 'LOCAL_PROTOCOL'

const schema = z
  .object({
    email: z.string().trim().max(254, t.validation.emailInvalid).email(t.validation.emailInvalid),
    firstName: z.string().trim().min(1, t.validation.firstNameRequired).max(100, t.validation.firstNameRequired),
    lastName: z.string().trim().min(1, t.validation.lastNameRequired).max(100, t.validation.lastNameRequired),
    organizationType: z.enum(['office', 'institution']).or(z.literal('')),
    officeId: z.string(),
    role: z.string(),
    institutionId: z.string(),
  })
  .superRefine((v, ctx) => {
    if (v.organizationType === '')
      ctx.addIssue({ code: 'custom', path: ['organizationType'], message: sq.common.chooseOption })
    if (v.organizationType === 'office' && !v.officeId)
      ctx.addIssue({
        code: 'custom',
        path: ['officeId'],
        message: v.role === LOCAL_PROTOCOL ? t.validation.localOfficeRequired : t.validation.officeRequired,
      })
    if (v.organizationType === 'institution' && !v.institutionId)
      ctx.addIssue({ code: 'custom', path: ['institutionId'], message: t.validation.institutionRequired })
  })

type FormValues = z.infer<typeof schema>

const defaultValues: FormValues = {
  email: '',
  firstName: '',
  lastName: '',
  organizationType: 'office',
  officeId: '',
  role: '',
  institutionId: '',
}

// Server error codes (ProblemDetails `code`) that belong to a single form field.
const fieldOfCode: Record<string, Path<FormValues>> = {
  'user.email_invalid': 'email',
  'user.email_exists': 'email',
  'user.first_name_invalid': 'firstName',
  'user.last_name_invalid': 'lastName',
  'user.office_not_found': 'officeId',
  'user.local_protocol_office': 'officeId',
  'user.institution_not_found': 'institutionId',
}

export function UsersCreateDialog({ open, onClose }: { open: boolean; onClose: () => void }) {
  const offices = useAdminOffices(open)
  const roles = useAdminRoles()
  const create = useCreateUser()
  const [formError, setFormError] = useState<string | null>(null)
  const [institution, setInstitution] = useState<PickedInstitution | null>(null)
  const {
    control,
    handleSubmit,
    reset,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<FormValues>({ resolver: zodResolver(schema), defaultValues })
  const [organizationType, role] = useWatch({ control, name: ['organizationType', 'role'] })

  const close = () => {
    reset(defaultValues)
    setFormError(null)
    setInstitution(null)
    create.reset()
    onClose()
  }

  const onSubmit = handleSubmit(async (v) => {
    setFormError(null)
    try {
      await create.mutateAsync({
        email: v.email,
        firstName: v.firstName,
        lastName: v.lastName,
        officeId: v.organizationType === 'office' ? v.officeId : null,
        institutionId: v.organizationType === 'institution' ? v.institutionId : null,
        roles: v.organizationType === 'office' && v.role ? [v.role] : null,
      })
      close()
    } catch (error) {
      const field = fieldOfCode[problemCode(error) ?? '']
      if (field) setError(field, { message: problemMessage(error) }, { shouldFocus: true })
      else setFormError(problemMessage(error))
    }
  })

  const lookupError = offices.isError ? offices.error : null
  // new users go to active offices only
  // a Protokoll Vendor: only the Zyra Vendore
  const activeOffices = (offices.data ?? []).filter((o) => o.isActive && (role !== LOCAL_PROTOCOL || o.officeType === 'LOCAL'))
  const officeRoles = (roles.data ?? []).filter((r) => r.scope === 'OFFICE')

  return (
    <Dialog open={open} onClose={close} fullWidth maxWidth="sm" aria-labelledby="create-user-title">
      <form onSubmit={onSubmit} noValidate>
        <DialogTitle id="create-user-title">{t.create.title}</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ mt: 1 }}>
            {(formError ?? lookupError) && <Alert severity="error">{formError ?? problemMessage(lookupError)}</Alert>}
            <Controller
              name="email"
              control={control}
              render={({ field }) => (
                <TextField
                  {...field}
                  label={t.create.email}
                  type="email"
                  required
                  autoFocus
                  error={!!errors.email}
                  helperText={errors.email?.message}
                />
              )}
            />
            <Controller
              name="firstName"
              control={control}
              render={({ field }) => (
                <TextField
                  {...field}
                  label={t.create.firstName}
                  required
                  error={!!errors.firstName}
                  helperText={errors.firstName?.message}
                />
              )}
            />
            <Controller
              name="lastName"
              control={control}
              render={({ field }) => (
                <TextField
                  {...field}
                  label={t.create.lastName}
                  required
                  error={!!errors.lastName}
                  helperText={errors.lastName?.message}
                />
              )}
            />
            <Controller
              name="organizationType"
              control={control}
              render={({ field }) => (
                <FormControl error={!!errors.organizationType}>
                  <FormLabel id="org-type-label">{t.create.organizationType}</FormLabel>
                  <AppRadioGroup
                    name={field.name}
                    value={field.value}
                    onChange={field.onChange}
                    onBlur={field.onBlur}
                    row
                    aria-labelledby="org-type-label"
                  >
                    <FormControlLabel value="office" control={<Radio />} label={t.create.office} />
                    <FormControlLabel value="institution" control={<Radio />} label={t.create.institution} />
                  </AppRadioGroup>
                  {errors.organizationType && <FormHelperText>{errors.organizationType.message}</FormHelperText>}
                </FormControl>
              )}
            />
            {organizationType === 'office' && (
              <Controller
                name="role"
                control={control}
                render={({ field }) => (
                  <OptionPicker
                    options={officeRoles.map((r) => ({ value: r.code, label: r.name }))}
                    value={field.value}
                    onChange={field.onChange}
                    label={t.create.role}
                    disabled={roles.isPending}
                    helperText={field.value === LOCAL_PROTOCOL ? t.create.localProtocolHint : t.create.roleHint}
                  />
                )}
              />
            )}
            {organizationType === 'office' ? (
              <Controller
                name="officeId"
                control={control}
                render={({ field }) => (
                  <OptionPicker
                    options={activeOffices.map((o) => ({ value: o.publicId, label: o.name }))}
                    value={field.value}
                    onChange={field.onChange}
                    label={t.create.office}
                    required
                    disabled={offices.isPending}
                    error={!!errors.officeId}
                    helperText={errors.officeId?.message}
                  />
                )}
              />
            ) : organizationType === 'institution' ? (
              <Controller
                name="institutionId"
                control={control}
                render={({ field }) => (
                  <InstitutionPicker
                    value={institution}
                    onChange={(picked) => {
                      setInstitution(picked)
                      field.onChange(picked?.publicId ?? '')
                    }}
                    label={t.create.institution}
                    required
                    error={!!errors.institutionId}
                    helperText={errors.institutionId?.message}
                  />
                )}
              />
            ) : null}
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={close}>{sq.common.cancel}</Button>
          <Button type="submit" variant="contained" disabled={isSubmitting}>
            {sq.common.save}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  )
}
