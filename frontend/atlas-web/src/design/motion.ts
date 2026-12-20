import type { Transition, Variants } from 'motion/react'

/** Shared motion presets. Durations follow SYSTEM_DESIGN §8: UI 150–250 ms, editorial 400–600 ms. */
export const ease = [0.22, 1, 0.36, 1] as const

export const uiTransition: Transition = { duration: 0.2, ease }
export const editorialTransition: Transition = { duration: 0.55, ease }

export const pageVariants: Variants = {
  initial: { opacity: 0, y: 6 },
  animate: { opacity: 1, y: 0, transition: uiTransition },
  exit: { opacity: 0, transition: { duration: 0.12 } },
}

export const popoverVariants: Variants = {
  initial: { opacity: 0, y: -4, scale: 0.98 },
  animate: { opacity: 1, y: 0, scale: 1, transition: uiTransition },
  exit: { opacity: 0, y: -4, scale: 0.98, transition: { duration: 0.12 } },
}
