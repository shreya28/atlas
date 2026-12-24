import AxeBuilder from '@axe-core/playwright'
import type { Page } from '@playwright/test'
import { createVerifiedUser, servicesUp, signInThroughUi, tinyPng } from './accounts'
import { expect as baseExpect, test } from './fixtures'

const expect = baseExpect.configure({ timeout: 15_000 })

/** A date `days` from today on the device calendar, as YYYY-MM-DD. */
function fromToday(days: number) {
  const d = new Date()
  d.setDate(d.getDate() + days)
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
}

async function signedIn(page: Page, request: Parameters<typeof createVerifiedUser>[0], name = 'Trip Tester') {
  const user = await createVerifiedUser(request, name)
  await signInThroughUi(page, user.email)
  return user
}

/** Creates a trip through the form and lands on its page. */
async function createTrip(page: Page, title: string, start = fromToday(20), end = fromToday(22)) {
  await page.goto('/trips/new')
  await page.getByLabel('Trip name').fill(title)
  await page.getByLabel('First day').fill(start)
  await page.getByLabel('Last day').fill(end)
  await page.getByRole('button', { name: 'Create trip' }).click()
  await expect(page.getByRole('heading', { level: 1, name: title })).toBeVisible()
  await expect(page).toHaveURL(/\/trips\/[0-9a-f-]{36}$/)
}

test.describe('my trips', () => {
  test.beforeEach(async ({ request }) => {
    const missing = await servicesUp(request)
    test.skip(missing !== null, missing ?? '')
  })

  test('signed-out visitors are sent to sign in', async ({ page }) => {
    await page.goto('/trips')
    await expect(page).toHaveURL(/\/sign-in/)
  })

  test('an empty account invites the first trip, and past trips explain themselves', async ({ page, request }) => {
    await signedIn(page, request)
    await page.goto('/trips')
    await expect(page.getByRole('heading', { level: 1, name: 'My trips' })).toBeVisible()
    await expect(page.getByText('No trips coming up')).toBeVisible()
    await page.getByRole('link', { name: 'Past' }).click()
    await expect(page).toHaveURL(/when=past/)
    await expect(page.getByText('No past trips yet')).toBeVisible()
  })

  test('plan a trip from a destination, day by day', async ({ page, request }) => {
    test.slow()
    await signedIn(page, request)
    await page.goto('/destinations/jaipur')
    await page.getByRole('link', { name: 'Plan a trip here' }).click()
    await expect(page.getByLabel('Trip name')).toHaveValue('Trip to Jaipur')
    await expect(page.getByRole('list', { name: 'Places on this trip' })).toContainText('Jaipur')
    await page.getByLabel('First day').fill(fromToday(10))
    await page.getByLabel('Last day').fill(fromToday(12))
    await expect(page.getByText('3 days')).toBeVisible()
    await page.getByRole('button', { name: 'Create trip' }).click()

    await expect(page.getByRole('heading', { level: 1, name: 'Trip to Jaipur' })).toBeVisible()
    await expect(page.getByText('Starts in 10 days')).toBeVisible()
    await expect(page.getByRole('list', { name: 'Places on the route' })).toContainText('Jaipur')
    await expect(page.getByRole('list', { name: 'Days' }).getByRole('listitem').filter({ has: page.getByRole('article') })).toHaveCount(3)

    // Two plans on day 1, then swap them.
    const day1 = page.getByRole('article', { name: /^Day 1,/ })
    for (const [title, time, cost] of [
      ['Amber Fort', '09:00', '500'],
      ['Lunch at the old city', '13:00', '800'],
    ]) {
      await day1.getByRole('button', { name: /Add a plan to/ }).click()
      const dialog = page.getByRole('dialog', { name: 'Add a plan' })
      await dialog.getByLabel('What').fill(title)
      await dialog.getByLabel('From').fill(time)
      await dialog.getByLabel(/Estimated cost/).fill(cost)
      await dialog.getByRole('button', { name: 'Add plan' }).click()
      await expect(dialog).toBeHidden()
    }
    const plans = page.getByRole('list', { name: 'Plans for day 1' })
    await expect(plans.getByRole('listitem')).toHaveCount(2)
    await expect(page.getByText(/Estimated cost of plans: ₹1,300/)).toBeVisible()
    await plans.getByRole('button', { name: 'Move Lunch at the old city earlier' }).click()
    await expect(plans.getByRole('listitem').first()).toContainText('Lunch at the old city')

    // Move a plan to day 2 by editing it.
    await plans.getByRole('button', { name: 'Edit Amber Fort' }).click()
    const edit = page.getByRole('dialog', { name: 'Edit plan' })
    await edit.getByLabel('Day').selectOption({ index: 1 })
    await edit.getByRole('button', { name: 'Save changes' }).click()
    await expect(edit).toBeHidden()
    await expect(page.getByRole('list', { name: 'Plans for day 2' })).toContainText('Amber Fort')
    await expect(plans.getByRole('listitem')).toHaveCount(1)

    // Name a day.
    await day1.getByRole('button', { name: 'Name or add notes to day 1' }).click()
    await page.getByRole('dialog').getByLabel('Name for the day').fill('Arrival')
    await page.getByRole('dialog').getByRole('button', { name: 'Save' }).click()
    await expect(day1).toContainText('Arrival')

    // A custom place on the route, then reorder it first.
    await page.getByLabel('Or type a place').fill('Grandma’s house')
    await page.getByRole('button', { name: 'Add', exact: true }).last().click()
    const route = page.getByRole('list', { name: 'Places on the route' })
    await expect(route.getByRole('listitem')).toHaveCount(2)
    await route.getByRole('button', { name: 'Move Grandma’s house earlier' }).click()
    await expect(route.getByRole('listitem').first()).toContainText('Grandma’s house')

    // It shows in the list of upcoming trips.
    await page.getByRole('link', { name: 'My trips' }).first().click()
    const card = page.getByRole('list', { name: 'Upcoming trips' }).getByRole('listitem')
    await expect(card).toHaveCount(1)
    await expect(card).toContainText('Trip to Jaipur')
    await expect(card).toContainText('2 plans')
  })

  test.describe('with refused requests', () => {
    // These tests make the API refuse something on purpose (400, 404, 409), which the browser logs.
    test.use({ expectApiErrors: true })

  test('stays, journeys, packing and reminders', async ({ page, request }) => {
    test.slow()
    await signedIn(page, request)
    await createTrip(page, 'Coast weekend')

    await page.getByRole('link', { name: 'Stays & travel' }).click()
    await expect(page).toHaveURL(/tab=bookings/)
    await expect(page.getByText('No stays yet')).toBeVisible()
    await page.getByRole('button', { name: 'Add a stay' }).click()
    let dialog = page.getByRole('dialog', { name: 'Add a stay' })
    await dialog.getByLabel('Name').fill('Beach homestay')
    await dialog.getByLabel('Booking reference').fill('HS-1234')
    await dialog.getByRole('button', { name: 'Add stay' }).click()
    await expect(page.getByRole('list', { name: 'Stays' })).toContainText('2 nights')

    await page.getByRole('button', { name: 'Add a journey' }).click()
    dialog = page.getByRole('dialog', { name: 'Add a journey' })
    await dialog.getByLabel('From', { exact: true }).fill('Chennai')
    await dialog.getByLabel('To', { exact: true }).fill('Puducherry')
    await dialog.getByLabel('How').selectOption('bus')
    await dialog.getByRole('button', { name: 'Add journey' }).click()
    await expect(page.getByRole('list', { name: 'Journeys' })).toContainText('Chennai → Puducherry')
    await page.getByRole('button', { name: 'Delete Chennai to Puducherry' }).click()
    await expect(page.getByText('No journeys yet')).toBeVisible()

    // The plan tab shows the night's stay on day 1.
    await page.getByRole('link', { name: 'Day by day' }).click()
    await expect(page.getByRole('list', { name: 'Bookings on day 1' })).toContainText('Night at Beach homestay')

    await page.getByRole('link', { name: /^Packing/ }).click()
    await expect(page.getByText('Nothing on the list yet')).toBeVisible()
    for (const item of ['Sunscreen', 'Swimsuit']) {
      await page.getByLabel('Item').fill(item)
      await page.getByRole('button', { name: 'Add', exact: true }).click()
      await expect(page.getByRole('checkbox', { name: item })).toBeVisible()
    }
    await page.getByRole('checkbox', { name: 'Sunscreen' }).check()
    await expect(page.getByRole('status').filter({ hasText: '1 of 2 packed' })).toBeVisible()
    await expect(page.getByRole('link', { name: /^Packing/ })).toContainText('1/2')
    await page.getByRole('button', { name: /Untick everything/ }).click()
    await expect(page.getByRole('status').filter({ hasText: '0 of 2 packed' })).toBeVisible()

    await page.getByRole('link', { name: /^Reminders/ }).click()
    await expect(page.getByText('No reminders set')).toBeVisible()
    await page.getByLabel('Remind me to').fill('Check in online')
    await page.getByRole('button', { name: 'Set reminder' }).click()
    await expect(page.getByRole('list', { name: 'Reminders' })).toContainText('Scheduled')
    // A time in the past is refused with a field message.
    await page.getByLabel('When (your time)').fill('2020-01-01T10:00')
    await page.getByLabel('Remind me to').fill('Too late')
    await page.getByRole('button', { name: 'Set reminder' }).click()
    await expect(page.getByLabel('When (your time)')).toHaveAttribute('aria-invalid', 'true')
  })

  test('documents upload, download and delete, and wrong files are refused', async ({ page, request }) => {
    test.slow()
    await signedIn(page, request)
    await createTrip(page, 'Paperwork trip')
    await page.getByRole('link', { name: 'Documents' }).click()
    await expect(page.getByText('No documents yet')).toBeVisible()

    await page.getByLabel('File').setInputFiles({ name: 'notes.txt', mimeType: 'text/plain', buffer: Buffer.from('not a ticket') })
    await page.getByRole('button', { name: 'Upload' }).click()
    await expect(page.getByRole('alert')).toBeVisible()

    await page.getByLabel('File').setInputFiles({ name: 'boarding pass.png', mimeType: 'image/png', buffer: tinyPng })
    await page.getByLabel('Kind').selectOption('ticket')
    await page.getByRole('button', { name: 'Upload' }).click()
    const list = page.getByRole('list', { name: 'Documents' })
    await expect(list).toContainText('boarding pass.png')
    await expect(page.getByRole('progressbar')).toBeVisible()

    const download = page.waitForEvent('download')
    await list.getByRole('link', { name: 'Download boarding pass.png' }).click()
    expect((await download).suggestedFilename()).toContain('boarding')

    await list.getByRole('button', { name: 'Delete boarding pass.png' }).click()
    await page.getByRole('dialog').getByRole('button', { name: 'Delete file' }).click()
    await expect(page.getByText('No documents yet')).toBeVisible()
  })

  test('edit dates, see a stale edit refused, then delete the trip', async ({ page, request }) => {
    test.slow()
    await signedIn(page, request)
    await createTrip(page, 'Shifting trip', fromToday(30), fromToday(31))

    await page.getByRole('button', { name: 'Edit trip' }).click()
    let dialog = page.getByRole('dialog', { name: 'Edit trip' })
    await dialog.getByLabel('Last day').fill(fromToday(33))
    await dialog.getByLabel('Status').selectOption('Booked')
    await dialog.getByRole('button', { name: 'Save changes' }).click()
    await expect(dialog).toBeHidden()
    await expect(page.getByRole('list', { name: 'Days' }).getByRole('article')).toHaveCount(4)
    await expect(page.getByText('Booked', { exact: true })).toBeVisible()

    // Someone else (another tab) changes the trip; this tab's edit is then refused, not silently lost.
    const id = page.url().split('/').pop()!
    await page.getByRole('button', { name: 'Edit trip' }).click()
    dialog = page.getByRole('dialog', { name: 'Edit trip' })
    const other = await page.context().newPage()
    await other.goto(`/trips/${id}`)
    await other.getByRole('button', { name: 'Edit trip' }).click()
    await other.getByRole('dialog').getByLabel('Trip name').fill('Renamed elsewhere')
    await other.getByRole('dialog').getByRole('button', { name: 'Save changes' }).click()
    await expect(other.getByRole('heading', { level: 1, name: 'Renamed elsewhere' })).toBeVisible()
    await other.close()
    await dialog.getByLabel('Trip name').fill('My rename')
    await dialog.getByRole('button', { name: 'Save changes' }).click()
    await dialog.getByRole('button', { name: 'Reload the trip' }).click()
    await expect(page.getByRole('heading', { level: 1, name: 'Renamed elsewhere' })).toBeVisible()

    await page.getByRole('button', { name: 'Delete', exact: true }).click()
    dialog = page.getByRole('dialog')
    await expect(dialog).toContainText('can’t be undone')
    await dialog.getByRole('button', { name: 'Delete trip' }).click()
    await expect(page).toHaveURL(/\/trips$/)
    await expect(page.getByText('No trips coming up')).toBeVisible()
  })

  test('another account’s trip is not found', async ({ page, request }) => {
    await signedIn(page, request, 'Owner')
    await createTrip(page, 'Private trip')
    const url = page.url()
    // Leave first: the open page would otherwise go on connecting for live updates, without its cookie.
    await page.goto('about:blank')
    await page.context().clearCookies()
    await signedIn(page, request, 'Stranger')
    await page.goto(url)
    await expect(page.getByText('We couldn’t find that trip')).toBeVisible()
  })
  })
})

test.describe('my trips when the API fails', () => {
  test.use({ expectApiErrors: true })
  test.beforeEach(async ({ request }) => {
    const missing = await servicesUp(request)
    test.skip(missing !== null, missing ?? '')
  })

  test('a list that fails to load shows a retry', async ({ page, request }) => {
    await signedIn(page, request)
    let fail = true
    await page.route('**/api/v1/trips?when=*', (route) => (fail ? route.abort() : route.continue()))
    await page.goto('/trips')
    const alert = page.getByRole('alert').filter({ hasText: 'Your trips couldn’t be loaded' })
    await expect(alert).toBeVisible()
    fail = false
    await alert.getByRole('button', { name: 'Try again' }).click()
    await expect(page.getByText('No trips coming up')).toBeVisible()
  })

  test('slow loads show placeholders, not a blank page', async ({ page, request }) => {
    await signedIn(page, request)
    let release!: () => void
    const gate = new Promise<void>((r) => (release = r))
    await page.route('**/api/v1/trips?when=*', async (route) => {
      await gate
      await route.continue()
    })
    await page.goto('/trips')
    await expect(page.getByTestId('trips-loading')).toBeVisible()
    release()
    await expect(page.getByTestId('trips-loading')).toHaveCount(0)
  })

  test('a failed save keeps the dialog open with the reason', async ({ page, request }) => {
    await signedIn(page, request)
    await createTrip(page, 'Flaky trip')
    await page.route('**/api/v1/trips/*/activities', (route) => route.abort())
    await page.getByRole('article', { name: /^Day 1,/ }).getByRole('button', { name: /Add a plan to/ }).click()
    const dialog = page.getByRole('dialog', { name: 'Add a plan' })
    await dialog.getByLabel('What').fill('Museum')
    await dialog.getByRole('button', { name: 'Add plan' }).click()
    await expect(dialog.getByRole('alert')).toBeVisible()
    await expect(dialog.getByLabel('What')).toHaveValue('Museum')
  })
})

for (const theme of ['light', 'dark'] as const) {
  test(`trip pages pass axe in ${theme} theme`, async ({ page, request }) => {
    const missing = await servicesUp(request)
    test.skip(missing !== null, missing ?? '')
    test.slow()
    await page.addInitScript((t) => localStorage.setItem('atlas.theme', t), theme)
    const violations: string[] = []
    const axe = async () => {
      await expect(page.locator('.animate-pulse')).toHaveCount(0)
      const results = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21aa', 'wcag22aa']).analyze()
      violations.push(...results.violations.map((v) => `${page.url()} ${v.id}: ${v.nodes.length} node(s) — ${v.nodes[0]?.target}`))
    }
    await signedIn(page, request, 'Axe Planner')
    await page.goto('/trips')
    await page.getByText('No trips coming up').waitFor()
    await axe()
    await page.goto('/trips/new')
    await page.getByLabel('Add a place').fill('Jai')
    await page.getByRole('list', { name: 'Matching places' }).waitFor()
    await axe()
    await createTrip(page, 'Axe trip')
    await page.getByRole('article', { name: /^Day 1,/ }).getByRole('button', { name: /Add a plan to/ }).click()
    const dialog = page.getByRole('dialog', { name: 'Add a plan' })
    await dialog.getByLabel('What').fill('Walk')
    await dialog.getByRole('button', { name: 'Add plan' }).click()
    await expect(dialog).toBeHidden()
    await axe()
    await page.getByRole('article', { name: /^Day 1,/ }).getByRole('button', { name: /Add a plan to/ }).click()
    await page.getByRole('dialog').waitFor()
    await axe()
    await page.keyboard.press('Escape')
    for (const tab of ['Stays & travel', 'Documents', 'Packing', 'Reminders']) {
      await page.getByRole('link', { name: new RegExp(`^${tab}`) }).click()
      await page.getByRole('heading', { level: 2 }).first().waitFor()
      await axe()
    }
    await page.goto('/trips')
    await page.getByRole('list', { name: 'Upcoming trips' }).waitFor()
    await axe()
    expect(violations).toEqual([])
  })
}
