import { useQuery } from '@tanstack/react-query'
import { MapPin } from 'lucide-react'
import { Link, useParams } from 'react-router'
import { Avatar } from '@/components/account/Avatar'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { ApiError, apiGet } from '@/lib/api'

type PublicProfile = { displayName: string; handle: string; bio: string | null; homeCity: string | null; avatarUrl: string | null }

/** A traveller's public profile. Private and unknown profiles look the same: "not found". */
export function PublicProfilePage() {
  const { handle = '' } = useParams()
  const profile = useQuery({
    queryKey: ['profile', handle],
    queryFn: ({ signal }) => apiGet<PublicProfile>(`/api/v1/profiles/${encodeURIComponent(handle)}`, { signal }),
    retry: (count, error) => !(error instanceof ApiError && error.status === 404) && count < 1,
  })

  if (profile.isPending) {
    return (
      <div className="mx-auto flex max-w-3xl items-center gap-5 px-5 py-14 sm:px-8" data-testid="profile-loading">
        <Skeleton className="size-24 rounded-full" />
        <div className="space-y-3">
          <Skeleton className="h-9 w-56" />
          <Skeleton className="h-4 w-32" />
        </div>
      </div>
    )
  }

  if (profile.isError) {
    const missing = profile.error instanceof ApiError && profile.error.status === 404
    return (
      <div className="mx-auto max-w-xl px-5 py-24 text-center sm:px-8">
        <h1 className="text-lg font-medium text-ink">{missing ? 'There’s no public profile at this address' : 'This profile didn’t load'}</h1>
        <p className="mt-2 text-ink-muted">
          {missing ? 'It may be private, or the address may have changed.' : profile.error.message}
        </p>
        {missing ? (
          <Button className="mt-8" asChild>
            <Link to="/discover">Go to Discover</Link>
          </Button>
        ) : (
          <Button className="mt-8" variant="secondary" onClick={() => profile.refetch()}>
            Try again
          </Button>
        )}
      </div>
    )
  }

  const p = profile.data
  return (
    <article className="mx-auto max-w-3xl px-5 py-10 sm:px-8 lg:py-14">
      <header className="flex flex-col gap-6 sm:flex-row sm:items-center">
        <Avatar name={p.displayName} src={p.avatarUrl} className="size-24 text-3xl" />
        <div className="min-w-0">
          <h1 className="font-display text-display-md text-ink [overflow-wrap:anywhere]">{p.displayName}</h1>
          <p className="mt-1 text-ink-muted">@{p.handle}</p>
          {p.homeCity && (
            <p className="mt-2 inline-flex items-center gap-1.5 text-sm text-ink-muted">
              <MapPin className="size-4" aria-hidden /> {p.homeCity}
            </p>
          )}
        </div>
      </header>
      {p.bio && <p className="mt-8 max-w-prose whitespace-pre-line text-lg text-ink">{p.bio}</p>}
      <p className="mt-12 border-t border-line pt-6 text-sm text-ink-muted">Trips, guides and collections will appear here as they are shared.</p>
    </article>
  )
}
