import { RadioGroup, type RadioGroupProps } from '@mui/material'
import type { MouseEvent } from 'react'

/**
 * The app's radio group: like RadioGroup, but a click (or Space) on the chosen option takes the choice back — value
 * '' = nothing chosen, as for AppSelect's "— Asnjë —". The form decides whether empty is allowed and shows its message.
 */
export function AppRadioGroup({
  value,
  onChange,
  ...rest
}: Omit<RadioGroupProps, 'value' | 'onChange'> & { value: string; onChange: (value: string) => void }) {
  const onClick = (e: MouseEvent<HTMLDivElement>) => {
    const target = e.target
    if (target instanceof HTMLInputElement && target.type === 'radio' && target.value === value && value !== '') onChange('')
  }
  return <RadioGroup {...rest} value={value} onChange={(e) => onChange(e.target.value)} onClick={onClick} />
}
