import { navigation } from '../src/app/navigation'
import { expect, isMobile, test } from './fixtures'

test.describe('landing page', () => {
  test('shows the tagline and leads into the app', async ({ page }) => {
    await page.goto('/')
    await expect(page.getByRole('heading', { level: 1 })).toContainText('Your world.')
    await page.getByRole('link', { name: 'Start exploring' }).click()
    await expect(page).toHaveURL(/\/discover$/)
    await expect(page.getByRole('heading', { level: 1, name: 'Discover' })).toBeVisible()
  })

  test('has no horizontal overflow', async ({ page }) => {
    await page.goto('/')
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)
    expect(overflow).toBeLessThanOrEqual(0)
  })
})

test.describe('navigation', () => {
  for (const group of navigation) {
    for (const item of group.items) {
      test(`${item.label} page opens with its own heading`, async ({ page }) => {
        await page.goto(item.path)
        await expect(page.getByRole('heading', { level: 1, name: item.label })).toBeVisible()
        const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)
        expect(overflow).toBeLessThanOrEqual(0)
      })
    }
  }

  test('every sidebar link routes correctly', async ({ page, viewport }) => {
    test.skip(isMobile(viewport?.width), 'Sidebar is desktop-only; the drawer is tested separately')
    await page.goto('/discover')
    const nav = page.getByRole('navigation', { name: 'Main' })
    for (const item of navigation.flatMap((g) => g.items)) {
      await nav.getByRole('link', { name: item.label, exact: true }).click()
      await expect(page).toHaveURL(new RegExp(`${item.path}$`))
      await expect(page.getByRole('heading', { level: 1, name: item.label })).toBeVisible()
    }
  })

  test('mobile drawer opens, navigates and closes', async ({ page, viewport }) => {
    test.skip(!isMobile(viewport?.width), 'Drawer only exists below the lg breakpoint')
    await page.goto('/discover')
    await page.getByRole('button', { name: 'Open menu' }).click()
    const drawer = page.getByRole('dialog')
    await drawer.getByRole('link', { name: 'Budget & expenses' }).click()
    await expect(page).toHaveURL(/\/budget$/)
    await expect(drawer).toBeHidden()
  })

  test('mobile tab bar is visible on small screens only', async ({ page, viewport }) => {
    await page.goto('/trips')
    const bar = page.getByRole('navigation', { name: 'Quick' })
    if (isMobile(viewport?.width)) await expect(bar).toBeVisible()
    else await expect(bar).toBeHidden()
  })

  test('unknown address shows the not-found page', async ({ page }) => {
    await page.goto('/nowhere-at-all')
    await expect(page.getByText('Off the map')).toBeVisible()
  })
})

test.describe('header', () => {
  test('global search finds a page and opens it with the keyboard', async ({ page }) => {
    await page.goto('/discover')
    await page.getByRole('button', { name: 'Search Atlas' }).click()
    await page.getByPlaceholder('Search pages in Atlas').fill('budget')
    await expect(page.getByRole('option').first()).toContainText('Budget & expenses')
    await page.keyboard.press('Enter')
    await expect(page).toHaveURL(/\/budget$/)
  })

  test('Ctrl+K opens search and Escape closes it', async ({ page }) => {
    await page.goto('/trips')
    await expect(page.getByRole('heading', { level: 1, name: 'My trips' })).toBeVisible()
    await page.keyboard.press('Control+k')
    await expect(page.getByPlaceholder('Search pages in Atlas')).toBeVisible()
    await page.keyboard.press('Escape')
    await expect(page.getByPlaceholder('Search pages in Atlas')).toBeHidden()
  })

  test('notifications show the empty state', async ({ page }) => {
    await page.goto('/discover')
    await page.getByRole('button', { name: 'Notifications' }).click()
    await expect(page.getByText('You’re all caught up')).toBeVisible()
  })

  test('profile menu links to settings', async ({ page }) => {
    await page.goto('/discover')
    await page.getByRole('button', { name: 'Account and appearance' }).click()
    await page.getByRole('menuitem', { name: 'Settings' }).click()
    await expect(page).toHaveURL(/\/settings$/)
  })
})
