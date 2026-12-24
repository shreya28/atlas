import { useQuery } from '@tanstack/react-query'
import type { Column } from '@/components/charts/Columns'
import { apiGet } from './api'

export type YearStats = {
  year: number
  trips: number
  days: number
  km: number
  countries: number
  newCountries: string[]
  places: number
  entries: number
  media: number
  longestTrip: { id: string; title: string; days: number } | null
}
export type CountryStats = { code: string | null; name: string; continent: string | null; places: number; trips: number; firstYear: number | null }
export type CountedTrip = { id: string; title: string; startDate: string; endDate: string; days: number; km: number; places: string[] }
export type Achievement = { code: string; group: string; title: string; description: string; target: number; value: number; reached: boolean; reachedIn: number | null }
export type Statistics = {
  thisYear: number
  totals: { trips: number; days: number; km: number; kmIsPartial: boolean; countries: number; continents: number; places: number; entries: number; media: number }
  years: YearStats[]
  daysByMonth: number[]
  countries: CountryStats[]
  trips: CountedTrip[]
  achievements: Achievement[]
}

/** Counted anew by the server each time; always refetched on opening, since any trip or photo may have changed it. */
export const useStatistics = () => useQuery({ queryKey: ['statistics'], queryFn: () => apiGet<Statistics>('/api/v1/statistics'), staleTime: 0 })

const number = new Intl.NumberFormat('en-IN')
export const count = (n: number) => number.format(n)
export const plural = (n: number, one: string, many = `${one}s`) => `${count(n)} ${n === 1 ? one : many}`

export const measures = {
  days: { label: 'Days', head: 'Days', format: (n: number) => plural(n, 'day') },
  trips: { label: 'Trips', head: 'Trips', format: (n: number) => plural(n, 'trip') },
  km: { label: 'Distance', head: 'Distance', format: (n: number) => `${count(n)} km` },
} as const
export type Measure = keyof typeof measures

/** Every year from the first trip to now. A year at home is a column of height zero, not a missing one. */
export function yearColumns({ years, thisYear }: Pick<Statistics, 'years' | 'thisYear'>, measure: Measure): Column[] {
  const travelled = years.filter((y) => y.days > 0)
  if (travelled.length === 0) return []
  const first = Math.min(...travelled.map((y) => y.year))
  const last = Math.max(thisYear, ...travelled.map((y) => y.year))
  return Array.from({ length: last - first + 1 }, (_, i) => {
    const year = first + i
    return { label: `${year}${year === thisYear ? ', so far' : ''}`, short: String(year), value: years.find((y) => y.year === year)?.[measure] ?? 0 }
  })
}

const months = Array.from({ length: 12 }, (_, i) => new Date(Date.UTC(2024, i, 1)))
const monthName = (style: 'long' | 'short' | 'narrow') => new Intl.DateTimeFormat('en-IN', { month: style, timeZone: 'UTC' })
export const monthColumns = (daysByMonth: number[]): Column[] => months.map((m, i) => ({ label: monthName('long').format(m), short: monthName('narrow').format(m), value: daysByMonth[i] ?? 0 }))

/** The nearest years with something to show, before and after. `years` come newest first. */
export function neighbours(years: YearStats[], year: number) {
  return { before: years.find((y) => y.year < year)?.year, after: years.filter((y) => y.year > year).at(-1)?.year }
}

/** Why a year is listed although no trip started in it. */
export function withoutTrips(y: YearStats): string {
  if (y.days > 0) return `${plural(y.days, 'day')} of a trip that began the year before`
  if (y.places > 0) return `${plural(y.places, 'place')} marked as visited`
  return 'No trips, but memories you kept'
}

export const inWords = (names: string[]) => new Intl.ListFormat('en-GB', { type: 'conjunction' }).format(names)
