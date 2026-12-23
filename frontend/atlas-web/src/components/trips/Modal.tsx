import { LoaderCircle } from 'lucide-react'
import { Dialog } from 'radix-ui'
import type { ReactNode } from 'react'
import { FormMessage } from '@/components/forms/fields'
import { Button } from '@/components/ui/button'
import { ApiError } from '@/lib/api'
import { cn } from '@/lib/utils'

type ModalProps = {
  open: boolean
  onOpenChange: (open: boolean) => void
  trigger?: ReactNode
  title: string
  description?: ReactNode
  /** Shown to screen readers only when there is no visible description. */
  srDescription?: string
  wide?: boolean
  /** Nearly the whole screen, for looking at a photo. */
  full?: boolean
  children: ReactNode
}

/** The dialog used across the trip pages: focus is trapped, Escape closes, and focus returns to the trigger. */
export function Modal({ open, onOpenChange, trigger, title, description, srDescription, wide, full, children }: ModalProps) {
  return (
    <Dialog.Root open={open} onOpenChange={onOpenChange}>
      {trigger && <Dialog.Trigger asChild>{trigger}</Dialog.Trigger>}
      <Dialog.Portal>
        <Dialog.Overlay className="fixed inset-0 z-50 bg-ink/40" />
        <Dialog.Content
          className={cn(
            'fixed top-1/2 left-1/2 z-50 max-h-[calc(100dvh-2rem)] w-[calc(100%-2rem)] -translate-x-1/2 -translate-y-1/2 overflow-y-auto rounded-lg border border-line bg-paper p-6 shadow-lifted',
            full ? 'max-w-6xl' : wide ? 'max-w-xl' : 'max-w-md',
          )}
        >
          <Dialog.Title className="text-lg font-medium text-ink">{title}</Dialog.Title>
          {description ? (
            <Dialog.Description className="mt-2 text-ink-muted">{description}</Dialog.Description>
          ) : (
            <Dialog.Description className="sr-only">{srDescription ?? title}</Dialog.Description>
          )}
          {children}
        </Dialog.Content>
      </Dialog.Portal>
    </Dialog.Root>
  )
}

/** Cancel and submit buttons for a dialog form. */
export function ModalActions({ busy, submitLabel, disabled, danger }: { busy: boolean; submitLabel: string; disabled?: boolean; danger?: boolean }) {
  return (
    <div className="flex justify-end gap-2 pt-2">
      <Dialog.Close asChild>
        <Button type="button" variant="secondary">
          Cancel
        </Button>
      </Dialog.Close>
      <Button type="submit" disabled={busy || disabled} className={danger ? 'bg-danger text-paper hover:bg-danger/90' : undefined}>
        {busy && <LoaderCircle className="animate-spin" aria-hidden />}
        {submitLabel}
      </Button>
    </div>
  )
}

/** A form-level error inside a dialog (field errors sit on their fields). */
export function ModalError({ error, show }: { error: Error | null; show: boolean }) {
  if (!error || !show) return null
  const changed = error instanceof ApiError && error.problem?.errorCode?.endsWith('.changed')
  return (
    <>
      <FormMessage tone="error">{error.message}</FormMessage>
      {changed && <p className="text-sm text-ink-muted">Close this window to see the latest version.</p>}
    </>
  )
}
