import { test as base, expect } from '@playwright/test'

let apiUp: boolean | undefined

/** Whether the real API answers. Probed once per worker through the preview proxy. */
async function isApiUp(baseURL: string): Promise<boolean> {
  if (apiUp === undefined) {
    try {
      const res = await fetch(new URL('/health/ready', baseURL), { signal: AbortSignal.timeout(15_000) })
      apiUp = res.ok
    } catch {
      apiUp = false
    }
  }
  return apiUp
}

/**
 * Fails any test whose page logs a console error or throws.
 * One narrow exception: when the API is down, the browser's own "failed to load resource" line for
 * /api and /health calls is expected (the UI shows its designed error state, which tests assert).
 */
export const test = base.extend<{ consoleErrors: string[]; expectApiErrors: boolean }>({
  /** Set true in a test that deliberately makes the API fail (e.g. via page.route). */
  expectApiErrors: [false, { option: true }],
  consoleErrors: [
    async ({ page, baseURL, expectApiErrors }, use) => {
      const tolerateApiFailures = expectApiErrors || !(await isApiUp(baseURL!))
      const errors: string[] = []
      page.on('console', (msg) => {
        if (msg.type() !== 'error') return
        const url = msg.location().url ?? ''
        const isApiNetworkError = msg.text().startsWith('Failed to load resource') && /\/(api|health)\//.test(url)
        if (tolerateApiFailures && isApiNetworkError) return
        errors.push(`${msg.text()} ${url}`.trim())
      })
      page.on('pageerror', (err) => errors.push(err.message))
      await use(errors)
      expect(errors, 'browser console errors').toEqual([])
    },
    { auto: true },
  ],
})

export { expect }

export const isMobile = (width: number | undefined) => (width ?? 1440) < 1024
