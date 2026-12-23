import { describe, expect, it } from 'vitest'
import { addDays, daysBetween, formatBytes, formatDateRange, formatMoney, localToday, moved, whenLine } from './trips'

describe('calendar dates', () => {
  it('adds days across months, years and leap days', () => {
    expect(addDays('2027-01-30', 3)).toBe('2027-02-02')
    expect(addDays('2026-12-31', 1)).toBe('2027-01-01')
    expect(addDays('2028-02-28', 1)).toBe('2028-02-29')
    expect(addDays('2027-03-01', -1)).toBe('2027-02-28')
  })

  it('counts days between dates', () => {
    expect(daysBetween('2027-01-05', '2027-01-09')).toBe(4)
    expect(daysBetween('2027-01-09', '2027-01-05')).toBe(-4)
    expect(daysBetween('2027-03-27', '2027-03-29')).toBe(2)
  })

  it('reads today from the device calendar, not UTC', () => {
    expect(localToday(new Date(2027, 0, 5, 23, 59))).toBe('2027-01-05')
    expect(localToday(new Date(2027, 0, 6, 0, 1))).toBe('2027-01-06')
  })

  it('shortens ranges sensibly', () => {
    expect(formatDateRange('2027-01-05', '2027-01-09')).toBe('5 – 9 Jan 2027')
    expect(formatDateRange('2027-01-30', '2027-02-02')).toBe('30 Jan – 2 Feb 2027')
    expect(formatDateRange('2026-12-28', '2027-01-03')).toBe('28 Dec 2026 – 3 Jan 2027')
    expect(formatDateRange('2027-01-05', '2027-01-05')).toBe('5 Jan 2027')
  })
})

describe('whenLine', () => {
  const trip = { startDate: '2027-01-10', endDate: '2027-01-14' }
  it.each([
    ['2027-01-01', 'Starts in 9 days'],
    ['2027-01-09', 'Starts tomorrow'],
    ['2027-01-10', 'Starts today'],
    ['2027-01-12', 'Day 3 of 5'],
    ['2027-01-14', 'Day 5 of 5'],
    ['2027-01-15', 'Ended yesterday'],
    ['2027-01-20', 'Ended 6 days ago'],
  ])('on %s says %s', (today, expected) => {
    expect(whenLine(trip, today)).toBe(expected)
  })

  it('says cancelled whatever the date', () => {
    expect(whenLine({ ...trip, status: 'Cancelled' }, '2027-01-12')).toBe('Cancelled')
  })
})

describe('moved', () => {
  const items = [{ id: 'a' }, { id: 'b' }, { id: 'c' }]
  it('swaps with a neighbour', () => {
    expect(moved(items, 'b', -1)).toEqual(['b', 'a', 'c'])
    expect(moved(items, 'b', 1)).toEqual(['a', 'c', 'b'])
  })
  it('leaves the ends alone', () => {
    expect(moved(items, 'a', -1)).toEqual(['a', 'b', 'c'])
    expect(moved(items, 'c', 1)).toEqual(['a', 'b', 'c'])
    expect(moved(items, 'x', 1)).toEqual(['a', 'b', 'c'])
  })
})

describe('formatting', () => {
  it('formats money in Indian style and survives unknown currencies', () => {
    expect(formatMoney(150000, 'INR')).toBe('₹1,50,000')
    expect(formatMoney(12.5, 'EUR')).toContain('12.50')
    expect(formatMoney(5, 'ZZZ')).toContain('5')
  })
  it('formats sizes', () => {
    expect(formatBytes(512)).toBe('512 B')
    expect(formatBytes(1024 ** 3)).toBe('1 GB')
    expect(formatBytes(2048)).toBe('2 KB')
    expect(formatBytes(3.5 * 1024 * 1024)).toBe('3.5 MB')
  })
})
