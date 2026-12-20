import { CircleAlert } from 'lucide-react'
import { Navigate, Outlet, useLocation } from 'react-router'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { useSession } from '@/lib/session'

/** Route guard: pages below it need a signed-in account. Guests are sent to sign in and brought back after. */
export function RequireAccount() {
  const session = useSession()
  const location = useLocation()

  if (session.isPending) {
    return (
      <div className="mx-auto max-w-5xl space-y-4 px-5 py-10 sm:px-8 lg:py-14" data-testid="account-loading">
        <Skeleton className="h-10 w-64" />
        <Skeleton className="h-5 w-96 max-w-full" />
      </div>
    )
  }

  if (session.isError) {
    return (
      <div className="mx-auto max-w-xl px-5 py-16 sm:px-8" role="alert">
        <CircleAlert className="size-6 text-danger" aria-hidden />
        <h1 className="mt-4 text-lg font-medium text-ink">Can’t check whether you’re signed in</h1>
        <p className="mt-2 text-ink-muted">{session.error.message}</p>
        <Button variant="secondary" className="mt-6" onClick={() => session.refetch()}>
          Try again
        </Button>
      </div>
    )
  }

  if (!session.data.authenticated) {
    const next = encodeURIComponent(location.pathname + location.search)
    return <Navigate to={`/sign-in?next=${next}`} replace />
  }

  return <Outlet />
}
