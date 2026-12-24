import { describe, expect, it } from 'vitest'
import { dayColumns, dollars, duration, share } from './ai-admin'

describe('share', () => {
  it('never hides a failure or a success by rounding', () => {
    expect(share(999, 1000)).toBe('99%')
    expect(share(1, 1000)).toBe('1%')
    expect(share(1000, 1000)).toBe('100%')
    expect(share(0, 5)).toBe('0%')
    expect(share(0.5, 1)).toBe('50%')
  })
  it('has no share of nothing', () => expect(share(0, 0)).toBe('–'))
})

it('says how long in the unit that fits', () => {
  expect(duration(null)).toBe('–')
  expect(duration(12.4)).toBe('12 ms')
  expect(duration(12_340)).toBe('12.3 s')
})

it('shows a small cost as small, not as nothing', () => {
  expect(dollars(0)).toBe('$0.00')
  expect(dollars(0.0004)).toBe('under $0.01')
  expect(dollars(12.5)).toBe('$12.50')
})

it('names a day by its UTC date wherever it is read', () =>
  expect(dayColumns([{ day: '2026-12-24', answered: 3, failed: 1 }], 'failed')).toEqual([{ label: '24 December', short: '24 Dec', value: 1 }]))
