import { Link } from 'react-router'
import { Button } from '@/components/ui/button'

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
