import { Check, Images, Play } from 'lucide-react'
import { describeMedia, duration, thumbnailUrl, type MediaItem } from '@/lib/memories'
import { cn } from '@/lib/utils'

/** The small picture of a photo; a video has none, so it shows its length instead. */
export function MediaTile({ item, className }: { item: MediaItem; className?: string }) {
  return item.kind === 'photo' ? (
    <img src={thumbnailUrl(item.id)} alt={describeMedia(item)} loading="lazy" decoding="async" className={cn('size-full bg-surface object-cover', className)} />
  ) : (
    <span role="img" aria-label={describeMedia(item)} className={cn('flex size-full flex-col items-center justify-center gap-1 bg-forest text-on-forest', className)}>
      <Play className="size-6" aria-hidden />
      <span className="text-sm tabular-nums" aria-hidden>
        {duration(item.durationSeconds ?? 0)}
      </span>
    </span>
  )
}

/** A cover for a journal or album: its first photo, or a quiet placeholder. */
export function Cover({ id, className }: { id: string | null; className?: string }) {
  return id ? (
    <img src={thumbnailUrl(id)} alt="" loading="lazy" decoding="async" className={cn('bg-surface object-cover', className)} />
  ) : (
    <span className={cn('flex items-center justify-center bg-sage-wash text-forest', className)}>
      <Images className="size-7" aria-hidden />
    </span>
  )
}

type Props = { label: string; items: MediaItem[]; onOpen: (item: MediaItem) => void; chosen?: ReadonlySet<string>; compact?: boolean }

/** Photos and videos as buttons: they open, or are ticked when choosing (<c>chosen</c>). */
export function MediaGrid({ label, items, onOpen, chosen, compact }: Props) {
  return (
    <ul aria-label={label} className={cn('grid gap-2', compact ? 'grid-cols-3 sm:grid-cols-4' : 'grid-cols-2 sm:grid-cols-3 lg:grid-cols-4 xl:grid-cols-5')}>
      {items.map((m) => {
        const picked = chosen?.has(m.id)
        return (
          <li key={m.id}>
            <button
              type="button"
              aria-pressed={chosen ? picked : undefined}
              onClick={() => onOpen(m)}
              className={cn('relative block aspect-square w-full overflow-hidden rounded-md transition-opacity hover:opacity-90', picked && 'ring-3 ring-forest ring-offset-2 ring-offset-paper')}
            >
              <MediaTile item={m} />
              {picked && (
                <span className="absolute top-2 right-2 flex size-6 items-center justify-center rounded-full bg-forest text-on-forest">
                  <Check className="size-4" aria-hidden />
                </span>
              )}
            </button>
          </li>
        )
      })}
    </ul>
  )
}
