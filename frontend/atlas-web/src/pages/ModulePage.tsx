import { Link } from 'react-router'
import { milestoneNames, type NavItem } from '@/app/navigation'
import { Button } from '@/components/ui/button'

/**
 * The honest state for a module that has not shipped yet: says what the page will do
 * and when, with no fake controls (Rule 4). Each milestone replaces its pages with the real feature.
 */
export function ModulePage({ item }: { item: NavItem }) {
  const release = item.milestone ? milestoneNames[item.milestone] : undefined

  return (
    <div className="mx-auto max-w-5xl px-5 py-10 sm:px-8 lg:py-14">
      <header className="border-b border-line pb-8">
        <h1 className="font-display text-display-md text-ink">{item.label}</h1>
        <p className="mt-3 max-w-2xl text-lg text-ink-muted">{item.summary}</p>
      </header>

      <section className="mt-10 flex min-h-72 max-w-2xl flex-col items-start justify-center rounded-lg border border-dashed border-line-strong bg-raised/60 p-8 sm:p-10">
        <item.icon className="mb-5 size-8 text-sage" strokeWidth={1.25} aria-hidden />
        <h2 className="font-display text-display-sm text-ink">Not open yet</h2>
        <p className="mt-3 max-w-md text-ink-muted">
          This page opens with the {release ? <span className="text-ink">{release.toLowerCase()}</span> : 'next'} release. There’s nothing
          to fill in here until then.
        </p>
        <Button variant="secondary" className="mt-6" asChild>
          <Link to="/">Back to the start</Link>
        </Button>
      </section>
    </div>
  )
}
