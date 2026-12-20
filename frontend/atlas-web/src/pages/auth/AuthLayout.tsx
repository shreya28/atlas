import type { ReactNode } from 'react'
import { Link } from 'react-router'
import { Logo } from '@/components/brand/Logo'

/** The quiet single-column frame every account page shares. */
export function AuthLayout({ title, intro, children, footer }: { title: string; intro?: ReactNode; children: ReactNode; footer?: ReactNode }) {
  return (
    <div className="min-h-dvh bg-paper">
      <div className="mx-auto flex min-h-dvh w-full max-w-md flex-col px-5 py-8 sm:py-14">
        <Link to="/" aria-label="Atlas home" className="self-start">
          <Logo />
        </Link>
        <main className="mt-12 flex-1 sm:mt-16">
          <h1 className="font-display text-display-md text-ink">{title}</h1>
          {intro && <div className="mt-3 text-ink-muted">{intro}</div>}
          <div className="mt-8">{children}</div>
        </main>
        {footer && <footer className="mt-10 border-t border-line pt-6 text-sm text-ink-muted">{footer}</footer>}
      </div>
    </div>
  )
}
