import { cn } from '@/lib/utils'

const initials = (name: string) =>
  name
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((part) => part[0]!.toUpperCase())
    .join('')

/** A person's photo, or their initials when there is none. Decorative: the name is always shown nearby. */
export function Avatar({ name, src, className }: { name: string; src: string | null; className?: string }) {
  return src ? (
    <img src={src} alt="" className={cn('rounded-full border border-line object-cover', className)} />
  ) : (
    <span
      aria-hidden
      className={cn('grid place-items-center rounded-full border border-line-strong bg-sage-wash font-medium text-forest', className)}
    >
      {initials(name) || '·'}
    </span>
  )
}
