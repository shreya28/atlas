import { expect, test } from './fixtures'

test('dark theme applies, persists across reloads, and changes the palette', async ({ page }) => {
  await page.goto('/settings')
  const bg = () => page.evaluate(() => getComputedStyle(document.body).backgroundColor)
  await page.getByRole('radio', { name: /Light/ }).click()
  const light = await bg()

  await page.getByRole('radio', { name: /Dark/ }).click()
  await expect(page.locator('html')).toHaveClass(/dark/)
  const dark = await bg()
  expect(dark).not.toBe(light)

  await page.reload()
  await expect(page.locator('html')).toHaveClass(/dark/)
  await expect(page.getByRole('radio', { name: /Dark/ })).toHaveAttribute('aria-checked', 'true')
})

test('profile menu theme choice works', async ({ page }) => {
  await page.goto('/discover')
  await page.getByRole('button', { name: 'Account and appearance' }).click()
  await page.getByRole('menuitemradio', { name: 'Dark' }).click()
  await expect(page.locator('html')).toHaveClass(/dark/)
})
