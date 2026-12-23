import { useState } from 'react'
import { Link } from 'react-router'
import { LoadError } from '@/components/destinations/States'
import { TextField } from '@/components/forms/fields'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { money, parseAmount, useRate } from '@/lib/expenses'
import { daysAhead, todayIn, useOutlook } from '@/lib/outlook'
import { useSession } from '@/lib/session'
import { formatDate } from '@/lib/trips'
import { AdviceLinks } from './AdviceLinks'
import { ForecastList, WeatherNote, WeatherSource } from './ForecastStrip'

/** On a destination's page: the days ahead, what money is worth there, and where to read official advice. */
export function PlaceOutlook({ place, currency }: { place: { slug: string; name: string; countryName: string }; currency: string | null }) {
  const outlook = useOutlook([place.slug])
  const [all, setAll] = useState(false)
  const here = outlook.data?.places[0]
  const days = here ? daysAhead(here.weather) : []

  return (
    <div className="grid gap-x-12 gap-y-10 border-t border-line py-10 lg:grid-cols-2">
      <section aria-labelledby="weather">
        <h2 id="weather" className="font-display text-display-sm text-ink">
          Weather ahead
        </h2>
        {outlook.isPending ? (
          <Skeleton className="mt-4 h-72" data-testid="outlook-loading" />
        ) : outlook.isError ? (
          <LoadError className="mt-4" title="The forecast couldn’t be loaded" error={outlook.error} onRetry={() => outlook.refetch()} />
        ) : here ? (
          <div className="mt-4 space-y-3">
            <WeatherNote weather={here.weather} />
            {days.length > 0 && (
              <>
                <ForecastList days={all ? days : days.slice(0, 7)} label={`Forecast for ${place.name}`} />
                {days.length > 7 && (
                  <Button variant="secondary" size="sm" aria-expanded={all} onClick={() => setAll((v) => !v)}>
                    {all ? 'Show 7 days' : `Show ${days.length} days`}
                  </Button>
                )}
                {all && <p className="text-sm text-ink-muted">Beyond a week, a forecast shows the trend more than the day.</p>}
                <WeatherSource retrievedAt={here.weather.retrievedAt} />
              </>
            )}
          </div>
        ) : null}
      </section>

      <div className="space-y-10">
        {currency && <Converter currency={currency} />}
        {here && here.advice.length > 0 && (
          <section aria-labelledby="advice">
            <h2 id="advice" className="font-display text-display-sm text-ink">
              Official travel advice
            </h2>
            <p className="mt-2 mb-4 text-ink-muted">Entry rules and safety change. Read what your own government says before you book.</p>
            <AdviceLinks links={here.advice} country={here.countryName} />
          </section>
        )}
      </div>
    </div>
  )
}

/** What an amount is worth in the currency of the place, at the latest reference rate. */
function Converter({ currency }: { currency: string }) {
  const { data: session } = useSession()
  const mine = session?.user?.preferences.currency ?? 'INR'
  const [text, setText] = useState('1,000')
  const [on] = useState(() => todayIn('UTC'))
  const rate = useRate(session?.authenticated ? mine : '', currency, on)
  const amount = parseAmount(text)

  if (mine === currency) return null
  return (
    <section aria-labelledby="money">
      <h2 id="money" className="font-display text-display-sm text-ink">
        What your money is worth
      </h2>
      {!session?.authenticated ? (
        <p className="mt-2 text-ink-muted">
          People here pay in {currency}.{' '}
          <Link to="/sign-in" className="text-forest underline underline-offset-4">
            Sign in
          </Link>{' '}
          to convert from your own currency.
        </p>
      ) : (
        <div className="mt-4">
          <TextField label={`Amount in ${mine}`} inputMode="decimal" value={text} maxLength={16} onChange={(e) => setText(e.target.value)} className="max-w-48" error={text.trim() && amount === null ? 'Enter an amount, like 1,000.' : undefined} />
          <div role="status" className="mt-3 text-ink">
            {rate.isPending ? (
              <Skeleton className="h-7 w-40" />
            ) : rate.isError ? (
              <p className="text-ink-muted">The exchange rate couldn’t be loaded. Try again in a few minutes.</p>
            ) : rate.data.rate === null ? (
              <p className="text-ink-muted">
                We don’t have a rate from {mine} to {currency}.
              </p>
            ) : amount !== null ? (
              <p className="font-display text-2xl tabular-nums">{money(Number((amount * rate.data.rate).toFixed(2)), currency)}</p>
            ) : null}
          </div>
          {rate.data?.rate && rate.data.date && (
            <p className="mt-2 text-sm text-ink-muted">
              European Central Bank reference rate of {formatDate(rate.data.date)}. Banks and exchange counters add their own margin.
            </p>
          )}
        </div>
      )}
    </section>
  )
}
