import { ShieldCheck } from 'lucide-react'
import { Link, useSearchParams } from 'react-router'
import { LinkTabs } from '@/components/community/Bits'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { apiSend } from '@/lib/api'
import { ago, count, photoThumbnail, reasonLabel, useCommunityMutation, useReports, type Decision, type Reported } from '@/lib/community'
import { useSession } from '@/lib/session'
import { NotFoundPage } from '@/pages/SimplePages'

const tabs = [
  { key: 'open', label: 'To decide', to: '/moderation' },
  { key: 'decided', label: 'Decided', to: '/moderation?show=decided' },
]

/** For moderators. To everyone else the page doesn't exist; the server refuses them in any case. */
export function ModerationPage() {
  const roles = useSession().data?.user?.roles ?? []
  return roles.includes('Moderator') || roles.includes('Admin') ? <Queue /> : <NotFoundPage />
}

function Queue() {
  const [params] = useSearchParams()
  const decided = params.get('show') === 'decided'
  const reports = useReports(decided)
  return (
    <div className="mx-auto max-w-3xl px-5 py-8 sm:px-8 lg:py-12">
      <h1 className="font-display text-display-md text-ink">Reports</h1>
      <p className="mt-2 max-w-xl text-lg text-ink-muted">The oldest first. The person concerned is told what you decide, not who decided or who reported it.</p>
      <div className="mt-6">
        <LinkTabs label="Reports" tabs={tabs} current={decided ? 'decided' : 'open'} />
      </div>
      <div className="mt-6">
        {reports.isPending ? (
          <Skeleton className="h-40 w-full" />
        ) : reports.isError ? (
          <LoadError title="The reports couldn’t be loaded" error={reports.error} onRetry={() => reports.refetch()} />
        ) : reports.data.length === 0 ? (
          <EmptyState icon={<ShieldCheck className="size-6 text-forest" aria-hidden />} title={decided ? 'Nothing decided yet' : 'Nothing to decide'} />
        ) : (
          <ul aria-label="Reports" className="space-y-5">
            {reports.data.map((r) => (
              <li key={`${r.subject}-${r.id}`}>
                <ReportCard report={r} decided={decided} />
              </li>
            ))}
          </ul>
        )}
      </div>
    </div>
  )
}

const subjectWords = { post: 'Post', comment: 'Comment', collection: 'Collection', profile: 'Profile' }

function ReportCard({ report: r, decided }: { report: Reported; decided: boolean }) {
  const decide = useCommunityMutation((decision: Decision) => apiSend('POST', '/api/v1/moderation/decisions', { subject: r.subject, id: r.id, decision }))
  const act = (decision: Decision, label: string, danger = false) => (
    <Button size="sm" variant="secondary" className={danger ? 'border-danger/50 text-danger' : undefined} disabled={decide.isPending} onClick={() => decide.mutate(decision)}>
      {label}
    </Button>
  )
  const isThing = r.subject !== 'profile'
  return (
    <article aria-label={`${subjectWords[r.subject]} by ${r.ownerName}`} className="rounded-lg border border-line bg-raised p-5 sm:p-6">
      <h2 className="font-medium text-ink">
        {isThing ? `${subjectWords[r.subject]} by ` : 'Profile of '}
        {r.ownerHandle ? (
          <Link to={`/u/${r.ownerHandle}`} className="text-forest underline underline-offset-4">
            {r.ownerName}
          </Link>
        ) : (
          r.ownerName
        )}
      </h2>
      <p className="mt-1 text-sm text-ink-muted">
        Reported by {count(r.reports, 'person', 'people')}, first {ago(r.firstReportedAt).toLowerCase()}
        {r.decidedAt && `. Decided ${ago(r.decidedAt).toLowerCase()}`}
        {r.removed && '. Removed'}
        {r.ownerSuspended && '. This person is paused'}
      </p>
      <p className="mt-3 text-sm font-medium text-ink">{r.reasons.map(reasonLabel).join(', ')}</p>
      {r.details.length > 0 && (
        <ul aria-label="What people wrote" className="mt-1 space-y-1 text-sm text-ink-muted">
          {r.details.map((d, i) => (
            <li key={i} className="[overflow-wrap:anywhere]">
              “{d}”
            </li>
          ))}
        </ul>
      )}
      {r.exists ? (
        (r.title || r.text || r.photos.length > 0) && (
          <div className="mt-4 rounded-md border border-line bg-paper p-4">
            {r.title && <p className="font-display text-xl text-ink [overflow-wrap:anywhere]">{r.title}</p>}
            {r.text && <p className="mt-1 max-h-72 overflow-y-auto whitespace-pre-line text-ink [overflow-wrap:anywhere]" tabIndex={0}>{r.text}</p>}
            {r.photos.length > 0 && (
              <ul aria-label="Photos" className="mt-3 flex flex-wrap gap-2">
                {r.photos.map((p, i) => (
                  <li key={p.id}>
                    <img src={photoThumbnail(p.id)} alt={p.description ?? `Reported photo ${i + 1}`} loading="lazy" className="size-28 rounded-md bg-surface object-cover" />
                  </li>
                ))}
              </ul>
            )}
          </div>
        )
      ) : (
        <p className="mt-4 text-ink-muted">Its author has deleted it.</p>
      )}
      <div className="mt-5 flex flex-wrap gap-2">
        {!decided && act('dismiss', 'Leave it as it is')}
        {isThing && r.exists && (r.removed ? act('restore', 'Put it back') : act('remove', 'Remove it', true))}
        {r.ownerSuspended ? act('reinstate', 'Let them take part again') : act('suspend', 'Pause this person', true)}
      </div>
      {decide.isError && (
        <p role="alert" className="mt-3 text-sm text-danger">
          {decide.error.message}
        </p>
      )}
    </article>
  )
}
