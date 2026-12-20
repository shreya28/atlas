import { cva } from 'class-variance-authority'

export const buttonVariants = cva(
  'inline-flex items-center justify-center gap-2 whitespace-nowrap font-medium transition-colors duration-150 disabled:pointer-events-none disabled:opacity-50 [&_svg]:size-4 [&_svg]:shrink-0',
  {
    variants: {
      variant: {
        primary: 'bg-forest text-on-forest hover:bg-forest-hover',
        secondary: 'border border-line-strong bg-raised text-ink hover:bg-surface',
        ghost: 'text-ink-muted hover:bg-surface hover:text-ink',
        link: 'text-forest underline-offset-4 hover:underline px-0',
      },
      size: {
        sm: 'h-8 rounded-md px-3 text-sm',
        md: 'h-10 rounded-md px-4 text-sm',
        lg: 'h-12 rounded-md px-6 text-base',
        icon: 'size-9 rounded-md',
      },
    },
    defaultVariants: { variant: 'primary', size: 'md' },
  },
)
