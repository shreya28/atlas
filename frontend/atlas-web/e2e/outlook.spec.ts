import AxeBuilder from '@axe-core/playwright'
import type { Page } from '@playwright/test'
import { createVerifiedUser, servicesUp, signInThroughUi } from './accounts'
import { expect as baseExpect, settleTheme, test } from './fixtures'

const expect = baseExpect.configure({ timeout: 15_000 })

const day = (n: number) => new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Kolkata' }).format(Date.now() + n * 86_400_000)
const hoursAgo = (h: number) => new Date(Date.now() - h * 3_600_000).toISOString()

/** A made-up forecast that starts yesterday, as a stored one does after midnight. */
const weather = (state: string, retrievedAt: string | null) => ({
  state,
  retrievedAt,
  timeZone: retrievedAt && 'Asia/Kolkata',
  days: retrievedAt
    ? Array.from({ length: 16 }, (_, i) => ({ date: day(i - 1), code: [0, 2, 61, 95][i % 4], maxC: 31.4, minC: 19.6, rainMm: 0, rainChance: i === 5 ? null : i * 6, windKmh: 12, sunrise: '06:56:00', sunset: '18:09:00' }))
    : [],
})

const advice = [
  { source: 'Ministry of External Affairs, India', writtenFor: 'Indian citizens', url: 'https://www.mea.gov.in/travel-advisories', updatedAt: null },
  { source: 'UK Foreign, Commonwealth & Development Office', writtenFor: 'British nationals', url: 'https://www.gov.uk/foreign-travel-advice/japan', updatedAt: '2026-12-19T08:06:07Z' },
]

const place = (slug: string, name: string, w: object) => ({ slug, name, countryName: 'Japan', bestMonths: [3, 4, 10, 11], weather: w, advice })

const answer = (page: Page, body: object) => page.route('**/api/v1/outlook?**', (r) => r.fulfill({ json: { legs: [], ...body } }))

const accessible = async (page: Page) => {
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0)
  for (const scheme of ['light', 'dark'] as const) {
    await settleTheme(page, scheme)
    const { violations } = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa']).disableRules('label-content-name-mismatch').analyze()
    expect(violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target).join(' | ')}`)).toEqual([])
  }
}

test.describe('travel intelligence', () => {
  test.beforeEach(async ({ request }) => {
    const down = await servicesUp(request)
    test.skip(!!down, down ?? '')
  })

  test('a place shows the days ahead, official advice and where it all comes from', async ({ page }) => {
    await answer(page, { places: [place('kyoto', 'Kyoto', weather('current', hoursAgo(1)))] })
    await page.goto('/destinations/kyoto')
    const list = page.getByRole('list', { name: 'Forecast for Kyoto' })
    await expect(list.getByRole('listitem')).toHaveCount(7)
    await expect(list.getByRole('listitem').first(), 'yesterday is over').toContainText('Partly cloudy')
    await expect(list.getByRole('listitem').first()).toContainText('20° to 31°')
    await page.getByRole('button', { name: 'Show 15 days' }).click()
    await expect(list.getByRole('listitem')).toHaveCount(15)
    await expect(page.getByRole('link', { name: /Weather data by Open-Meteo.com/ })).toHaveAttribute('href', 'https://open-meteo.com/')
    await expect(page.getByText('updated 1 hour ago')).toBeVisible()
    const links = page.getByRole('list', { name: 'Official travel advice about Japan' })
    await expect(links).toContainText('Written for British nationals. Last changed on 19 Dec 2026.')
    await expect(page.getByText('People here pay in JPY.')).toBeVisible()
    await accessible(page)
  })

  test('an old forecast says so, and none at all does no harm to the page', async ({ page }) => {
    await answer(page, { places: [place('kyoto', 'Kyoto', weather('old', hoursAgo(9)))] })
    await page.goto('/destinations/kyoto')
    await expect(page.getByText(/This forecast is from 9 hours ago\. A newer one couldn’t be loaded/)).toBeVisible()
    await expect(page.getByRole('list', { name: 'Forecast for Kyoto' })).toBeVisible()
    await accessible(page)
    await answer(page, { places: [place('kyoto', 'Kyoto', weather('unavailable', null))] })
    await page.reload()
    await expect(page.getByText('The forecast isn’t available right now.')).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Things to see nearby' })).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Official travel advice' })).toBeVisible()
  })

  test('a trip has a page for before you go', async ({ page }) => {
    const { email } = await createVerifiedUser(page.request, 'Asha Rao')
    await signInThroughUi(page, email)
    const { token } = (await (await page.request.get('/api/v1/auth/csrf')).json()) as { token: string }
    const make = async (title: string, from: number, places: string[]) => {
      const res = await page.request.post('/api/v1/trips', { headers: { 'X-XSRF-TOKEN': token }, data: { title, startDate: day(from), endDate: day(from + 3), currency: 'INR', places } })
      expect(res.status()).toBe(201)
      return ((await res.json()) as { id: string }).id
    }
    const soon = await make('Kyoto and Tokyo', 2, ['kyoto', 'tokyo'])
    const later = await make('Kyoto next season', 60, ['kyoto'])
    const empty = await make('Somewhere', 60, [])

    await answer(page, {
      places: [place('kyoto', 'Kyoto', weather('current', hoursAgo(1))), place('tokyo', 'Tokyo', weather('current', hoursAgo(1)))],
      legs: [{ from: 'kyoto', to: 'tokyo', distanceKm: 372.4, byRoad: { from: 6, to: 12.5 }, byAir: { from: 0.5, to: 1 } }],
    })
    await page.goto(`/trips/${soon}`)
    await page.getByRole('link', { name: 'Before you go' }).click()
    await expect(page).toHaveURL(/tab=outlook/)
    await expect(page.getByRole('list', { name: 'Forecast for Kyoto' }).getByRole('listitem')).toHaveCount(4)
    await expect(page.getByRole('list', { name: 'Between places' })).toContainText('Kyoto to Tokyo370 km, 6 to 12½ hours by road, ½ to 1 hour in the air')
    await expect(page.getByRole('list', { name: 'Official travel advice about Japan' }), 'once for the country').toHaveCount(1)
    await accessible(page)

    await page.goto(`/trips/${later}?tab=outlook`)
    await expect(page.getByText(/It’s too early for a forecast\. Look again from/)).toBeVisible()
    await page.goto(`/trips/${empty}?tab=outlook`)
    await expect(page.getByText('Add a place to see what to expect')).toBeVisible()
  })

  test('money is converted at the dated reference rate', async ({ page }) => {
    const { email } = await createVerifiedUser(page.request, 'Asha Rao')
    await signInThroughUi(page, email)
    await answer(page, { places: [place('kyoto', 'Kyoto', weather('off', null))] })
    await page.route('**/api/v1/exchange-rates?**', (r) => r.fulfill({ json: { from: 'INR', to: 'JPY', rate: 1.72, date: '2026-12-22', source: 'European Central Bank' } }))
    await page.goto('/destinations/kyoto')
    await expect(page.getByText('Forecasts aren’t switched on in this version of Atlas.')).toBeVisible()
    const amount = page.getByLabel('Amount in INR')
    await expect(page.getByText(/1,720$/)).toBeVisible()
    await amount.fill('25,000.50')
    await expect(page.getByText(/43,001/)).toBeVisible()
    await expect(page.getByText(/reference rate of 22 Dec 2026/)).toBeVisible()
    await amount.fill('lots')
    await expect(page.getByText('Enter an amount, like 1,000.')).toBeVisible()
  })
})

test.describe('travel intelligence that fails to load', () => {
  test.use({ expectApiErrors: true })
  test('says so and offers a retry', async ({ page, request }) => {
    const down = await servicesUp(request)
    test.skip(!!down, down ?? '')
    let fail = true
    await page.route('**/api/v1/outlook?**', (r) => (fail ? r.fulfill({ status: 500, json: {} }) : r.fulfill({ json: { legs: [], places: [place('kyoto', 'Kyoto', weather('current', hoursAgo(1)))] } })))
    await page.goto('/destinations/kyoto')
    const alert = page.getByRole('alert').filter({ hasText: 'The forecast couldn’t be loaded' })
    await expect(alert).toBeVisible({ timeout: 30_000 })
    fail = false
    await alert.getByRole('button', { name: 'Try again' }).click()
    await expect(page.getByRole('list', { name: 'Forecast for Kyoto' })).toBeVisible()
  })
})
