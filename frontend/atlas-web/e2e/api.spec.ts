import { expect, test } from './fixtures'

test('settings page shows live service status from the API', async ({ page, request }) => {
  const health = await request.get('/health/ready').catch(() => null)
  test.skip(!health || !health.ok(), 'API is not running (start Atlas.AppHost); this check needs the real backend')

  await page.goto('/settings')
  await expect(page.getByTestId('status-ok')).toBeVisible()
  await expect(page.getByTestId('status-ok')).toContainText('Connected')
})

test.describe('when the API fails', () => {
  test.use({ expectApiErrors: true })

  test('settings page shows a clear error state', async ({ page }) => {
  await page.route('**/api/v1/meta', (route) => route.fulfill({ status: 503, contentType: 'application/problem+json', body: '{"title":"Service Unavailable","status":503}' }))
  await page.goto('/settings')
  await expect(page.getByTestId('status-error')).toBeVisible({ timeout: 15_000 })
  await expect(page.getByTestId('status-error')).toContainText('Can’t reach the Atlas server')
  await expect(page.getByRole('button', { name: 'Check again' })).toBeEnabled()
  })
})
