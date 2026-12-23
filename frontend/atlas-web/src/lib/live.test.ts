import { describe, expect, it } from 'vitest'
import { formatMoment, otherNames, type Member } from './group'
import { retryDelay, staleKeys } from './live'

describe('live updates', () => {
  it('refreshes only the part that changed, and its counts', () => {
    expect(staleKeys('t1', 'messages')).toEqual([['trips', 'messages', 't1']])
    expect(staleKeys('t1', 'expenses')).toEqual([['trips', 'expenses', 't1'], ['trips', 'ledgers']])
    expect(staleKeys('t1', 'packing')).toEqual([['trips', 'packing', 't1'], ['trips', 'detail', 't1'], ['trips', 'list']])
  })

  it('refreshes the whole trip for "all" and for an area it does not know', () => {
    const all = staleKeys('t1', 'all')
    for (const part of ['detail', 'documents', 'packing', 'reminders', 'ideas', 'messages', 'people', 'expenses']) expect(all).toContainEqual(['trips', part, 't1'])
    expect(staleKeys('t1', 'something-new')).toEqual(all)
  })

  it('waits longer after each failure, up to about half a minute', () => {
    expect(retryDelay(0, 0.5)).toBe(1000)
    expect(retryDelay(3, 0.5)).toBe(8000)
    expect(retryDelay(50, 1)).toBeLessThanOrEqual(37_500)
  })
})

describe('group words', () => {
  const m = (userId: string, name: string, isYou = false): Member => ({ userId, name, isYou, role: 'Editor', joinedAt: '' })

  it('names the others who are here, never you or someone unknown', () => {
    const members = [m('a', 'Asha', true), m('b', 'Ravi'), m('c', 'Meera')]
    expect(otherNames(members, ['a'])).toBeNull()
    expect(otherNames(members, ['a', 'c', 'b', 'zz'])).toBe('Ravi and Meera')
  })

  it('shows only the time today, and the date before that', () => {
    const now = new Date(2027, 0, 5, 18, 0)
    expect(formatMoment(new Date(2027, 0, 5, 14, 5).toISOString(), now)).toBe('14:05')
    expect(formatMoment(new Date(2027, 0, 2, 9, 30).toISOString(), now)).toBe('2 Jan, 09:30')
    expect(formatMoment(new Date(2026, 11, 30, 9, 30).toISOString(), now)).toContain('2026')
  })
})
