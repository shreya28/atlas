import { Link } from 'react-router'
import { Logo } from '@/components/brand/Logo'
import { Button } from '@/components/ui/button'

export function SignInPage() {
  return (
    <div className="grid min-h-dvh place-items-center bg-paper px-5">
      <div className="w-full max-w-md">
        <Link to="/" aria-label="Atlas home">
          <Logo />
        </Link>
        <h1 className="mt-10 font-display text-display-md text-ink">Accounts are on their way</h1>
        <p className="mt-4 text-ink-muted">
          Sign-in and registration open with the accounts release. Until then you can look around everything that’s already open as a guest.
        </p>
        <div className="mt-8 flex gap-3">
          <Button asChild>
            <Link to="/discover">Look around</Link>
          </Button>
          <Button variant="secondary" asChild>
            <Link to="/">Back to the start</Link>
          </Button>
        </div>
      </div>
    </div>
  )
}

export function NotFoundPage() {
  return (
    <div className="mx-auto max-w-xl px-5 py-24 text-center sm:px-8">
      <p className="font-display text-display-lg text-terracotta">Off the map</p>
      <h1 className="mt-4 text-lg font-medium text-ink">There’s no page at this address.</h1>
      <p className="mt-2 text-ink-muted">Check the link, or search Atlas with Ctrl K.</p>
      <Button className="mt-8" asChild>
        <Link to="/discover">Go to Discover</Link>
      </Button>
    </div>
  )
}
