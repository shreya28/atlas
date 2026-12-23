import AxeBuilder from '@axe-core/playwright'
import type { Browser, Page } from '@playwright/test'
import { createVerifiedUser, MAILPIT, servicesUp, signInThroughUi } from './accounts'
import { expect as baseExpect, test } from './fixtures'

const expect = baseExpect.configure({ timeout: 15_000 })

function fromToday(days: number) {
  const d = new Date()
  d.setDate(d.getDate() + days)
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
}

async function send(page: Page, method: 'post' | 'put' | 'delete', path: string, data?: unknown) {
  const { token } = (await (await page.request.get('/api/v1/auth/csrf')).json()) as { token: string }
  const res = await page.request[method](path, { headers: { 'X-XSRF-TOKEN': token }, data })
  expect(res.ok(), `${method} ${path} → ${res.status()} ${await res.text()}`).toBe(true)
  return res
}

async function tripFor(page: Page, title: string) {
  const res = await send(page, 'post', '/api/v1/trips', { title, startDate: fromToday(-1), endDate: fromToday(2), currency: 'INR' })
  return ((await res.json()) as { id: string }).id
}

/** Signs a second person in, in their own browser, and puts them on the trip. */
async function companion(browser: Browser, owner: Page, trip: string, person: { email: string }, role = 'Editor') {
  const context = await browser.newContext()
  const page = await context.newPage()
  await signInThroughUi(page, person.email)
  const invitation = (await (await send(owner, 'post', `/api/v1/trips/${trip}/invitations`, { email: person.email, role })).json()) as { id: string }
  await send(page, 'post', `/api/v1/trips/invitations/${invitation.id}/accept`)
  return page
}

const noSideScroll = async (page: Page) =>
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0)

/** The same rules as the other specs (group.spec.ts says why one is off). Fades are over first: half-faded text has no true contrast. */
const accessible = async (page: Page) => {
  await page.evaluate(() => Promise.all(document.getAnimations().map((a) => a.finished.catch(() => {}))))
  const { violations } = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa']).disableRules('label-content-name-mismatch').analyze()
  expect(violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target).join(' ')}`)).toEqual([])
}

test.describe('expenses', () => {
  test.beforeEach(async ({ request }) => {
    const missing = await servicesUp(request)
    test.skip(missing !== null, missing ?? '')
    expect(MAILPIT).toBeTruthy()
  })

  test('two people share costs, live, and settle up', async ({ page, browser, request }) => {
    test.setTimeout(180_000)
    const asha = await createVerifiedUser(request, 'Asha Rao')
    const ravi = await createVerifiedUser(request, 'Ravi Menon')
    await signInThroughUi(page, asha.email)
    const trip = await tripFor(page, 'Goa together')
    const other = await companion(browser, page, trip, ravi)
    await page.goto(`/trips/${trip}?tab=expenses`)
    await other.goto(`/trips/${trip}?tab=expenses`)
    await expect(other.getByText('Nothing spent yet', { exact: true })).toBeVisible()
    await accessible(page)

    // Mistakes are explained before anything is sent.
    await page.getByRole('button', { name: 'Add an expense' }).click()
    const dialog = page.getByRole('dialog')
    await dialog.getByRole('button', { name: 'Add expense' }).click()
    await expect(dialog.getByText('Say what it was for.')).toBeVisible()
    await expect(dialog.getByText('Enter an amount above zero.')).toBeVisible()
    await dialog.getByLabel('What was it for?').fill('Seafood dinner')
    await dialog.getByLabel('Amount').fill('1,250.25')
    await expect(dialog.getByText('About ₹625.13 each.')).toBeVisible()
    await accessible(page)
    await dialog.getByRole('button', { name: 'Add expense' }).click()
    await expect(dialog).toBeHidden()

    // The other person sees it without reloading.
    await expect(other.getByText('Seafood dinner')).toBeVisible()
    await expect(other.getByText('You pay Asha Rao ₹625.12')).toBeVisible()

    // Ravi adds one in uneven parts; what is left is counted along the way.
    await other.getByRole('button', { name: 'Add an expense' }).click()
    const theirs = other.getByRole('dialog')
    await theirs.getByLabel('What was it for?').fill('Scooters')
    await theirs.getByLabel('Amount', { exact: true }).fill('900')
    await theirs.getByLabel('Category').selectOption({ label: 'Getting around' })
    await theirs.getByLabel('Split').selectOption({ label: 'By exact amounts' })
    await theirs.getByLabel('Amount for You').fill('500')
    await expect(theirs.getByText('₹400 still to divide.')).toBeVisible()
    await theirs.getByRole('button', { name: 'Add expense' }).click()
    await expect(theirs.getByText('Give everyone in the split a number above zero')).toBeVisible()
    await theirs.getByLabel('Amount for Asha Rao').fill('400')
    await theirs.getByRole('button', { name: 'Add expense' }).click()
    await expect(theirs).toBeHidden()

    // Asha can change it as the owner; Ravi can’t change Asha’s dinner.
    await expect(page.getByRole('button', { name: 'Edit Scooters' })).toBeVisible()
    await expect(other.getByRole('button', { name: 'Edit Seafood dinner' })).toHaveCount(0)

    // Settle: 625.12 − 400 = 225.12.
    await expect(page.getByText('Ravi Menon pays you ₹225.12')).toBeVisible()
    await other.getByRole('button', { name: 'Mark as paid: You pay Asha Rao' }).click()
    await other.getByRole('dialog').getByRole('button', { name: 'Record payment' }).click()
    await expect(page.getByText('Everyone is settled up.')).toBeVisible()
    await expect(page.getByRole('list', { name: 'Payments made' })).toContainText('Ravi Menon paid you ₹225.12')

    await noSideScroll(page)
    await accessible(page)
    await page.getByText('How this adds up').click()
    await expect(page.getByRole('table', { name: /What everyone paid/ })).toContainText('Settled up')
    await noSideScroll(page)
    await other.context().close()
  })

  test('a budget, another currency, a spreadsheet and a report', async ({ page, request }) => {
    test.setTimeout(120_000)
    const asha = await createVerifiedUser(request, 'Asha Rao')
    await signInThroughUi(page, asha.email)
    const trip = await tripFor(page, 'Alone in Kochi')
    await page.goto(`/trips/${trip}?tab=expenses`)

    await page.getByRole('button', { name: 'Set a budget' }).click()
    const dialog = page.getByRole('dialog')
    await dialog.getByLabel('Whole budget in INR').fill('10,000')
    await dialog.getByLabel('Food and drink').fill('12000')
    await expect(dialog.getByRole('alert')).toContainText('₹2,000 more than the whole budget')
    await dialog.getByLabel('Food and drink').fill('1000')
    await accessible(page)
    await dialog.getByRole('button', { name: 'Save budget' }).click()
    await expect(page.getByText('The budget is ₹10,000. Nothing spent yet.')).toBeVisible()

    // A currency the ECB doesn’t publish needs a typed rate.
    await page.getByRole('button', { name: 'Add an expense' }).click()
    await dialog.getByLabel('What was it for?').fill('Tea in Kathmandu')
    await dialog.getByLabel('Amount').fill('2000')
    await dialog.getByLabel('Currency', { exact: true }).fill('npr')
    await expect(dialog.getByText('There is no reference rate for this currency and day.')).toBeVisible()
    await dialog.getByLabel('INR for 1 NPR').fill('0.625')
    await expect(dialog.getByText('About ₹1,250. Using the rate you typed.')).toBeVisible()
    await dialog.getByRole('button', { name: 'Add expense' }).click()
    await expect(dialog).toBeHidden()
    await expect(page.getByText('over the limit of ₹1,000')).toBeVisible()
    await expect(page.getByText('₹8,750 left of ₹10,000')).toBeVisible()
    await expect(page.getByText('Settling up')).toHaveCount(0)

    // Edit, then delete another.
    await page.getByRole('button', { name: 'Edit Tea in Kathmandu' }).click()
    await expect(dialog.getByLabel('INR for 1 NPR')).toHaveValue('0.625')
    await dialog.getByLabel('Amount').fill('16000')
    await dialog.getByRole('button', { name: 'Save changes' }).click()
    await expect(page.getByText('₹0 left of ₹10,000')).toBeVisible()
    await send(page, 'post', `/api/v1/trips/${trip}/expenses`, { description: 'Museum', category: 'activities', date: fromToday(0), amount: 100, currency: 'INR', paidBy: (await ledgerOf(page, trip)).people[0].id, method: 'equal', shares: [{ userId: (await ledgerOf(page, trip)).people[0].id }] })
    await page.reload()
    await expect(page.getByText('₹100 over the budget of ₹10,000')).toBeVisible()
    await page.getByText('Show as a table').click()
    await expect(page.getByRole('table', { name: 'Spending by day' })).toContainText('₹10,100')

    const download = page.waitForEvent('download')
    await page.getByRole('link', { name: 'Spreadsheet' }).click()
    expect((await download).suggestedFilename()).toBe('atlas-expenses.csv')

    await page.getByRole('link', { name: /Report to print/ }).click()
    await expect(page.getByRole('heading', { level: 1, name: 'Alone in Kochi' })).toBeVisible()
    await expect(page).toHaveTitle(/Alone in Kochi expenses/)
    await expect(page.getByText('NPR 16,000 at 0.625, rate typed in')).toBeVisible()
    await noSideScroll(page)
    await accessible(page)
    await page.emulateMedia({ media: 'print' })
    await expect(page.getByRole('button', { name: 'Print or save as PDF' })).toBeHidden()
    await page.emulateMedia({ media: null })

    await page.goto(`/trips/${trip}?tab=expenses`)
    await page.getByRole('button', { name: 'Delete Museum' }).click()
    await dialog.getByRole('button', { name: 'Delete', exact: true }).click()
    await expect(page.getByText('Museum')).toHaveCount(0)

    await page.goto('/budget')
    await expect(page.getByRole('list', { name: 'Trips with expenses' })).toContainText('Alone in Kochi')
    await expect(page.getByRole('list', { name: 'Trips with expenses' })).toContainText('Settled up')
    await noSideScroll(page)
    await accessible(page)
  })

  test('someone who can only view sees everything and changes nothing', async ({ page, browser, request }) => {
    test.setTimeout(120_000)
    const asha = await createVerifiedUser(request, 'Asha Rao')
    const meera = await createVerifiedUser(request, 'Meera Iyer')
    await signInThroughUi(page, asha.email)
    const trip = await tripFor(page, 'Hampi')
    const other = await companion(browser, page, trip, meera, 'Viewer')
    const people = (await ledgerOf(page, trip)).people
    await send(page, 'post', `/api/v1/trips/${trip}/expenses`, { description: 'Guide', category: 'activities', date: fromToday(0), amount: 100, currency: 'INR', paidBy: people[0].id, method: 'equal', shares: people.map((p) => ({ userId: p.id })) })
    await other.goto(`/trips/${trip}?tab=expenses`)
    await expect(other.getByText('Your share is ₹50.')).toBeVisible()
    await expect(other.getByRole('button', { name: /Add an expense|budget|Edit Guide|Delete Guide/ })).toHaveCount(0)
    await expect(other.getByRole('button', { name: 'Mark as paid: You pay Asha Rao' })).toBeVisible()
    await other.context().close()

    // Every money screen in the dark theme too.
    await send(page, 'put', `/api/v1/trips/${trip}/budget`, { total: 90, limits: { activities: 80 }, version: 0 })
    await page.emulateMedia({ colorScheme: 'dark', reducedMotion: 'reduce' })
    for (const path of [`/trips/${trip}?tab=expenses`, '/budget', `/trips/${trip}/report`]) {
      await page.goto(path)
      await expect(page.getByText(/₹10 over the budget of ₹90|of a budget of ₹90/)).toBeVisible()
      await noSideScroll(page)
      await accessible(page)
    }
  })
})

async function ledgerOf(page: Page, trip: string) {
  return (await (await page.request.get(`/api/v1/trips/${trip}/expenses`)).json()) as { people: { id: string; name: string }[] }
}
