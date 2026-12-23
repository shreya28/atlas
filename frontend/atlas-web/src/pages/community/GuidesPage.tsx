import { BookOpen, PenLine, X } from 'lucide-react'
import { Link, useSearchParams } from 'react-router'
import { PostList } from '@/components/community/PostList'
import { EmptyState } from '@/components/destinations/States'
import { PlacePicker } from '@/components/trips/PlacePicker'
import { Button } from '@/components/ui/button'
import { useDestination } from '@/lib/destinations'

export function GuidesPage() {
  const [params, setParams] = useSearchParams()
  const place = params.get('place')
  return (
    <div className="mx-auto max-w-2xl px-5 py-8 sm:px-8 lg:py-12">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 className="font-display text-display-md text-ink">Travel guides</h1>
          <p className="mt-2 text-lg text-ink-muted">Guides and itineraries by people who made the journey. They are personal advice, not checked by Atlas.</p>
        </div>
        <Button asChild>
          <Link to="/posts/new?kind=guide">
            <PenLine aria-hidden /> Write a guide
          </Link>
        </Button>
      </div>
      <div className="mt-8">{place ? <Chosen slug={place} onClear={() => setParams({})} /> : <PlacePicker label="Guides for a place" exclude={[]} onPick={(p) => setParams({ place: p.slug })} />}</div>
      <div className="mt-8">
        <PostList
          key={place}
          path={place ? `/guides?place=${encodeURIComponent(place)}` : '/guides'}
          label="Guides"
          empty={
            <EmptyState icon={<BookOpen className="size-6 text-forest" aria-hidden />} title={place ? 'No guides for this place yet' : 'No guides yet'}>
              If you have been, write down what you would tell a friend.
            </EmptyState>
          }
        />
      </div>
    </div>
  )
}

function Chosen({ slug, onClear }: { slug: string; onClear: () => void }) {
  const place = useDestination(slug)
  const name = place.data?.place.name ?? slug
  return (
    <p className="flex items-center gap-3 text-ink">
      <span>
        Guides for{' '}
        <Link to={`/destinations/${encodeURIComponent(slug)}`} className="font-medium text-forest underline underline-offset-4">
          {name}
        </Link>
      </span>
      <Button variant="secondary" size="sm" onClick={onClear}>
        <X aria-hidden /> Show all guides
      </Button>
    </p>
  )
}
