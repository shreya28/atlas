import { Link } from 'react-router'
import { Logo } from '@/components/brand/Logo'
import { ThemeToggle } from '@/components/shell/ThemeToggle'
import { Button } from '@/components/ui/button'
import { RouteGlobe } from './RouteGlobe'

const chapters = [
  {
    title: 'Find somewhere worth going',
    body: 'Browse places by season, budget and the kind of days you enjoy: coast, mountains, old towns, food. Save the ones that stay with you.',
    to: '/discover',
    link: 'Open Discover',
  },
  {
    title: 'Plan it, together',
    body: 'Describe the trip and get a day-by-day plan you can change in plain words. Invite friends to vote, edit and split costs as you go.',
    to: '/planner',
    link: 'See the planner',
  },
  {
    title: 'Keep the story',
    body: 'Write the journal while it’s fresh, keep photos with the places they were taken, and look back at everywhere you’ve been.',
    to: '/journal',
    link: 'See the journal',
  },
]

export function LandingPage() {
  return (
    <div className="min-h-dvh bg-paper">
      <header className="mx-auto flex h-20 max-w-6xl items-center justify-between px-5 sm:px-8">
        <Logo />
        <nav aria-label="Site" className="flex items-center gap-1 sm:gap-2">
          <Button variant="ghost" asChild className="hidden sm:inline-flex">
            <Link to="/discover">Explore</Link>
          </Button>
          <ThemeToggle />
          <Button variant="secondary" asChild>
            <Link to="/sign-in">Sign in</Link>
          </Button>
        </nav>
      </header>

      <main>
        <section className="mx-auto grid max-w-6xl items-center gap-10 px-5 pb-20 pt-8 sm:px-8 md:grid-cols-[1.15fr_1fr] md:pt-16 lg:pb-28">
          <div>
            <h1 className="font-display text-display-md text-ink sm:text-display-lg lg:text-display-xl">
              Your world.
              <br />
              Your journeys.
              <br />
              Your story.
            </h1>
            <p className="mt-7 max-w-[34rem] text-lg text-ink-muted">
              Atlas brings the whole trip into one place: finding where to go, planning the days with the people you travel with, keeping track of
              the money, and remembering it afterwards.
            </p>
            <div className="mt-9 flex flex-wrap items-center gap-3">
              <Button size="lg" asChild>
                <Link to="/discover">Start exploring</Link>
              </Button>
              <Button size="lg" variant="link" asChild>
                <a href="#how-it-works">How Atlas works</a>
              </Button>
            </div>
          </div>
          <figure className="mx-auto w-full max-w-[460px]">
            <RouteGlobe />
            <figcaption className="mt-3 text-center font-display text-lg italic text-ink-muted">Every trip starts as a line on a map.</figcaption>
          </figure>
        </section>

        <section id="how-it-works" className="border-t border-line bg-surface/60">
          <div className="mx-auto grid max-w-6xl gap-x-12 gap-y-14 px-5 py-20 sm:px-8 md:grid-cols-3 lg:py-28">
            {chapters.map((c) => (
              <article key={c.title} className="max-w-sm">
                <h2 className="font-display text-display-sm text-ink">{c.title}</h2>
                <p className="mt-4 text-ink-muted">{c.body}</p>
                <Link to={c.to} className="mt-5 inline-block text-sm font-medium text-forest underline-offset-4 hover:underline">
                  {c.link}
                </Link>
              </article>
            ))}
          </div>
        </section>

        <section className="mx-auto max-w-6xl px-5 py-20 sm:px-8 lg:py-24">
          <p className="max-w-3xl border-l-2 border-terracotta pl-6 font-display text-display-sm text-ink sm:text-display-md md:pl-10">
            Atlas is opening in stages. Discover comes first, followed by trips, the planner and the community.
          </p>
        </section>
      </main>

      <footer className="border-t border-line">
        <div className="mx-auto flex max-w-6xl flex-col gap-2 px-5 py-8 text-sm text-ink-faint sm:flex-row sm:items-center sm:justify-between sm:px-8">
          <span>Atlas</span>
          <span>Your world. Your journeys. Your story.</span>
        </div>
      </footer>
    </div>
  )
}
