import { CloudSun } from 'lucide-react'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { AdviceLinks } from '@/components/outlook/AdviceLinks'
import { ForecastList, WeatherNote, WeatherSource } from '@/components/outlook/ForecastStrip'
import { Skeleton } from '@/components/ui/skeleton'
import { describeMonths, formatDistance, monthNames } from '@/lib/destinations'
import { daysAhead, forecastFrom, hourRange, monthsOf, todayIn, useOutlook, type OutlookLeg, type PlaceOutlook } from '@/lib/outlook'
import { useSession } from '@/lib/session'
import { formatDate, formatDateRange, type TripDetail, type TripStop } from '@/lib/trips'

/** Before you go: weather on the days of the trip, the season, distances between the places, and official advice. */
export default function OutlookTab({ trip }: { trip: TripDetail }) {
  const { data: session } = useSession()
  const unit = session?.user?.preferences.distanceUnit ?? 'km'
  const stops = trip.stops.filter((s): s is TripStop & { slug: string } => s.slug !== null)
  const outlook = useOutlook(stops.map((s) => s.slug))
  const others = trip.stops.filter((s) => s.slug === null)

  if (stops.length === 0) {
    return (
      <EmptyState icon={<CloudSun className="size-6 text-forest" aria-hidden />} title="Add a place to see what to expect">
        Once the trip has a place from our catalogue, you’ll find its weather, season, distances and official travel advice here.
      </EmptyState>
    )
  }

  if (outlook.isPending) return <Skeleton className="h-72 w-full max-w-3xl" data-testid="outlook-loading" />
  if (outlook.isError) return <LoadError title="This couldn’t be loaded" error={outlook.error} onRetry={() => outlook.refetch()} />

  const { places, legs } = outlook.data
  const find = (slug: string) => places.find((p) => p.slug === slug)
  const countries = [...new Map(places.map((p) => [p.countryName, p.advice])).entries()].filter(([, links]) => links.length > 0)
  const shown = stops.filter((s, i) => find(s.slug) && stops.findIndex((o) => o.slug === s.slug && o.arriveOn === s.arriveOn) === i)
  const source = places.find((p) => p.weather.days.length > 0)

  return (
    <div className="max-w-3xl space-y-12">
      <section aria-labelledby="trip-weather">
        <h2 id="trip-weather" className="font-display text-display-sm text-ink">
          Weather and season
        </h2>
        <div className="mt-5 space-y-8">
          {shown.map((s) => (
            <StopWeather key={s.id} stop={s} place={find(s.slug)!} trip={trip} />
          ))}
          {source && <WeatherSource retrievedAt={source.weather.retrievedAt} />}
          {others.length > 0 && <p className="text-sm text-ink-muted">Not in our catalogue, so not shown here: {others.map((o) => o.name).join(', ')}.</p>}
        </div>
      </section>

      {legs.length > 0 && (
        <section aria-labelledby="trip-legs">
          <h2 id="trip-legs" className="font-display text-display-sm text-ink">
            Getting between places
          </h2>
          <p className="mt-2 text-ink-muted">Distances are straight lines. The times are our rough estimates from them, not a timetable: stops and airports add hours, and water in between can rule out a drive.</p>
          <ol aria-label="Between places" className="mt-4 divide-y divide-line border-y border-line">
            {legs.map((l, i) => (
              <li key={i} className="flex flex-wrap items-baseline justify-between gap-x-6 gap-y-1 py-3">
                <span className="text-ink">
                  {find(l.from)?.name} to {find(l.to)?.name}
                </span>
                <span className="text-sm text-ink-muted tabular-nums">{[formatDistance(l.distanceKm, unit), ...times(l)].join(', ')}</span>
              </li>
            ))}
          </ol>
        </section>
      )}

      {countries.length > 0 && (
        <section aria-labelledby="trip-advice">
          <h2 id="trip-advice" className="font-display text-display-sm text-ink">
            Official travel advice
          </h2>
          <p className="mt-2 text-ink-muted">Entry rules and safety change. Read what your own government says before you book, and again before you leave.</p>
          <div className="mt-5 space-y-6">
            {countries.map(([country, links]) => (
              <div key={country}>
                <h3 className="mb-2 font-medium text-ink">{country}</h3>
                <AdviceLinks links={links} country={country} />
              </div>
            ))}
          </div>
        </section>
      )}
    </div>
  )
}

const times = (l: OutlookLeg) => [l.byRoad && `${hourRange(l.byRoad)} by road`, l.byAir && `${hourRange(l.byAir)} in the air`].filter((t) => t !== null)

function StopWeather({ stop, place, trip }: { stop: TripStop; place: PlaceOutlook; trip: TripDetail }) {
  const from = stop.arriveOn ?? trip.startDate
  const to = stop.departOn ?? trip.endDate
  const days = daysAhead(place.weather, from, to)
  const today = todayIn(place.weather.timeZone)
  const inSeason = monthsOf(from, to).filter((m) => place.bestMonths.includes(m))
  const hasForecast = place.weather.state === 'current' || place.weather.state === 'old'

  return (
    <article aria-label={place.name}>
      <h3 className="font-display text-xl text-ink">{place.name}</h3>
      <p className="mt-1 text-ink-muted">
        {formatDateRange(from, to)}.{' '}
        {place.bestMonths.length > 0 &&
          (inSeason.length > 0
            ? `${inSeason.map((m) => monthNames[m - 1]).join(' and ')} ${inSeason.length > 1 ? 'are' : 'is'} in the best season.`
            : `This is outside the best season (${describeMonths(place.bestMonths)}).`)}
      </p>
      <div className="mt-3 space-y-3">
        {to < today ? (
          <p className="text-ink-muted">This part of the trip is over.</p>
        ) : (
          <>
            {(!hasForecast || days.length > 0) && <WeatherNote weather={place.weather} />}
            {days.length > 0 ? (
              <ForecastList days={days} label={`Forecast for ${place.name}`} />
            ) : (
              hasForecast && (
                <p className="text-ink-muted">
                  {forecastFrom(from) > today ? `It’s too early for a forecast. Look again from ${formatDate(forecastFrom(from))}.` : 'There’s no forecast for these days yet.'}
                </p>
              )
            )}
          </>
        )}
      </div>
    </article>
  )
}
