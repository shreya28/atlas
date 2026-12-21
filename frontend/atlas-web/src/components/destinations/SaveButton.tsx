import { Bookmark, BookmarkCheck, LoaderCircle } from 'lucide-react'
import { Link, useLocation } from 'react-router'
import { Button } from '@/components/ui/button'
import { toggleSaved, useBucketMutation } from '@/lib/destinations'
import { useSession } from '@/lib/session'
import { cn } from '@/lib/utils'

type Props = { slug: string; name: string; saved: boolean; variant?: 'icon' | 'full'; className?: string }

/** Adds a place to the bucket list. Guests are sent to sign in and brought back. */
export function SaveButton({ slug, name, saved, variant = 'icon', className }: Props) {
  const { data: session } = useSession()
  const location = useLocation()
  const mutation = useBucketMutation(toggleSaved)
  // Show the intended state while the request runs, so the button answers the click at once.
  const shown = mutation.isPending ? mutation.variables.save : saved
  const label = shown ? `Remove ${name} from your bucket list` : `Save ${name} to your bucket list`
  const Icon = mutation.isPending ? LoaderCircle : shown ? BookmarkCheck : Bookmark

  if (!session?.authenticated) {
    const next = encodeURIComponent(location.pathname + location.search)
    return (
      <Button variant={variant === 'icon' ? 'ghost' : 'secondary'} size={variant === 'icon' ? 'icon' : 'md'} className={cn('relative z-10', className)} asChild>
        <Link to={`/sign-in?next=${next}`} aria-label={`Sign in to save ${name}`} title={`Sign in to save ${name}`}>
          <Bookmark aria-hidden />
          {variant === 'full' && 'Save'}
        </Link>
      </Button>
    )
  }

  return (
    <Button
      type="button"
      variant={variant === 'icon' ? 'ghost' : shown ? 'secondary' : 'primary'}
      size={variant === 'icon' ? 'icon' : 'md'}
      className={cn('relative z-10', shown && variant === 'icon' && 'text-forest', className)}
      aria-pressed={shown}
      aria-label={variant === 'icon' ? label : undefined}
      title={variant === 'icon' ? label : undefined}
      disabled={mutation.isPending}
      onClick={() => mutation.mutate({ slug, save: !saved })}
    >
      <Icon className={cn(mutation.isPending && 'animate-spin')} aria-hidden />
      {variant === 'full' && (shown ? 'Saved' : 'Save')}
    </Button>
  )
}
