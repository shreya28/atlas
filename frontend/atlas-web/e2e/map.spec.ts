import AxeBuilder from '@axe-core/playwright'
import type { Page } from '@playwright/test'
import { apiUp, createVerifiedUser, servicesUp, signInThroughUi } from './accounts'
import { expect as baseExpect, isMobile, test } from './fixtures'

const expect = baseExpect.configure({ timeout: 15_000 })

/** A plain background in place of the OpenFreeMap style, so tests need no network and draw only our own layers. */
async function stubBaseMap(page: Page, body?: string) {
  await page.route('https://tiles.openfreemap.org/**', (route) =>
    route.fulfill({
      contentType: 'application/json',
      body: body ?? JSON.stringify({ version: 8, sources: {}, layers: [{ id: 'paper', type: 'background', paint: { 'background-color': '#e9e4d8' } }] }),
    }),
  )
}

const samplePlaces = {
  places: [
    { slug: 'sample-town', name: 'Sample Town', kind: 'town', countryCode: 'IN', budgetLevel: 2, latitude: 12, longitude: 77 },
    { slug: 'test-city', name: 'Test City', kind: 'city', countryCode: 'FR', budgetLevel: 3, latitude: 48, longitude: 2 },
  ],
  total: 2,
}

async function mapReady(page: Page) {
  const map = page.locator('[data-map-state]').first()
  await expect(map).toHaveAttribute('data-map-state', 'ready')
  // The canvas must fill its frame (a collapsed container still reports "ready").
  const frame = (await map.boundingBox())!
  const canvas = (await map.locator('canvas').boundingBox())!
  expect(canvas.height).toBeGreaterThan(frame.height - 4)
  expect(canvas.width).toBeGreaterThan(frame.width - 4)
}

test.describe('without the API', () => {
  test.use({ expectApiErrors: true })

  test('places that fail to load show a designed error with a retry', async ({ page }) => {
    let fail = true
    await stubBaseMap(page)
    await page.route('**/api/v1/map/places**', (route) => (fail ? route.abort() : route.fulfill({ json: samplePlaces })))
    await page.goto('/map')
    await expect(page.getByRole('heading', { level: 1, name: 'Interactive map' })).toBeVisible()
    const alert = page.getByRole('alert').filter({ hasText: 'Places couldn’t be loaded' })
    await expect(alert).toBeVisible()
    fail = false
    await alert.getByRole('button', { name: 'Try again' }).click()
    await expect(page.getByRole('list', { name: 'Places in view' }).getByRole('button')).toHaveText(['Sample TownIN', 'Test CityFR'])
  })

  test('without WebGL the map says so and the list still works', async ({ page }) => {
    await page.addInitScript(() => {
      const original = HTMLCanvasElement.prototype.getContext
      HTMLCanvasElement.prototype.getContext = function (this: HTMLCanvasElement, type: string, ...rest: unknown[]) {
        if (type.startsWith('webgl')) return null
        return (original as (...a: unknown[]) => RenderingContext | null).call(this, type, ...rest)
      } as typeof original
    })
    await page.route('**/api/v1/map/places**', (route) => route.fulfill({ json: samplePlaces }))
    await page.goto('/map')
    await expect(page.getByRole('status').filter({ hasText: 'This browser can’t draw the map' })).toBeVisible()
    await page.getByRole('list', { name: 'Places in view' }).getByRole('button', { name: /Test City/ }).click()
    await expect(page.getByRole('region', { name: 'Selected place' })).toContainText('Test City')
    await expect(page).toHaveURL(/place=test-city/)
  })

  test('a base map that will not load shows a designed message', async ({ page }) => {
    await stubBaseMap(page, 'this is not a map style')
    await page.route('**/api/v1/map/places**', (route) => route.fulfill({ json: samplePlaces }))
    await page.goto('/map')
    await expect(page.getByRole('status').filter({ hasText: 'The map couldn’t be loaded' })).toBeVisible()
    await expect(page.getByRole('heading', { name: '2 places in view' })).toBeVisible()
  })
})

test.describe('map', () => {
  test.beforeEach(async ({ page, request }) => {
    test.skip(!(await apiUp(request)), 'The API is not running.')
    await stubBaseMap(page)
  })

  test('shows every place, lists what is in view and filters through the address bar', async ({ page, request }) => {
    const all = (await (await request.get('/api/v1/map/places')).json()) as { total: number }
    const europe = (await (await request.get('/api/v1/map/places?continent=Europe')).json()) as { total: number }
    await page.goto('/map')
    await mapReady(page)
    await expect(page.getByRole('heading', { name: `${all.total} places in view` })).toBeVisible()

    await page.getByLabel('Continent').selectOption('Europe')
    await expect(page).toHaveURL(/continent=Europe/)
    await expect(page.getByRole('heading', { name: `${europe.total} places in view` })).toBeVisible()
    await expect(page.getByRole('list', { name: 'Places in view' }).getByRole('listitem')).toHaveCount(europe.total)

    await page.getByRole('list', { name: 'Places in view' }).getByRole('button', { name: /^Lisbon/ }).click()
    const panel = page.getByRole('region', { name: 'Selected place' })
    await expect(panel).toContainText('Portugal')
    await panel.getByRole('button', { name: 'What’s near' }).click()
    const near = page.getByRole('list', { name: 'Near the centre' })
    await expect(near.getByRole('link', { name: 'Lisbon' })).toBeVisible()
    await panel.getByRole('link', { name: 'Open Lisbon' }).click()
    await expect(page).toHaveURL(/\/destinations\/lisbon$/)
  })

  test('the map payload is small and the map code loads only where a map is shown', async ({ page }) => {
    const chunks: string[] = []
    page.on('request', (r) => {
      if (/\/(AtlasMap|maplibre)-[^/]*\.js$/.test(r.url())) chunks.push(r.url())
    })
    await page.goto('/destinations')
    await expect(page.getByRole('article').first()).toBeVisible()
    expect(chunks, 'map code on a page without a map').toEqual([])

    const response = page.waitForResponse((r) => r.url().includes('/api/v1/map/places'))
    await page.goto('/map')
    const body = await (await response).body()
    expect(body.length, 'map places payload in bytes').toBeLessThan(16 * 1024)
    await mapReady(page)
    expect(chunks).toHaveLength(2)
  })

  test('panning keeps a usable frame rate', async ({ page }, info) => {
    test.skip(isMobile(page.viewportSize()?.width), 'Measured with a mouse drag on the larger viewports.')
    await page.goto('/map')
    await mapReady(page)
    const box = (await page.locator('.maplibregl-canvas').boundingBox())!
    const cx = box.x + box.width / 2
    const cy = box.y + box.height / 2
    await page.evaluate(() => {
      const w = window as unknown as { __frames: number[]; __counting: boolean }
      w.__frames = []
      w.__counting = true
      const tick = (t: number) => {
        w.__frames.push(t)
        if (w.__counting) requestAnimationFrame(tick)
      }
      requestAnimationFrame(tick)
    })
    await page.mouse.move(cx, cy)
    await page.mouse.down()
    for (let i = 1; i <= 60; i++) await page.mouse.move(cx - i * 6, cy + Math.sin(i / 6) * 40)
    await page.mouse.up()
    const frames = await page.evaluate(() => {
      const w = window as unknown as { __frames: number[]; __counting: boolean }
      w.__counting = false
      return w.__frames
    })
    const seconds = (frames.at(-1)! - frames[0]) / 1000
    const fps = (frames.length - 1) / seconds
    const gaps = frames.slice(1).map((t, i) => t - frames[i])
    const worst = Math.max(...gaps)
    info.annotations.push({ type: 'frame rate', description: `${fps.toFixed(1)} fps over ${seconds.toFixed(2)} s, longest frame ${worst.toFixed(0)} ms` })
    expect(fps, 'average frames per second while panning').toBeGreaterThan(30)
    expect(worst, 'longest single frame (ms) while panning').toBeLessThan(250)
  })

  test('a place lists sights nearby, closest first, with a small map', async ({ page }) => {
    await page.goto('/destinations/jaipur')
    const list = page.getByRole('list', { name: 'Sights near Jaipur' })
    await expect(list.getByRole('listitem').first()).toBeVisible()
    const distances = await list.getByRole('listitem').evaluateAll((items) => items.map((li) => li.lastElementChild!.textContent!))
    const km = distances.map((d) => (d.endsWith(' m') ? Number.parseFloat(d) / 1000 : Number.parseFloat(d)))
    expect(km).toEqual([...km].sort((a, b) => a - b))
    await mapReady(page)
    await expect(page.getByText('CC0 1.0. Map data © OpenStreetMap contributors.')).toBeVisible()
  })
})

test.describe('visited and routes', () => {
  test.beforeEach(async ({ page, request }) => {
    const missing = await servicesUp(request)
    test.skip(missing !== null, missing ?? '')
    test.slow()
    await stubBaseMap(page)
  })

  test('a traveller marks places visited and sees them on the bucket list and the map', async ({ page, request }) => {
    const user = await createVerifiedUser(request, 'Map Visitor')
    await signInThroughUi(page, user.email)
    await page.goto('/destinations/jaipur')
    await page.getByRole('button', { name: 'I’ve been here' }).click()
    const dialog = page.getByRole('dialog', { name: 'When did you go to Jaipur?' })
    await dialog.getByLabel('Year').selectOption('2019')
    await dialog.getByRole('button', { name: 'Mark as visited' }).click()
    await expect(dialog).toBeHidden()
    await expect(page.getByRole('button', { name: 'Visited in 2019' })).toHaveAttribute('aria-pressed', 'true')

    await page.goto('/destinations/goa')
    await page.getByRole('button', { name: 'I’ve been here' }).click()
    await page.getByRole('dialog').getByRole('button', { name: 'Mark as visited' }).click()
    await expect(page.getByRole('button', { name: 'Visited', exact: true })).toBeVisible()

    await page.goto('/bucket-list')
    const visited = page.getByRole('region', { name: /Places you’ve been/ })
    await expect(visited.getByRole('article')).toHaveCount(2)
    await expect(visited.getByRole('article').filter({ hasText: 'Jaipur' })).toContainText('2019')

    await page.getByRole('link', { name: 'See them on the map' }).click()
    await mapReady(page)
    await expect(page.getByRole('checkbox', { name: /Visited/ })).toBeChecked()
    await expect(page.getByText('Visited', { exact: true }).locator('xpath=following-sibling::span')).toHaveText('2')

    await page.goto('/destinations/goa')
    await page.getByRole('button', { name: 'Visited', exact: true }).click()
    await page.getByRole('dialog').getByRole('button', { name: 'Remove from visited' }).click()
    await expect(page.getByRole('button', { name: 'I’ve been here' })).toBeVisible()
  })

  test('a collection draws as a route with leg distances', async ({ page, request }) => {
    const user = await createVerifiedUser(request, 'Route Planner')
    await signInThroughUi(page, user.email)
    const { token } = (await (await page.request.get('/api/v1/auth/csrf')).json()) as { token: string }
    const headers = { 'X-XSRF-TOKEN': token }
    const created = await page.request.post('/api/v1/me/collections', { headers, data: { name: 'Rajasthan loop' } })
    expect(created.ok()).toBe(true)
    const { id } = (await created.json()) as { id: string }
    for (const slug of ['delhi', 'jaipur', 'udaipur']) {
      expect((await page.request.put(`/api/v1/me/collections/${id}/places/${slug}`, { headers })).ok()).toBe(true)
    }

    await page.goto(`/bucket-list/${id}`)
    await page.getByRole('link', { name: 'Show the route on the map' }).click()
    await mapReady(page)
    const route = page.getByRole('region', { name: 'Route' })
    await expect(route.getByRole('listitem')).toHaveCount(3)
    await expect(route.getByRole('listitem').nth(0)).toContainText('Delhi')
    await expect(route.getByRole('listitem').nth(1)).toContainText(/\+2[2-5]\d km/)
    await expect(route).toContainText('in straight lines; real journeys are longer.')
    await expect(page.getByLabel('Draw a collection as a route')).toHaveValue(id)
  })
})

for (const theme of ['light', 'dark'] as const) {
  test(`map pages pass axe in ${theme} theme`, async ({ page, request }) => {
    const missing = await servicesUp(request)
    test.skip(missing !== null, missing ?? '')
    test.slow()
    await stubBaseMap(page)
    await page.addInitScript((t) => localStorage.setItem('atlas.theme', t), theme)
    const violations: string[] = []
    const axe = async () => {
      const results = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21aa', 'wcag22aa']).analyze()
      violations.push(...results.violations.map((v) => `${page.url()} ${v.id}: ${v.nodes.length} node(s) — ${v.nodes[0]?.target}`))
    }
    await page.goto('/map')
    await mapReady(page)
    await axe()
    await page.goto('/destinations/kyoto')
    await mapReady(page)
    await axe()

    const user = await createVerifiedUser(request, 'Axe Mapper')
    await signInThroughUi(page, user.email)
    await page.goto('/map?place=jaipur')
    await mapReady(page)
    await expect(page.getByRole('region', { name: 'Selected place' })).toBeVisible()
    await axe()
    await page.goto('/destinations/jaipur')
    await page.getByRole('button', { name: 'I’ve been here' }).click()
    await page.getByRole('dialog').getByLabel('Year').waitFor()
    await axe()
    expect(violations).toEqual([])
  })
}
