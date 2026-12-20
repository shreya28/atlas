import { DropdownMenu, Popover } from 'radix-ui'
import type { ComponentProps } from 'react'
import { cn } from '@/lib/utils'

const panel =
  'z-50 min-w-56 rounded-lg border border-line bg-raised p-1.5 text-ink shadow-lifted outline-none'

export const Menu = DropdownMenu.Root
export const MenuTrigger = DropdownMenu.Trigger

export function MenuContent({ className, sideOffset = 8, ...props }: ComponentProps<typeof DropdownMenu.Content>) {
  return (
    <DropdownMenu.Portal>
      <DropdownMenu.Content sideOffset={sideOffset} className={cn(panel, className)} {...props} />
    </DropdownMenu.Portal>
  )
}

export function MenuItem({ className, ...props }: ComponentProps<typeof DropdownMenu.Item>) {
  return (
    <DropdownMenu.Item
      className={cn(
        'flex cursor-default select-none items-center gap-2.5 rounded-md px-2.5 py-2 text-sm outline-none',
        'data-[highlighted]:bg-surface data-[disabled]:opacity-50 [&_svg]:size-4 [&_svg]:text-ink-muted',
        className,
      )}
      {...props}
    />
  )
}

export function MenuLabel({ className, ...props }: ComponentProps<typeof DropdownMenu.Label>) {
  return <DropdownMenu.Label className={cn('px-2.5 pb-1 pt-2 text-xs text-ink-faint', className)} {...props} />
}

export function MenuSeparator() {
  return <DropdownMenu.Separator className="my-1.5 h-px bg-line" />
}

export const MenuRadioGroup = DropdownMenu.RadioGroup

export function MenuRadioItem({ className, children, ...props }: ComponentProps<typeof DropdownMenu.RadioItem>) {
  return (
    <DropdownMenu.RadioItem
      className={cn(
        'relative flex cursor-default select-none items-center gap-2.5 rounded-md py-2 pl-2.5 pr-8 text-sm outline-none',
        'data-[highlighted]:bg-surface [&_svg]:size-4 [&_svg]:text-ink-muted',
        className,
      )}
      {...props}
    >
      {children}
      <DropdownMenu.ItemIndicator className="absolute right-3 size-1.5 rounded-full bg-forest" />
    </DropdownMenu.RadioItem>
  )
}

export const PopoverRoot = Popover.Root
export const PopoverTrigger = Popover.Trigger

export function PopoverContent({ className, sideOffset = 8, ...props }: ComponentProps<typeof Popover.Content>) {
  return (
    <Popover.Portal>
      <Popover.Content sideOffset={sideOffset} className={cn(panel, 'p-0', className)} {...props} />
    </Popover.Portal>
  )
}
