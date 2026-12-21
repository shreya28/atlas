import { CircleAlert } from 'lucide-react'
import type { ReactNode } from 'react'
import { Button } from '@/components/ui/button'
import { cn } from '@/lib/utils'

/** A failed load: what happened, and a way to try again. */
export function LoadError({ title, error, onRetry, className }: { title: string; error: Error; onRetry: () => void; className?: string }) {
  return (
    <div role="alert" className={cn('rounded-lg border border-line bg-raised p-6', className)}>
      <CircleAlert className="size-5 text-danger" aria-hidden />
      <p className="mt-3 font-medium text-ink">{title}</p>
      <p className="mt-1 text-sm text-ink-muted">{error.message}</p>
      <Button variant="secondary" size="sm" className="mt-4" onClick={onRetry}>
        Try again
      </Button>
    </div>
  )
}

/** Nothing to show yet: says why, and what to do next. */
export function EmptyState({ icon, title, children, action, className }: { icon?: ReactNode; title: string; children?: ReactNode; action?: ReactNode; className?: string }) {
  return (
    <div className={cn('flex flex-col items-start rounded-lg border border-dashed border-line-strong bg-raised/60 p-8', className)}>
      {icon}
      <p className={cn('font-display text-display-sm text-ink', icon && 'mt-4')}>{title}</p>
      {children && <div className="mt-2 max-w-md text-ink-muted">{children}</div>}
      {action && <div className="mt-5">{action}</div>}
    </div>
  )
}
