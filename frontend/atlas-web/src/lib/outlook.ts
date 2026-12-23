import { useQuery } from '@tanstack/react-query'
import { apiGet } from './api'
import { addDays, formatDate } from './trips'

export type ForecastDay = {
  date: string
  code: number
  maxC: number
  minC: number
  rainMm: number | null
  rainChance: number | null
  windKmh: number | null
  sunrise: string | null
  sunset: string | null
}
export type Weather = { state: 'current' | 'old' | 'unavailable' | 'off'; retrievedAt: string | null; timeZone: string | null; days: ForecastDay[] }
export type AdviceLink = { source: string; writtenFor: string; url: string; updatedAt: string | null }
export type HourRange = { from: number; to: number }
export type PlaceOutlook = { slug: string; name: string; countryName: string; bestMonths: number[]; weather: Weather; advice: AdviceLink[] }
export type OutlookLeg = { from: string; to: string; distanceKm: number; byRoad: HourRange | null; byAir: HourRange | null }
export type Outlook = { places: PlaceOutlook[]; legs: OutlookLeg[] }

/** Weather, advice and distances for catalogue places, in the order of the trip. */
export function useOutlook(slugs: string[]) {
  const places = slugs.join(',')
  return useQuery({
    queryKey: ['outlook', places],
    queryFn: () => apiGet<Outlook>(`/api/v1/outlook?places=${encodeURIComponent(places)}`),
    enabled: slugs.length > 0,
    staleTime: 10 * 60 * 1000,
  })
}

export type Sky = 'clear' | 'partly' | 'cloudy' | 'fog' | 'drizzle' | 'rain' | 'snow' | 'storm'

/** The sky in words, from the WMO code. A code this version doesn't know is not guessed at. */
export function skyOf(code: number): { sky: Sky; label: string } | null {
  if (code === 0) return { sky: 'clear', label: 'Clear' }
  if (code === 1) return { sky: 'clear', label: 'Mostly clear' }
  if (code === 2) return { sky: 'partly', label: 'Partly cloudy' }
  if (code === 3) return { sky: 'cloudy', label: 'Overcast' }
  if (code === 45 || code === 48) return { sky: 'fog', label: 'Fog' }
  if (code >= 51 && code <= 57) return { sky: 'drizzle', label: 'Drizzle' }
  if (code >= 61 && code <= 67) return { sky: 'rain', label: 'Rain' }
  if (code >= 71 && code <= 77) return { sky: 'snow', label: 'Snow' }
  if (code >= 80 && code <= 82) return { sky: 'rain', label: 'Showers' }
  if (code === 85 || code === 86) return { sky: 'snow', label: 'Snow showers' }
  if (code >= 95 && code <= 99) return { sky: 'storm', label: 'Thunderstorm' }
  return null
}

/** Today's date where the place is, so that a stored forecast never shows days that are over. */
export function todayIn(timeZone: string | null, now = new Date()): string {
  const format = (zone?: string) => new Intl.DateTimeFormat('en-CA', { timeZone: zone, year: 'numeric', month: '2-digit', day: '2-digit' }).format(now)
  try {
    return format(timeZone ?? undefined)
  } catch {
    return format()
  }
}

/** The forecast's days that are still to come, within the given dates if there are any. */
export function daysAhead(weather: Weather, from?: string, to?: string, now?: Date): ForecastDay[] {
  const today = todayIn(weather.timeZone, now)
  return weather.days.filter((d) => d.date >= today && (!from || d.date >= from) && (!to || d.date <= to))
}

/** When a forecast for this day will first exist. Forecasts reach 16 days, today included. */
export const forecastFrom = (date: string) => addDays(date, -15)

export const degrees = (celsius: number) => `${Math.round(celsius) || 0}°`

const hours = (h: number) => (Number.isInteger(h) ? `${h}` : `${Math.floor(h) || ''}½`)

/** "2½ to 5 hours". */
export function hourRange(r: HourRange): string {
  if (r.from === r.to) return r.to === 0.5 ? 'half an hour' : `${hours(r.to)} ${r.to === 1 ? 'hour' : 'hours'}`
  return `${hours(r.from)} to ${hours(r.to)} ${r.to === 1 ? 'hour' : 'hours'}`
}

/** "20 minutes ago", "5 hours ago", or the date. */
export function age(iso: string, now = Date.now()): string {
  const minutes = Math.max(0, Math.round((now - new Date(iso).getTime()) / 60_000))
  if (minutes < 2) return 'just now'
  if (minutes < 60) return `${minutes} minutes ago`
  const h = Math.round(minutes / 60)
  if (h < 48) return h === 1 ? '1 hour ago' : `${h} hours ago`
  return `on ${formatDate(iso.slice(0, 10))}`
}

/** The months a trip touches, 1 to 12. */
export function monthsOf(start: string, end: string): number[] {
  const months: number[] = []
  let [y, m] = start.split('-').map(Number) as [number, number]
  const [endY, endM] = end.split('-').map(Number) as [number, number]
  while ((y < endY || (y === endY && m <= endM)) && months.length < 12) {
    months.push(m)
    m = m === 12 ? 1 : m + 1
    if (m === 1) y++
  }
  return months
}
