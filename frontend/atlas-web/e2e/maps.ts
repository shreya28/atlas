import type { Page } from '@playwright/test'
import { expect as baseExpect } from './fixtures'

const expect = baseExpect.configure({ timeout: 15_000 })

/** A plain background in place of the OpenFreeMap style, so tests need no network and draw only our own layers. */
export async function stubBaseMap(page: Page, body?: string) {
  await page.route('https://tiles.openfreemap.org/**', (route) =>
    route.fulfill({
      contentType: 'application/json',
      body: body ?? JSON.stringify({ version: 8, sources: {}, layers: [{ id: 'paper', type: 'background', paint: { 'background-color': '#e9e4d8' } }] }),
    }),
  )
}

export async function mapReady(page: Page) {
  const map = page.locator('[data-map-state]').first()
  await expect(map).toHaveAttribute('data-map-state', 'ready')
  // The canvas must fill its frame (a collapsed container still reports "ready").
  const frame = (await map.boundingBox())!
  const canvas = (await map.locator('canvas').boundingBox())!
  expect(canvas.height).toBeGreaterThan(frame.height - 4)
  expect(canvas.width).toBeGreaterThan(frame.width - 4)
}
