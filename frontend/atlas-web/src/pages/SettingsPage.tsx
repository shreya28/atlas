import { useQuery } from '@tanstack/react-query'
import { CircleAlert, CircleCheck, Monitor, Moon, RotateCw, Sun } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { apiGet, type ServiceMeta } from '@/lib/api'
import { useTheme, type ThemePreference } from '@/lib/theme-context'
import { cn } from '@/lib/utils'
import { AccountSettings } from './settings/AccountSettings'

const options: { value: ThemePreference; label: string; hint: string; icon: typeof Sun }[] = [
  { value: 'light', label: 'Light', hint: 'Linen and forest', icon: Sun },
  { value: 'dark', label: 'Dark', hint: 'Easier at night', icon: Moon },
  { value: 'system', label: 'Match device', hint: 'Follows your system setting', icon: Monitor },
]

export function SettingsPage() {
  const { preference, setPreference } = useTheme()

  return (
    <div className="mx-auto max-w-3xl px-5 py-10 sm:px-8 lg:py-14">
      <h1 className="font-display text-display-md text-ink">Settings</h1>

      <section aria-labelledby="appearance" className="mt-10">
        <h2 id="appearance" className="text-lg font-medium text-ink">Appearance</h2>
        <p className="mt-1 text-ink-muted">Saved on this device.</p>
        <div role="radiogroup" aria-labelledby="appearance" className="mt-5 grid gap-3 sm:grid-cols-3">
          {options.map((o) => {
            const selected = preference === o.value
            return (
              <button
                key={o.value}
                type="button"
                role="radio"
                aria-checked={selected}
                onClick={() => setPreference(o.value)}
                className={cn(
                  'flex flex-col items-start gap-3 rounded-lg border p-4 text-left transition-colors',
                  selected ? 'border-forest bg-raised shadow-soft' : 'border-line bg-paper hover:border-line-strong',
                )}
              >
                <o.icon className={cn('size-5', selected ? 'text-forest' : 'text-ink-faint')} strokeWidth={1.75} aria-hidden />
                <span>
                  <span className="block text-sm font-medium text-ink">{o.label}</span>
                  <span className="block text-sm text-ink-muted">{o.hint}</span>
                </span>
              </button>
            )
          })}
        </div>
      </section>

      <AccountSettings />

      <ServiceStatus />
    </div>
  )
}

function ServiceStatus() {
  const meta = useQuery({
    queryKey: ['meta'],
    queryFn: ({ signal }) => apiGet<ServiceMeta>('/api/v1/meta', { signal }),
    retry: 1,
  })

  return (
    <section aria-labelledby="status" className="mt-14 border-t border-line pt-10">
      <div className="flex items-center justify-between gap-4">
        <div>
          <h2 id="status" className="text-lg font-medium text-ink">Service status</h2>
          <p className="mt-1 text-ink-muted">Whether this app can reach the Atlas server and its database.</p>
        </div>
        <Button variant="secondary" size="sm" onClick={() => meta.refetch()} disabled={meta.isFetching}>
          <RotateCw className={cn(meta.isFetching && 'animate-spin')} /> Check again
        </Button>
      </div>

      <div className="mt-6 rounded-lg border border-line bg-raised p-5" aria-live="polite">
        {meta.isPending ? (
          <div className="space-y-3" data-testid="status-loading">
            <Skeleton className="h-5 w-48" />
            <Skeleton className="h-4 w-72" />
          </div>
        ) : meta.isError ? (
          <div className="flex gap-3" data-testid="status-error">
            <CircleAlert className="mt-0.5 size-5 shrink-0 text-danger" aria-hidden />
            <div>
              <p className="font-medium text-ink">Can’t reach the Atlas server</p>
              <p className="mt-1 text-sm text-ink-muted">{meta.error.message} If you’re running Atlas locally, start the API and try again.</p>
            </div>
          </div>
        ) : (
          <div className="flex gap-3" data-testid="status-ok">
            <CircleCheck className="mt-0.5 size-5 shrink-0 text-forest" aria-hidden />
            <dl className="grid flex-1 grid-cols-[auto_1fr] gap-x-6 gap-y-1.5 text-sm">
              <dt className="text-ink-muted">Server</dt>
              <dd className="text-ink">Connected · version {meta.data.version} ({meta.data.environment})</dd>
              <dt className="text-ink-muted">Database</dt>
              <dd className={meta.data.database === 'connected' ? 'text-ink' : 'text-danger'}>
                {meta.data.database === 'connected' ? 'Connected' : 'Unavailable'}
              </dd>
              <dt className="text-ink-muted">Checked</dt>
              <dd className="text-ink">{new Date(meta.data.serverTimeUtc).toLocaleString()}</dd>
            </dl>
          </div>
        )}
      </div>
    </section>
  )
}
