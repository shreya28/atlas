import AxeBuilder from '@axe-core/playwright'
import type { Page } from '@playwright/test'
import { createVerifiedUser, servicesUp, signInThroughUi } from './accounts'
import { expect as baseExpect, settleTheme, test } from './fixtures'

const expect = baseExpect.configure({ timeout: 15_000 })

const accessible = async (page: Page) => {
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0)
  for (const scheme of ['light', 'dark'] as const) {
    await settleTheme(page, scheme)
    const { violations } = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa']).disableRules('label-content-name-mismatch').analyze()
    expect(violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target).join(' | ')}`)).toEqual([])
  }
}

async function signIn(page: Page) {
  const { email } = await createVerifiedUser(page.request, 'Asha Rao')
  await signInThroughUi(page, email)
  const { token } = (await (await page.request.get('/api/v1/auth/csrf')).json()) as { token: string }
  const headers = { 'X-XSRF-TOKEN': token }
  return {
    trip: async (title: string, startDate: string, endDate: string, places: string[]) => {
      const res = await page.request.post('/api/v1/trips', { headers, data: { title, startDate, endDate, currency: 'INR', places } })
      expect(res.status()).toBe(201)
    },
    visited: async (slug: string, year: number | null) => {
      expect((await page.request.put(`/api/v1/me/visited-places/${slug}`, { headers, data: { year } })).ok()).toBe(true)
    },
  }
}

const figure = (page: Page, label: string) => page.locator('dl > div').filter({ has: page.getByText(label, { exact: true }) }).locator('dd')

test.describe('statistics', () => {
  test.beforeEach(async ({ request }) => {
    const down = await servicesUp(request)
    test.skip(!!down, down ?? '')
  })

  test('someone new is told what counts, not shown empty charts', async ({ page }) => {
    await signIn(page)
    await page.goto('/stats')
    await expect(page.getByText('Nothing to count yet')).toBeVisible()
    await expect(page.getByRole('link', { name: 'Add a trip' })).toBeVisible()
    await expect(page.locator('figure')).toHaveCount(0)
    await accessible(page)
    await page.goto('/achievements')
    await expect(page.getByText('None reached yet.')).toBeVisible()
    await accessible(page)
  })

  test('counts finished trips, and each year has its own page', async ({ page }) => {
    const add = await signIn(page)
    await add.trip('Monsoon in Goa', '2023-07-01', '2023-07-05', ['goa'])
    await add.trip('Two cities', '2025-01-10', '2025-01-16', ['jaipur', 'kyoto'])
    await add.trip('Still to come', '2090-01-10', '2090-01-16', ['goa'])
    await add.visited('jaipur', 2019)

    await page.goto('/stats')
    await expect(figure(page, 'Trips')).toHaveText('2')
    await expect(figure(page, 'Days away')).toHaveText('12')
    await expect(figure(page, 'Countries')).toHaveText('2')
    await expect(figure(page, 'Places')).toHaveText('3')
    await expect(page.getByText('Still to come')).toHaveCount(0)
    await expect(page.getByRole('row', { name: /^India/ })).toContainText('2019')

    const byYear = page.getByRole('region', { name: 'Year by year' })
    await byYear.getByText('Show as a table').click()
    await expect(byYear.getByRole('row', { name: '2024 0 days' })).toBeVisible()
    await expect(byYear.getByRole('row', { name: '2025 7 days' })).toBeVisible()
    await byYear.getByRole('radio', { name: 'Trips' }).check()
    await expect(byYear.getByRole('row', { name: '2023 1 trip' })).toBeVisible()
    await page.getByText('How this is counted').click()
    await accessible(page)

    await page.getByRole('link', { name: '2025 in review' }).click()
    await expect(page).toHaveURL(/\/stats\/2025$/)
    await expect(page.getByRole('heading', { level: 1, name: 'Your 2025 in travel' })).toBeVisible()
    await expect(page.getByText('You finished 1 trip and were away for 7 days.')).toBeVisible()
    await expect(page.getByRole('region', { name: 'New to you' })).toContainText('Japan')
    await expect(page.getByRole('region', { name: 'New to you' })).not.toContainText('India')
    await accessible(page)
    await page.getByRole('navigation', { name: 'Other years' }).getByRole('link', { name: '2023' }).click()
    await expect(page.getByRole('link', { name: 'Monsoon in Goa' })).toBeVisible()
    await expect(page.getByRole('region', { name: 'Achievements' })).toContainText('First trip')
  })

  test('achievements show when they were reached and how far the others are', async ({ page }) => {
    const add = await signIn(page)
    await add.trip('Monsoon in Goa', '2023-07-01', '2023-07-05', ['goa'])
    await page.goto('/achievements')
    const item = (title: string) => page.getByRole('listitem').filter({ has: page.getByRole('heading', { name: title, exact: true }) })
    await expect(item('First trip')).toContainText('Reached in 2023')
    await expect(item('Five trips')).toContainText('1 of 5')
    await expect(item('A month away')).toContainText('5 of 30')
    await accessible(page)
  })

  test('a year without travels says so', async ({ page }) => {
    await signIn(page)
    await page.goto('/stats/2011')
    await expect(page.getByText('Nothing from this year')).toBeVisible()
    await page.getByRole('link', { name: 'Travel statistics' }).first().click()
    await expect(page).toHaveURL(/\/stats$/)
  })

  test.describe('when it can’t be loaded', () => {
    test.use({ expectApiErrors: true })
    test('says so and tries again', async ({ page }) => {
      await signIn(page)
      let broken = true
      await page.route('**/api/v1/statistics', (r) => (broken ? r.fulfill({ status: 500, json: { title: 'Broken' } }) : r.continue()))
      await page.goto('/stats')
      await expect(page.getByText('Your statistics couldn’t be loaded')).toBeVisible()
      broken = false
      await page.getByRole('button', { name: /try again/i }).click()
      await expect(page.getByText('Nothing to count yet')).toBeVisible()
    })
  })
})
