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

test.describe('AI dashboard', () => {
  test.beforeEach(async ({ request }) => {
    const down = await servicesUp(request)
    test.skip(!!down, down ?? '')
  })

  test('does not exist for anybody else', async ({ page }) => {
    const { email } = await createVerifiedUser(page.request, 'Asha Rao')
    await signInThroughUi(page, email)
    await page.goto('/admin/ai')
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
    await expect(page.getByRole('heading', { name: 'AI use' })).toHaveCount(0)
    await page.getByRole('button', { name: /Account menu/ }).click()
    await expect(page.getByRole('menuitem', { name: 'Settings' })).toBeVisible()
    await expect(page.getByRole('menuitem', { name: 'AI use' })).toHaveCount(0)
  })

  test('shows an admin the server’s figures, narrowed by the filters', async ({ page }) => {
    test.skip(!process.env.ADMIN_EMAIL, 'Needs an account that an operator made an admin (ADMIN_EMAIL)')
    test.setTimeout(90_000)
    await signInThroughUi(page, process.env.ADMIN_EMAIL!)
    await page.getByRole('button', { name: /Account menu/ }).click()
    await page.getByRole('menuitem', { name: 'AI use' }).click()
    await expect(page.getByRole('heading', { name: 'AI use' })).toBeVisible()
    await page.getByLabel('Period').selectOption('30')
    await expect(page).toHaveURL(/days=30/)

    const { totals, models } = (await (await page.request.get('/api/v1/admin/ai/usage?days=30')).json()) as { totals: { requests: number }; models: { provider: string; model: string }[] }
    test.skip(totals.requests === 0, 'No AI request was recorded in the last 30 days')
    const requests = page.getByLabel('Totals').locator('div').filter({ hasText: 'Requests' }).locator('dd')
    await expect(requests).toHaveText(new Intl.NumberFormat('en-IN').format(totals.requests))
    await expect(page.getByRole('region', { name: 'By model' }).locator('tbody tr')).toHaveCount(models.length)
    await accessible(page)

    await page.getByLabel('Used for').selectOption('classify.report')
    await expect(page.getByText('No AI requests in this period')).toBeVisible()
    await accessible(page)
  })
})
