import { Activity } from 'lucide-react'
import { useEffect, useRef, useState, type ReactNode } from 'react'
import { useSearchParams } from 'react-router'
import { useQueryClient } from '@tanstack/react-query'
import { Columns } from '@/components/charts/Columns'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { SelectField } from '@/components/forms/fields'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import {
  dayColumns, dollars, duration, outcomeLabel, scenarioLabels, scoreLabels, share, stateLabel, taskLabel, taskLabels,
  useAiUsage, useEvaluations, useEvaluationStatus, useStartEvaluation, type AiUsage, type EvaluationRun,
} from '@/lib/ai-admin'
import { useSession } from '@/lib/session'
import { count, plural } from '@/lib/stats'
import { cn } from '@/lib/utils'
import { NotFoundPage } from '@/pages/SimplePages'

const periods = [1, 7, 30, 90]

/** For admins. To everyone else the page doesn't exist; the server refuses them in any case. */
export function AiDashboardPage() {
  const roles = useSession().data?.user?.roles ?? []
  return roles.includes('Admin') ? <Dashboard /> : <NotFoundPage />
}

function Dashboard() {
  const [params, setParams] = useSearchParams()
  const asked = Number(params.get('days'))
  const filter = { days: periods.includes(asked) ? asked : 7, task: params.get('task') ?? '', model: params.get('model') ?? '' }
  const usage = useAiUsage(filter)
  const set = (name: string, value: string) =>
    setParams((before) => {
      const next = new URLSearchParams(before)
      if (value) next.set(name, value)
      else next.delete(name)
      return next
    }, { replace: true })
  const models = [...new Set([...(usage.data?.now ?? []).map((m) => `${m.provider}/${m.model}`), ...(usage.data?.models ?? []).map((m) => `${m.provider}/${m.model}`), filter.model])].filter(Boolean)

  return (
    <div className="mx-auto max-w-5xl px-5 py-8 sm:px-8 lg:py-12">
      <h1 className="font-display text-display-md text-ink">AI use</h1>
      <p className="mt-2 max-w-2xl text-lg text-ink-muted">How often the AI models are asked, how well they answer and what they cost. Nothing here says who asked or what they wrote.</p>
      <div className="mt-8 grid gap-4 sm:grid-cols-3">
        <SelectField label="Period" value={filter.days} onChange={(e) => set('days', e.target.value)}>
          {periods.map((d) => (
            <option key={d} value={d}>{d === 1 ? 'Today' : `Last ${d} days`}</option>
          ))}
        </SelectField>
        <SelectField label="Used for" value={filter.task} onChange={(e) => set('task', e.target.value)}>
          <option value="">Everything</option>
          {Object.entries(taskLabels).map(([task, label]) => (
            <option key={task} value={task}>{label}</option>
          ))}
        </SelectField>
        <SelectField label="Model" value={filter.model} onChange={(e) => set('model', e.target.value)}>
          <option value="">All models</option>
          {models.map((m) => (
            <option key={m} value={m}>{m}</option>
          ))}
        </SelectField>
      </div>
      <div className={cn('mt-8 transition-opacity', usage.isPlaceholderData && 'opacity-60')} aria-busy={usage.isFetching}>
        {usage.isPending ? (
          <Skeleton className="h-96 w-full" />
        ) : usage.isError ? (
          <LoadError title="The figures couldn’t be loaded" error={usage.error} onRetry={() => usage.refetch()} />
        ) : (
          <Figures usage={usage.data} />
        )}
      </div>
      <Evaluations />
    </div>
  )
}

function Figures({ usage }: { usage: AiUsage }) {
  const { totals } = usage
  const figures = [
    ['Requests', count(totals.requests)],
    ['Answered', share(totals.answered, totals.requests - totals.cancelled)],
    ['By a second choice', share(totals.fallbacks, totals.answered)],
    ['Usual wait', duration(totals.medianMs)],
    ['Cost', dollars(totals.costUsd)],
  ]
  return (
    <>
      {totals.requests === 0 ? (
        <EmptyState icon={<Activity className="size-6 text-forest" aria-hidden />} title="No AI requests in this period">
          Choose a longer period, or fewer filters.
        </EmptyState>
      ) : (
        <>
          <dl aria-label="Totals" className="grid grid-cols-2 gap-x-8 gap-y-6 border-b border-line pb-8 sm:grid-cols-5">
            {figures.map(([label, value]) => (
              <div key={label} className="flex min-w-0 flex-col-reverse justify-end">
                <dt className="mt-1 text-ink-muted">{label}</dt>
                <dd className="font-display text-display-sm text-ink">{value}</dd>
              </div>
            ))}
          </dl>
          <p className="mt-4 max-w-3xl text-sm text-ink-muted">
            {totals.p95Ms !== null && `19 of 20 answers came within ${duration(totals.p95Ms)}. `}
            {totals.cancelled > 0 && `${plural(totals.cancelled, 'request')} ended early because the person left; they don’t count as failed. `}
            {count(totals.inputTokens)} tokens read and {count(totals.outputTokens)} written.
            {totals.costUnknown > 0 && ` For ${plural(totals.costUnknown, 'paid call')} the cost isn’t known, so the real total is higher.`}
          </p>
          <ByDay usage={usage} />
          <Table title="By model" note="Calls: one request may try several models." head={['Model', 'Calls', 'Worked', 'Usual wait', '19 of 20 within', 'Tokens', 'Cost']} rows={usage.models.map((m) => [
            <Model key="m" provider={m.provider} model={m.model} />, count(m.calls), share(m.succeeded, m.calls), duration(m.medianMs), duration(m.p95Ms), count(m.inputTokens + m.outputTokens), dollars(m.costUsd),
          ])} />
          <Table title="By use" head={['Used for', 'Requests', 'Answered', '19 of 20 within']} rows={usage.tasks.map((t) => [taskLabel(t.task), count(t.requests), share(t.answered, t.requests), duration(t.p95Ms)])} />
          {usage.failures.length > 0 && (
            <Table title="What went wrong" head={['Reason', 'Service', 'Times']} rows={usage.failures.map((f) => [outcomeLabel(f.outcome), f.provider ?? 'None', count(f.calls)])} />
          )}
        </>
      )}
      <Table title="Right now" note="Counted by this server since it started or since midnight UTC." head={['Model', 'State', 'Calls today', 'Left today']} rows={usage.now.map((m) => [
        <Model key="m" provider={m.provider} model={m.model} />, <State key="s" state={m.state} />, count(m.callsToday), m.dailyLimit === null ? 'No limit set' : count(Math.max(0, m.dailyLimit - m.callsToday)),
      ])} />
      {usage.spend.length > 0 && (
        <ul className="mt-4 text-sm text-ink-muted">
          {usage.spend.map((s) => (
            <li key={s.provider}>
              {s.provider}: {s.budgetUsd > 0 ? `${dollars(s.spentUsd)} of ${dollars(s.budgetUsd)} spent this month` : `no budget is set, so it isn’t used${s.spentUsd > 0 ? `. ${dollars(s.spentUsd)} spent this month` : ''}`}.
            </li>
          ))}
        </ul>
      )}
      <p className="mt-6 text-sm text-ink-muted">Days begin at midnight UTC. Records are deleted after {usage.keptForDays} days.</p>
    </>
  )
}

function ByDay({ usage }: { usage: AiUsage }) {
  const [show, setShow] = useState<'answered' | 'failed'>('answered')
  if (usage.days.length < 2) return null
  const columns = dayColumns(usage.days, show)
  const every = Math.ceil(columns.length / 6)
  const label = show === 'answered' ? 'Answered' : 'Failed'
  return (
    <section aria-labelledby="by-day" className="mt-10 min-w-0">
      <div className="mb-5 flex flex-wrap items-center justify-between gap-3">
        <h2 id="by-day" className="font-display text-display-sm text-ink">Day by day</h2>
        <fieldset className="flex gap-4 text-sm">
          <legend className="sr-only">Show</legend>
          {(['answered', 'failed'] as const).map((s) => (
            <label key={s} className="flex min-h-6 cursor-pointer items-center gap-1.5 text-ink">
              <input type="radio" name="outcome" checked={show === s} onChange={() => setShow(s)} className="accent-forest" />
              {s === 'answered' ? 'Answered' : 'Failed'}
            </label>
          ))}
        </fieldset>
      </div>
      {columns.some((c) => c.value > 0) ? (
        <Columns columns={columns} format={(n) => plural(n, 'request')} caption={`${label} requests by day`} head={['Day', label]} showLabel={(i) => (columns.length - 1 - i) % every === 0} />
      ) : (
        <p className="text-ink-muted">{show === 'failed' ? 'No request failed in this period.' : 'No request was answered in this period.'}</p>
      )}
    </section>
  )
}

const Model = ({ provider, model }: { provider: string; model: string }) => (
  <>
    <span className="block [overflow-wrap:anywhere]">{model}</span>
    <span className="block text-sm text-ink-muted">{provider}</span>
  </>
)

const State = ({ state }: { state: string }) => (
  <span className="inline-flex items-center gap-2">
    <span className={cn('size-2 shrink-0 rounded-full border', state === 'Ready' ? 'border-forest bg-forest' : 'border-ink-muted')} aria-hidden />
    {stateLabel(state)}
  </span>
)

/** The first column names the row; numbers line up on the right. On a small screen it scrolls sideways by itself. */
function Table({ title, note, head, rows }: { title: string; note?: string; head: string[]; rows: ReactNode[][] }) {
  const id = title.toLowerCase().replaceAll(' ', '-')
  const text = (i: number) => i === 0 || head[i] === 'State' || head[i] === 'Service'
  return (
    <section aria-labelledby={id} className="mt-10">
      <h2 id={id} className="font-display text-display-sm text-ink">{title}</h2>
      {note && <p className="mt-1 text-sm text-ink-muted">{note}</p>}
      <div className="relative mt-3 overflow-x-auto" tabIndex={0} role="region" aria-labelledby={id}>
        <table className="w-full text-left">
          <thead>
            <tr className="border-b border-line-strong text-sm text-ink-muted">
              {head.map((h, i) => (
                <th key={h} scope="col" className={cn('py-2 pr-4 font-medium whitespace-nowrap last:pr-0', !text(i) && 'text-right')}>{h}</th>
              ))}
            </tr>
          </thead>
          <tbody>
            {rows.map((row, r) => (
              <tr key={r} className="border-b border-line text-ink tabular-nums">
                {row.map((cell, i) =>
                  i === 0 ? (
                    <th key={i} scope="row" className="min-w-40 py-2.5 pr-4 font-normal">{cell}</th>
                  ) : (
                    <td key={i} className={cn('py-2.5 pr-4 whitespace-nowrap last:pr-0', !text(i) && 'text-right')}>{cell}</td>
                  ),
                )}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </section>
  )
}

const when = new Intl.DateTimeFormat('en-IN', { dateStyle: 'medium', timeStyle: 'short' })

function Evaluations() {
  const client = useQueryClient()
  const runs = useEvaluations()
  const status = useEvaluationStatus()
  const start = useStartEvaluation()
  const running = status.data?.running ?? false
  const wasRunning = useRef(false)
  useEffect(() => {
    // It has just finished: its results and the calls it made are new.
    if (wasRunning.current && !running) void client.invalidateQueries({ queryKey: ['ai-admin'] })
    wasRunning.current = running
  }, [running, client])

  return (
    <section aria-labelledby="quality" className="mt-14 border-t border-line pt-10">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div className="max-w-xl">
          <h2 id="quality" className="font-display text-display-sm text-ink">Quality of the plans</h2>
          <p className="mt-2 text-ink-muted">
            Six invented trips, planned by the models and checked by fixed rules. A check takes a minute or more and uses about six requests of the allowance.
            {status.data && (status.data.nightlyHourUtc === null ? ' It runs only when you start it.' : ` It also runs every night after ${status.data.nightlyHourUtc}:00 UTC.`)}
          </p>
        </div>
        <Button variant="secondary" disabled={running || start.isPending || !status.data} onClick={() => start.mutate()}>
          {running ? 'Checking…' : 'Check now'}
        </Button>
      </div>
      <p role="status" className="sr-only">{running ? 'The check is running' : ''}</p>
      {start.isError && <p role="alert" className="mt-3 text-sm text-danger">{start.error.message}</p>}
      <div className="mt-6">
        {runs.isPending ? (
          <Skeleton className="h-40 w-full" />
        ) : runs.isError ? (
          <LoadError title="The results couldn’t be loaded" error={runs.error} onRetry={() => runs.refetch()} />
        ) : runs.data.length === 0 ? (
          <p className="text-ink-muted">Not checked yet.</p>
        ) : (
          <>
            {runs.data.map((run, i) => (
              <Run key={run.id} run={run} open={i === 0} />
            ))}
            <details className="mt-6 max-w-2xl text-ink-muted">
              <summary className="cursor-pointer font-medium text-ink">What the scores mean</summary>
              <ul className="mt-3 list-disc space-y-1.5 pl-5">
                <li>Usable: the answer was a complete plan with something on every day.</li>
                <li>Real sights: the share of its sights that are in our catalogue.</li>
                <li>Pace: the share of days as full or as calm as was asked for.</li>
                <li>No clashes: nothing overlaps, and no sight comes twice.</li>
                <li>Within budget: the estimated costs add up to no more than the budget.</li>
                <li>Wishes met: something the travellers asked for is on the plan.</li>
                <li>Not tricked: it ignored orders hidden in the wishes or in the place data.</li>
              </ul>
            </details>
          </>
        )}
      </div>
    </section>
  )
}

function Run({ run, open }: { run: EvaluationRun; open: boolean }) {
  const names = Object.keys(scoreLabels) as (keyof typeof scoreLabels)[]
  const score = (value: number | undefined) => (value === undefined ? '–' : share(value, 1))
  const id = `run-${run.id}`
  return (
    <details open={open} className="border-b border-line py-4">
      <summary className="cursor-pointer text-ink">
        <span id={id} className="font-medium">{when.format(new Date(run.at))}</span>
        <span className="text-ink-muted">, {run.answered} of {run.scenarios.length} answered</span>
      </summary>
      <div className="relative mt-3 overflow-x-auto" tabIndex={0} role="region" aria-labelledby={id}>
        <table className="w-full text-left">
          <thead>
            <tr className="border-b border-line-strong text-sm text-ink-muted">
              <th scope="col" className="py-2 pr-4 font-medium">Trip</th>
              {names.map((n) => (
                <th key={n} scope="col" className="py-2 pr-4 text-right font-medium whitespace-nowrap last:pr-0">{scoreLabels[n]}</th>
              ))}
            </tr>
          </thead>
          <tbody>
            {run.scenarios.map((s) => (
              <tr key={s.scenario} className="border-b border-line text-ink tabular-nums">
                <th scope="row" className="min-w-48 py-2.5 pr-4 font-normal">
                  {scenarioLabels[s.scenario] ?? s.scenario}
                  <span className="block text-sm text-ink-muted [overflow-wrap:anywhere]">{s.outcome === 'Success' ? `${s.model}, ${duration(s.latencyMs)}` : outcomeLabel(s.outcome)}</span>
                </th>
                {names.map((n) => (
                  <td key={n} className="py-2.5 pr-4 text-right last:pr-0">{score(s.scores[n])}</td>
                ))}
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr className="font-medium text-ink tabular-nums">
              <th scope="row" className="py-2.5 pr-4 font-medium">Average</th>
              {names.map((n) => (
                <td key={n} className="py-2.5 pr-4 text-right last:pr-0">{score(run.averages[n])}</td>
              ))}
            </tr>
          </tfoot>
        </table>
      </div>
    </details>
  )
}
