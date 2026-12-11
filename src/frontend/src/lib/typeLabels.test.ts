import { describe, expect, it } from 'vitest'
import { historyEventLabel, notificationTitle } from './typeLabels'

describe('type labels', () => {
  it('a known history event keeps its label', () => {
    expect(historyEventLabel('CASE_CLOSED')).toBe('Çështja u mbyll')
  })
  it('the removed supervision events still read (no link)', () => {
    expect(historyEventLabel('SUPERVISION_STARTED')).toBe('Në mbikëqyrje të Kryetarit')
  })
  it('an unknown history event shows the generic label, not the code', () => {
    expect(historyEventLabel('FAKE_EVENT_TYPE')).toBe('Ngjarje e regjistruar')
  })
  it('a notification of an unknown type keeps its title, or gets the generic one', () => {
    expect(notificationTitle({ title: 'Diçka ndodhi' })).toBe('Diçka ndodhi')
    expect(notificationTitle({ title: '' })).toBe('Njoftim')
    expect(notificationTitle({ title: null })).toBe('Njoftim')
  })
})
