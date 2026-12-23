import { describe, expect, it } from 'vitest'
import { age, daysAhead, degrees, forecastFrom, hourRange, monthsOf, skyOf, todayIn, type ForecastDay } from './outlook'

const day = (date: string): ForecastDay => ({ date, code: 3, maxC: 30, minC: 20, rainMm: 0, rainChance: 0, windKmh: 10, sunrise: null, sunset: null })

describe('outlook', () => {
  it('names the sky and does not guess at unknown codes', () => {
    expect([0, 2, 48, 55, 65, 75, 81, 86, 96].map((c) => skyOf(c)?.label)).toEqual(['Clear', 'Partly cloudy', 'Fog', 'Drizzle', 'Rain', 'Snow', 'Showers', 'Snow showers', 'Thunderstorm'])
    expect(skyOf(42)).toBeNull()
  })

  it('leaves out days that are over where the place is', () => {
    const now = new Date('2026-12-23T20:00:00Z')
    expect(todayIn('Asia/Tokyo', now)).toBe('2026-12-24')
    expect(todayIn('America/Lima', now)).toBe('2026-12-23')
    expect(todayIn('Not/AZone', now)).toMatch(/^2026-12-2[34]$/)
    const weather = { state: 'old' as const, retrievedAt: null, timeZone: 'Asia/Tokyo', days: ['2026-12-23', '2026-12-24', '2026-12-25', '2026-12-26'].map(day) }
    expect(daysAhead(weather, undefined, undefined, now).map((d) => d.date)).toEqual(['2026-12-24', '2026-12-25', '2026-12-26'])
    expect(daysAhead(weather, '2026-12-25', '2026-12-25', now).map((d) => d.date)).toEqual(['2026-12-25'])
  })

  it('says from when a forecast can exist', () => expect(forecastFrom('2027-01-10')).toBe('2026-12-26'))

  it('writes degrees and hours the way people do', () => {
    expect([30.5, -0.4, -2.6].map(degrees)).toEqual(['31°', '0°', '-3°'])
    expect(hourRange({ from: 2.5, to: 5 })).toBe('2½ to 5 hours')
    expect(hourRange({ from: 0.5, to: 1 })).toBe('½ to 1 hour')
    expect(hourRange({ from: 0.5, to: 0.5 })).toBe('half an hour')
    expect(hourRange({ from: 2, to: 2 })).toBe('2 hours')
  })

  it('says how old something is', () => {
    const now = Date.parse('2026-12-23T12:00:00Z')
    expect(['2026-12-23T11:59:30Z', '2026-12-23T11:20:00Z', '2026-12-23T11:00:00Z', '2026-12-22T14:00:00Z', '2026-12-19T12:00:00Z'].map((t) => age(t, now))).toEqual(['just now', '40 minutes ago', '1 hour ago', '22 hours ago', 'on 19 Dec 2026'])
  })

  it('lists the months of a trip, also over New Year', () => {
    expect(monthsOf('2026-12-28', '2027-01-03')).toEqual([12, 1])
    expect(monthsOf('2026-06-02', '2026-06-20')).toEqual([6])
  })
})
