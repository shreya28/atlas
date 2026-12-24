import { describe, expect, it } from 'vitest'
import { monthColumns, neighbours, withoutTrips, yearColumns, type YearStats } from './stats'

const year = (y: number, days: number): YearStats => ({ year: y, trips: days ? 1 : 0, days, km: days * 100, countries: 0, newCountries: [], places: 0, entries: 0, media: 0, longestTrip: null })

describe('statistics', () => {
  it('keeps the years at home and starts with the first trip', () => {
    const years = [year(2025, 4), year(2023, 9), year(1998, 0)]
    const columns = yearColumns({ years, thisYear: 2026 }, 'days')
    expect(columns.map((c) => [c.short, c.value])).toEqual([['2023', 9], ['2024', 0], ['2025', 4], ['2026', 0]])
    expect(columns.at(-1)!.label).toBe('2026, so far')
    expect(yearColumns({ years, thisYear: 2026 }, 'km')[0]!.value).toBe(900)
    expect(yearColumns({ years: [year(1998, 0)], thisYear: 2026 }, 'days')).toEqual([])
  })

  it('names all twelve months', () => {
    const columns = monthColumns([1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 5])
    expect(columns).toHaveLength(12)
    expect(columns[0]).toEqual({ label: 'January', short: 'J', value: 1 })
    expect(columns[11]!.label).toBe('December')
  })

  it('says why a year without a trip is listed', () => {
    expect(withoutTrips({ ...year(2022, 2), trips: 0, places: 1 })).toBe('2 days of a trip that began the year before')
    expect(withoutTrips({ ...year(2019, 0), places: 1 })).toBe('1 place marked as visited')
    expect(withoutTrips({ ...year(2018, 0), entries: 3 })).toBe('No trips, but memories you kept')
  })

  it('finds the years on either side', () => {
    const years = [year(2025, 1), year(2023, 1), year(2019, 1)]
    expect(neighbours(years, 2023)).toEqual({ before: 2019, after: 2025 })
    expect(neighbours(years, 2025)).toEqual({ before: 2023, after: undefined })
  })
})
