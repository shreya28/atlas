import { PenLine } from 'lucide-react'
import { Link } from 'react-router'
import { Button } from '@/components/ui/button'
import { itemsOf, usePaged, type Post } from '@/lib/community'
import { PostFacts } from './PostCard'

/** The newest guides and itineraries for a place. An addition to the page: if they can't be loaded, the page does without. */
export function GuidesHere({ place }: { place: { slug: string; name: string } }) {
  const guides = usePaged<Post>(`/guides?place=${encodeURIComponent(place.slug)}`)
  const items = itemsOf(guides.data?.pages).slice(0, 3)
  if (!guides.data) return null
  return (
    <section aria-labelledby="guides" className="mt-12 border-t border-line pt-10">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <h2 id="guides" className="font-display text-display-sm text-ink">
          Guides by travellers
        </h2>
        <Button asChild variant="secondary">
          <Link to="/posts/new?kind=guide" state={{ place }}>
            <PenLine aria-hidden /> Write a guide
          </Link>
        </Button>
      </div>
      {items.length === 0 ? (
        <p className="mt-2 text-ink-muted">Nobody has written about {place.name} yet.</p>
      ) : (
        <>
          <ul className="mt-4 divide-y divide-line border-y border-line">
            {items.map((g) => (
              <li key={g.id} className="py-4">
                <h3 className="font-display text-xl text-ink [overflow-wrap:anywhere]">
                  <Link to={`/posts/${g.id}`} className="underline-offset-4 hover:underline">
                    {g.title}
                  </Link>
                </h3>
                <PostFacts post={{ ...g, place: null }} className="mt-1" />
                <p className="mt-1 text-sm text-ink-muted">By {g.author.name}</p>
              </li>
            ))}
          </ul>
          <Link to={`/guides?place=${encodeURIComponent(place.slug)}`} className="mt-4 inline-block font-medium text-forest underline-offset-4 hover:underline">
            All guides for {place.name}
          </Link>
        </>
      )}
    </section>
  )
}
