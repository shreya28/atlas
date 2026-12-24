import AxeBuilder from '@axe-core/playwright'
import { createVerifiedUser, mailLink, newEmail, PASSWORD, servicesUp, signInThroughUi, tinyPng } from './accounts'
import { expect as baseExpect, test } from './fixtures'

// Account steps wait on password hashing, which is slow by design and slower still on a busy test machine.
const expect = baseExpect.configure({ timeout: 15_000 })

test.beforeEach(async ({ request }) => {
  const missing = await servicesUp(request)
  test.skip(missing !== null, missing ?? '')
  // Each journey waits on real emails and password hashing; under a fully parallel run that takes a while.
  test.slow()
})

test('a new traveller signs up, confirms by email, builds a public profile and signs out', async ({ page }) => {
  const email = newEmail()
  const handle = `e2e_${crypto.randomUUID().replaceAll('-', '').slice(0, 10)}`

  await page.goto('/sign-up')
  await page.getByLabel('Your name').fill('Meera Iyer')
  await page.getByLabel('Email').fill(email)
  await page.getByLabel('Password').fill(PASSWORD)
  await page.getByRole('checkbox', { name: /I agree/ }).check()
  await page.getByRole('button', { name: 'Create account' }).click()

  await expect(page.getByRole('heading', { name: 'Check your email' })).toBeVisible()
  await expect(page.getByText(email)).toBeVisible()
  expect(page.url()).not.toContain(encodeURIComponent(email))

  await page.goto(await mailLink(email, 'Confirm your email'))
  await expect(page.getByRole('heading', { name: 'Email confirmed' })).toBeVisible()
  await page.getByRole('main').getByRole('link', { name: 'Sign in' }).click()
  await signInThroughUi(page, email)

  await page.goto('/profile')
  await expect(page.getByRole('heading', { level: 1, name: 'Meera Iyer' })).toBeVisible()
  await page.getByLabel('Profile address', { exact: true }).fill(handle)
  await page.getByLabel('Bio', { exact: true }).fill('Trains, tea and long walks.')
  await page.getByLabel('Home city', { exact: true }).fill('Chennai')
  await page.getByText('Public', { exact: true }).click()
  await page.getByRole('button', { name: 'Save profile' }).click()
  await expect(page.getByText('Profile saved.')).toBeVisible()

  await page.getByTestId('avatar-input').setInputFiles({ name: 'me.png', mimeType: 'image/png', buffer: tinyPng })
  await expect(page.getByRole('button', { name: 'Remove photo' })).toBeVisible()

  await page.getByRole('link', { name: 'See it as others do' }).click()
  await expect(page).toHaveURL(new RegExp(`/u/${handle}$`))
  await expect(page.getByRole('heading', { level: 1, name: 'Meera Iyer' })).toBeVisible()
  await expect(page.getByText('Chennai')).toBeVisible()

  await page.getByRole('button', { name: 'Account menu for Meera Iyer' }).click()
  await page.getByRole('menuitem', { name: 'Sign out' }).click()
  await expect(page).toHaveURL(/\/$/)

  await page.goto('/profile')
  await expect(page).toHaveURL(/\/sign-in\?next=%2Fprofile$/)
})

test('guests are asked to sign in, then taken where they were going', async ({ page, request }) => {
  const user = await createVerifiedUser(request)
  await page.goto('/trips')
  await expect(page).toHaveURL(/\/sign-in\?next=%2Ftrips$/)
  await page.getByLabel('Email').fill(user.email)
  await page.getByLabel('Password').fill(PASSWORD)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page).toHaveURL(/\/trips$/)
  await expect(page.getByRole('heading', { level: 1, name: 'My trips' })).toBeVisible()
})

test('a forgotten password is reset through the emailed link', async ({ page, request }) => {
  const user = await createVerifiedUser(request)
  await page.goto('/sign-in')
  await page.getByRole('link', { name: 'Forgot your password?' }).click()
  // The sign-in page has a box called Email too.
  await expect(page.getByRole('heading', { level: 1, name: 'Reset your password' })).toBeVisible()
  await page.getByLabel('Email').fill(user.email)
  await page.getByRole('button', { name: 'Send reset link' }).click()
  await expect(page.getByText('a reset link is on its way')).toBeVisible()

  await page.goto(await mailLink(user.email, 'Reset your Atlas password'))
  await page.getByLabel('New password').fill('monsoon over the western ghats')
  await page.getByLabel('Type it again').fill('monsoon over the western ghats')
  await page.getByRole('button', { name: 'Save new password' }).click()
  await expect(page.getByText('Password changed. Sign in with your new password.')).toBeVisible()

  await page.getByLabel('Email').fill(user.email)
  await page.getByLabel('Password').fill('monsoon over the western ghats')
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page).toHaveURL(/\/discover$/)
})

test('preferences are saved, and the account can be deleted', async ({ page, request }) => {
  const user = await createVerifiedUser(request)
  await signInThroughUi(page, user.email)

  await page.goto('/settings')
  await page.getByLabel('Currency').selectOption('INR')
  await page.getByText('Miles', { exact: true }).click()
  await page.getByText('Food and drink').click()
  await page.getByRole('button', { name: 'Save preferences' }).click()
  await expect(page.getByText('Preferences saved.')).toBeVisible()
  await page.reload()
  await expect(page.getByLabel('Currency')).toHaveValue('INR')

  const download = page.waitForEvent('download')
  await page.getByRole('link', { name: 'Download my data' }).click()
  expect((await download).suggestedFilename()).toBe('atlas-my-data.json')

  await page.getByRole('button', { name: 'Delete account' }).click()
  const dialog = page.getByRole('dialog', { name: 'Delete your account?' })
  await dialog.getByLabel('Your password').fill(PASSWORD)
  await dialog.getByRole('button', { name: 'Delete my account' }).click()
  await expect(page).toHaveURL(/\/sign-in$/)
  await expect(page.getByText('Your account and everything in it have been deleted.')).toBeVisible()
})

test.describe('when the server says no', () => {
  test.use({ expectApiErrors: true })

  test('a wrong password gets a clear message, not a hint about which part was wrong', async ({ page, request }) => {
    const user = await createVerifiedUser(request)
    await page.goto('/sign-in')
    await page.getByLabel('Email').fill(user.email)
    await page.getByLabel('Password').fill('not the password at all')
    await page.getByRole('button', { name: 'Sign in' }).click()
    await expect(page.getByRole('alert')).toHaveText('That email and password don’t match an account.')
  })

  test('a wrong current password is shown on that field', async ({ page, request }) => {
    const user = await createVerifiedUser(request)
    await signInThroughUi(page, user.email)
    await page.goto('/settings')
    await page.getByLabel('Current password').fill('not my password')
    await page.getByLabel('New password').fill('a perfectly fine new one')
    await page.getByLabel('Type it again').fill('a perfectly fine new one')
    await page.getByRole('button', { name: 'Change password' }).click()
    await expect(page.getByText('That isn’t your current password.')).toBeVisible()
  })

  test('a private or unknown profile address shows not found', async ({ page }) => {
    await page.goto('/u/nobody_here_e2e')
    await expect(page.getByRole('heading', { name: 'There’s no public profile at this address' })).toBeVisible()
  })
})

for (const theme of ['light', 'dark'] as const) {
  test(`account pages pass axe in ${theme} theme`, async ({ page, request }) => {
    await page.addInitScript((t) => localStorage.setItem('atlas.theme', t), theme)
    const axe = async () => {
      const results = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21aa', 'wcag22aa']).analyze()
      return results.violations.map((v) => `${page.url()} ${v.id}: ${v.nodes.length} node(s) — ${v.nodes[0]?.target}`)
    }

    const violations: string[] = []
    for (const path of ['/sign-in', '/sign-up', '/forgot-password', '/privacy']) {
      await page.goto(path)
      await page.getByRole('heading', { level: 1 }).waitFor()
      violations.push(...(await axe()))
    }

    const user = await createVerifiedUser(request, 'Axe Check')
    await signInThroughUi(page, user.email)
    for (const path of ['/profile', '/settings']) {
      await page.goto(path)
      await page.getByRole('heading', { level: 1 }).waitFor()
      violations.push(...(await axe()))
    }
    expect(violations).toEqual([])
  })
}
