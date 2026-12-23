import { ExternalLink } from 'lucide-react'
import type { AdviceLink } from '@/lib/outlook'
import { formatDate } from '@/lib/trips'

/** Where governments keep their travel advice. Atlas links to it and doesn't judge or sum it up. */
export function AdviceLinks({ links, country }: { links: AdviceLink[]; country: string }) {
  return (
    <ul aria-label={`Official travel advice about ${country}`} className="divide-y divide-line border-y border-line">
      {links.map((a) => (
        <li key={a.source} className="py-3">
          <a href={a.url} target="_blank" rel="noreferrer" className="inline-flex items-center gap-1.5 font-medium text-forest underline-offset-4 hover:underline">
            <span>{a.source}</span> <ExternalLink className="size-3.5 shrink-0" aria-hidden />
            <span className="sr-only">(opens in a new tab)</span>
          </a>
          <p className="mt-0.5 text-sm text-ink-muted">
            Written for {a.writtenFor}.{a.updatedAt && ` Last changed on ${formatDate(a.updatedAt.slice(0, 10))}.`}
          </p>
        </li>
      ))}
    </ul>
  )
}
