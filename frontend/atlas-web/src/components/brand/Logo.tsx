import { cn } from '@/lib/utils'

/** The Atlas mark: a globe with a single marked place. Original artwork. */
export function LogoMark({ className }: { className?: string }) {
  return (
    <svg viewBox="0 0 32 32" aria-hidden className={cn('size-7', className)}>
      <rect width="32" height="32" rx="7" className="fill-forest" />
      <circle cx="16" cy="16" r="9.5" fill="none" className="stroke-on-forest" strokeWidth="1.6" />
      <path
        d="M6.5 16h19M16 6.5c-3.2 3-3.2 16 0 19M16 6.5c3.2 3 3.2 16 0 19"
        fill="none"
        className="stroke-on-forest"
        strokeWidth="1.1"
        opacity=".7"
      />
      <circle cx="20.5" cy="12" r="2.2" className="fill-terracotta" />
    </svg>
  )
}

export function Logo({ className }: { className?: string }) {
  return (
    <span className={cn('inline-flex items-center gap-2.5', className)}>
      <LogoMark />
      <span className="font-display text-[1.45rem] leading-none tracking-tight">Atlas</span>
    </span>
  )
}
