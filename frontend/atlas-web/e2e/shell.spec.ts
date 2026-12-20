import { accountPaths, navigation } from '../src/app/navigation'
import { apiUp, createVerifiedUser, servicesUp, signInThroughUi } from './accounts'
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
      const needsAccount = accountPaths.has(item.path)
      test(`${item.label} page ${needsAccount ? 'asks guests to sign in' : 'opens with its own heading'}`, async ({ page, request }) => {
        await page.goto(item.path)
        if (needsAccount && !(await apiUp(request))) {
          // Without the API nobody can tell who is signed in: the page says so instead of guessing.
          await expect(page.getByRole('alert')).toContainText('Can’t check whether you’re signed in')
        } else if (needsAccount) {
          await expect(page).toHaveURL(new RegExp(`/sign-in\\?next=${encodeURIComponent(item.path)}$`))
          await expect(page.getByRole('heading', { level: 1, name: 'Sign in' })).toBeVisible()
        } else {
          await expect(page.getByRole('heading', { level: 1, name: item.label })).toBeVisible()
        }
        const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)
        expect(overflow).toBeLessThanOrEqual(0)
      })
    }
  }

  test('every sidebar link routes correctly for a signed-in traveller', async ({ page, request, viewport }) => {
    test.skip(isMobile(viewport?.width), 'Sidebar is desktop-only; the drawer is tested separately')
    const missing = await servicesUp(request)
    test.skip(missing !== null, missing ?? '')
    test.slow()
    const user = await createVerifiedUser(request, 'Sidebar Check')
    await signInThroughUi(page, user.email)
    const nav = page.getByRole('navigation', { name: 'Main' })
    for (const item of navigation.flatMap((g) => g.items)) {
      await nav.getByRole('link', { name: item.label, exact: true }).click()
      await expect(page).toHaveURL(new RegExp(`${item.path}$`))
      // The profile page is headed with the person's own name.
      const heading = item.path === '/profile' ? user.displayName : item.label
      await expect(page.getByRole('heading', { level: 1, name: heading })).toBeVisible()
    }
  })

  test('mobile drawer opens, navigates and closes', async ({ page, viewport }) => {
    test.skip(!isMobile(viewport?.width), 'Drawer only exists below the lg breakpoint')
    await page.goto('/discover')
    await page.getByRole('button', { name: 'Open menu' }).click()
    const drawer = page.getByRole('dialog')
    await drawer.getByRole('link', { name: 'Travel guides' }).click()
    await expect(page).toHaveURL(/\/guides$/)
    await expect(drawer).toBeHidden()
  })

  test('mobile tab bar is visible on small screens only', async ({ page, viewport }) => {
    await page.goto('/discover')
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
  test('global search finds a page and opens it with the keyboard', async ({ page, request }) => {
    await page.goto('/discover')
    await page.getByRole('button', { name: 'Search Atlas' }).click()
    await page.getByPlaceholder('Search pages in Atlas').fill('budget')
    await expect(page.getByRole('option').first()).toContainText('Budget & expenses')
    await page.keyboard.press('Enter')
    // Budgets hold a person's own data, so a guest is asked to sign in on the way
    // (or told the sign-in check failed, when the API is down).
    if (await apiUp(request)) await expect(page).toHaveURL(/\/sign-in\?next=%2Fbudget$/)
    else await expect(page.getByRole('alert')).toContainText('Can’t check whether you’re signed in')
  })

  test('Ctrl+K opens search and Escape closes it', async ({ page }) => {
    await page.goto('/discover')
    await expect(page.getByRole('heading', { level: 1, name: 'Discover' })).toBeVisible()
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
