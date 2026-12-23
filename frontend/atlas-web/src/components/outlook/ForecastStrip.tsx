import { Cloud, CloudDrizzle, CloudFog, CloudLightning, CloudRain, CloudSun, Droplet, ExternalLink, Snowflake, Sun, type LucideIcon } from 'lucide-react'
import { age, degrees, skyOf, type ForecastDay, type Sky, type Weather } from '@/lib/outlook'
import { formatDayHeading } from '@/lib/trips'

const icons: Record<Sky, LucideIcon> = { clear: Sun, partly: CloudSun, cloudy: Cloud, fog: CloudFog, drizzle: CloudDrizzle, rain: CloudRain, snow: Snowflake, storm: CloudLightning }

/** One line per day: the sky, the chance of rain, and the night's low to the day's high. */
export function ForecastList({ days, label }: { days: ForecastDay[]; label: string }) {
  return (
    <ul aria-label={label} className="divide-y divide-line border-y border-line">
      {days.map((d) => {
        const sky = skyOf(d.code)
        const Icon = sky && icons[sky.sky]
        return (
          <li key={d.date} className="grid grid-cols-[5.5rem_minmax(0,1fr)_auto_auto] items-center gap-x-3 py-2.5 text-sm sm:gap-x-5">
            <span className="text-ink">{formatDayHeading(d.date)}</span>
            <span className="flex min-w-0 items-center gap-2 text-ink">
              {Icon && <Icon className="size-4 shrink-0 text-forest" aria-hidden />}
              <span className="min-w-0">{sky?.label ?? '–'}</span>
            </span>
            <span className="flex w-14 items-center gap-1 text-ink-muted tabular-nums">
              {d.rainChance !== null && (
                <>
                  <Droplet className="size-3.5 shrink-0" aria-hidden />
                  {d.rainChance}%<span className="sr-only"> chance of rain</span>
                </>
              )}
            </span>
            <span className="w-20 text-right text-ink-muted tabular-nums">
              {degrees(d.minC)} to <span className="font-medium text-ink">{degrees(d.maxC)}</span>
            </span>
          </li>
        )
      })}
    </ul>
  )
}

/** What is wrong with the weather, if something is. An old forecast is never shown without saying so. */
export function WeatherNote({ weather }: { weather: Weather }) {
  if (weather.state === 'old' && weather.retrievedAt) {
    return (
      <p className="rounded-md border border-line-strong bg-raised px-4 py-3 text-sm text-ink">
        This forecast is from {age(weather.retrievedAt)}. A newer one couldn’t be loaded, so check again before you decide anything by it.
      </p>
    )
  }
  if (weather.state === 'unavailable') return <p className="text-ink-muted">The forecast isn’t available right now. Try again in a few minutes.</p>
  if (weather.state === 'off') return <p className="text-ink-muted">Forecasts aren’t switched on in this version of Atlas.</p>
  return null
}

/** The source, which the licence (CC BY 4.0) wants next to the data, and how old it is. */
export function WeatherSource({ retrievedAt }: { retrievedAt: string | null }) {
  return (
    <p className="text-sm text-ink-muted">
      <a href="https://open-meteo.com/" target="_blank" rel="noreferrer" className="inline-flex items-center gap-1 text-forest underline-offset-4 hover:underline">
        Weather data by Open-Meteo.com <ExternalLink className="size-3.5" aria-hidden />
        <span className="sr-only">(opens in a new tab)</span>
      </a>
      , CC BY 4.0. Temperatures in °C{retrievedAt && `, updated ${age(retrievedAt)}`}.
    </p>
  )
}
