import AxeBuilder from '@axe-core/playwright'
import type { Browser, Page } from '@playwright/test'
import { createVerifiedUser, servicesUp, signInThroughUi } from './accounts'
import { expect as baseExpect, settleTheme, test } from './fixtures'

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

async function photo(page: Page, name: string, hue: number) {
  const base64 = await page.evaluate((h) => {
    const canvas = document.createElement('canvas')
    canvas.width = 1200
    canvas.height = 800
    const g = canvas.getContext('2d')!
    const sky = g.createLinearGradient(0, 0, 0, 800)
    sky.addColorStop(0, `hsl(${h} 60% 70%)`)
    sky.addColorStop(1, `hsl(${h + 40} 50% 35%)`)
    g.fillStyle = sky
    g.fillRect(0, 0, 1200, 800)
    return canvas.toDataURL('image/jpeg', 0.9).split(',')[1]!
  }, hue)
  return { name, mimeType: 'image/jpeg', buffer: Buffer.from(base64, 'base64') }
}

type Person = { name: string; email: string; handle: string }

/** An account with a public profile, signed in on the given page. */
async function join(page: Page, name: string, extra: { discoverable?: boolean; homeCity?: string } = {}): Promise<Person> {
  const { email } = await createVerifiedUser(page.request, name)
  const handle = `t${crypto.randomUUID().replaceAll('-', '').slice(0, 16)}`
  await signInThroughUi(page, email)
  await send(page, 'put', '/api/v1/me/profile', { displayName: name, handle, homeCity: extra.homeCity ?? 'Chennai', visibility: 'public', discoverable: extra.discoverable ?? false })
  return { name, email, handle }
}

async function other(browser: Browser, name: string, extra = {}) {
  const page = await (await browser.newContext()).newPage()
  return { page, person: await join(page, name, extra) }
}

const share = async (page: Page, data: object) => ((await (await send(page, 'post', '/api/v1/community/posts', { kind: 'post', body: 'Boats at dawn.', audience: 'public', ...data })).json()) as { id: string }).id

const noSideScroll = async (page: Page) =>
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0)

/** Both themes, by the same rules as the other specs (group.spec.ts says why one is off). */
const accessible = async (page: Page) => {
  await noSideScroll(page)
  for (const colorScheme of ['dark', 'light'] as const) {
    await settleTheme(page, colorScheme)
    const { violations } = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa']).disableRules('label-content-name-mismatch').analyze()
    expect(violations.map((v) => `${colorScheme} ${v.id}: ${v.nodes.map((n) => n.target).join(' ')}`)).toEqual([])
  }
}

test.describe('community', () => {
  test.beforeEach(async ({ request }) => {
    const missing = await servicesUp(request)
    test.skip(missing !== null, missing ?? '')
  })

  test('a photo is posted, and somebody else likes it, saves it and answers', async ({ page, browser }) => {
    test.setTimeout(180_000)
    const asha = await join(page, 'Asha Rao')
    await page.goto('/posts/new')
    await page.getByRole('button', { name: 'Post', exact: true }).click()
    await expect(page.getByText('Write something, or add a photo.')).toBeVisible()
    await page.getByLabel('What would you like to share?').fill('Boats at dawn, and nobody else awake.')
    await page.locator('input[type=file]').setInputFiles(await photo(page, 'boats.jpg', 200))
    await page.getByLabel('Describe photo 1').fill('Fishing boats on a still sea')
    await accessible(page)
    await page.getByRole('button', { name: 'Post', exact: true }).click()
    await expect(page).toHaveURL(/\/posts\/[0-9a-f-]{36}$/)
    await expect(page.getByRole('img', { name: 'Fishing boats on a still sea' })).toBeVisible()
    const url = new URL(page.url()).pathname

    const ravi = await other(browser, 'Ravi Menon')
    await ravi.page.goto(`/u/${asha.handle}`)
    await ravi.page.getByRole('button', { name: 'Follow Asha Rao' }).click()
    await expect(ravi.page.getByRole('button', { name: 'Follow Asha Rao' })).toHaveAttribute('aria-pressed', 'true')
    await expect(ravi.page.getByText('1 post, 1 follower')).toBeVisible()
    await ravi.page.goto('/feed?show=following')
    const card = ravi.page.getByRole('article').filter({ hasText: 'Boats at dawn' })
    await card.getByRole('button', { name: 'Like, 0 likes' }).click()
    await expect(card.getByRole('button', { name: 'Like, 1 like' })).toHaveAttribute('aria-pressed', 'true')
    await card.getByRole('button', { name: 'Save' }).click()
    await expect(card.getByRole('button', { name: 'Save' })).toHaveAttribute('aria-pressed', 'true')
    await accessible(ravi.page)
    await ravi.page.goto('/feed?show=saved')
    await expect(ravi.page.getByText('Boats at dawn')).toBeVisible()

    await ravi.page.goto(url)
    await ravi.page.getByLabel('Add a comment').fill('Where is this?')
    await ravi.page.getByRole('button', { name: 'Comment', exact: true }).click()
    await expect(ravi.page.getByRole('list', { name: 'Comments' }).getByText('Where is this?')).toBeVisible()
    await expect(ravi.page.getByLabel('Add a comment')).toHaveValue('')

    await page.goto(url)
    await page.getByRole('button', { name: 'Reply to Ravi Menon' }).click()
    await page.getByRole('textbox', { name: 'Reply to Ravi Menon' }).fill('Kovalam, before six.')
    await page.getByRole('button', { name: 'Reply', exact: true }).click()
    await expect(page.getByRole('list', { name: 'Replies to Ravi Menon' }).getByText('Kovalam')).toBeVisible()
    await expect(page.getByRole('heading', { name: '2 comments' })).toBeVisible()
    await accessible(page)

    await page.getByRole('button', { name: 'Delete the comment by Ravi Menon' }).click()
    await page.getByRole('dialog').getByRole('button', { name: 'Delete' }).click()
    await expect(page.getByRole('list', { name: 'Comments' })).toHaveCount(0)
    await page.getByRole('button', { name: /^More about the post/ }).click()
    await page.getByRole('menuitem', { name: 'Delete' }).click()
    await page.getByRole('dialog').getByRole('button', { name: 'Delete' }).click()
    await expect(page).toHaveURL(/\/feed$/)
    await ravi.page.context().close()
  })

  test('a trip becomes an itinerary without its private side, and somebody makes it theirs', async ({ page, browser }) => {
    test.setTimeout(180_000)
    await join(page, 'Asha Rao')
    const start = fromToday(-3)
    const trip = ((await (await send(page, 'post', '/api/v1/trips', { title: 'Goa together', startDate: start, endDate: fromToday(-2), currency: 'INR', places: ['goa'] })).json()) as { id: string }).id
    await send(page, 'post', `/api/v1/trips/${trip}/activities`, { date: start, title: 'Fort Aguada', kind: 'sight', place: 'Candolim', estimatedCost: 4321, notes: 'SECRET note', bookingReference: 'SECRET-REF' })
    await page.goto(`/trips/${trip}`)
    await page.getByRole('link', { name: 'Share as itinerary' }).click()
    await expect(page.getByLabel('Trip', { exact: true })).toHaveValue(trip)
    await accessible(page)
    await page.getByRole('button', { name: 'Use this trip' }).click()
    await expect(page.getByLabel('What', { exact: true }).first()).toHaveValue('Fort Aguada')
    await page.getByLabel('Title', { exact: true }).fill('Two slow days')
    await page.getByRole('button', { name: 'Add to day 2' }).click()
    await page.getByRole('button', { name: 'Post', exact: true }).click()
    await expect(page.getByText('Give everything a name, or remove it.')).toBeVisible()
    await page.getByLabel('What', { exact: true }).last().fill('Do nothing at all')
    await accessible(page)
    await page.getByRole('button', { name: 'Post', exact: true }).click()
    await expect(page.getByRole('heading', { name: 'Two slow days' })).toBeVisible()
    await expect(page.locator('main')).not.toContainText(/SECRET|4321/)
    const url = new URL(page.url()).pathname

    const ravi = await other(browser, 'Ravi Menon')
    await ravi.page.goto('/guides?place=goa')
    await ravi.page.getByRole('link', { name: 'Two slow days' }).first().click()
    await expect(ravi.page).toHaveURL(url)
    await ravi.page.getByRole('button', { name: 'Make it my trip' }).click()
    await ravi.page.getByLabel('First day').fill(fromToday(20))
    await ravi.page.getByRole('button', { name: 'Make the trip' }).click()
    await expect(ravi.page).toHaveURL(/\/trips\/[0-9a-f-]{36}$/)
    await expect(ravi.page.getByText('Fort Aguada')).toBeVisible()
    await ravi.page.context().close()

    // Guests can read it, and are asked to sign in when they want to do something.
    const guest = await (await browser.newContext()).newPage()
    await guest.goto(url)
    await expect(guest.getByText('Do nothing at all')).toBeVisible()
    await accessible(guest)
    await guest.getByRole('button', { name: /^Like/ }).click()
    await expect(guest).toHaveURL(/\/sign-in\?next=/)
    await guest.context().close()
  })

  test('a private profile comes first, and an edit keeps what others wrote', async ({ page, request }) => {
    test.setTimeout(120_000)
    const title = `Goa by bus ${crypto.randomUUID().slice(0, 8)}`
    const { email } = await createVerifiedUser(request, 'Nila Kumar')
    await signInThroughUi(page, email)
    await page.goto('/posts/new')
    await page.getByRole('link', { name: 'Open your profile' }).click()
    await page.getByLabel('Profile address').fill(`n${crypto.randomUUID().slice(0, 8)}`)
    await page.getByText('Anyone can see your name', { exact: false }).click()
    await page.getByRole('checkbox', { name: /List me under Travellers/ }).check()
    await accessible(page)
    await page.getByRole('button', { name: 'Save profile' }).click()
    await expect(page.getByText('Profile saved.')).toBeVisible()
    await page.reload()
    await expect(page.getByRole('checkbox', { name: /List me under Travellers/ })).toBeChecked()

    await page.goto('/destinations/goa')
    await page.getByRole('link', { name: 'Write a guide' }).click()
    await expect(page.getByRole('button', { name: 'Remove Goa' })).toBeVisible()
    await page.getByLabel('Title', { exact: true }).fill(title)
    await page.getByLabel('Your guide').fill('Take the bus from Panaji.')
    await page.getByText('Nobody else. Share it later').click()
    await page.getByRole('button', { name: 'Keep it for now' }).click()
    await expect(page.getByRole('heading', { name: title })).toBeVisible()
    await page.getByRole('button', { name: `More about ${title}` }).click()
    await page.getByRole('menuitem', { name: 'Edit' }).click()
    await page.getByText('Anyone can see it, with or without').click()
    await page.getByRole('button', { name: 'Save changes' }).click()
    await expect(page).toHaveURL(/\/posts\/[0-9a-f-]{36}$/)
    await page.goto('/destinations/goa')
    await expect(page.getByRole('link', { name: title })).toBeVisible()
  })

  test('people are found, blocked and let back in', async ({ page, browser }) => {
    test.setTimeout(180_000)
    await join(page, 'Asha Rao')
    const name = `Zara ${crypto.randomUUID().slice(0, 6)}`
    const zara = await other(browser, name, { discoverable: true, homeCity: 'Kochi' })
    const post = await share(zara.page, { body: 'Rain on the backwaters.' })

    await page.goto('/travellers')
    await page.getByLabel('Name, address or city').fill(name)
    const row = page.getByRole('list', { name: 'Travellers' }).getByRole('listitem')
    await expect(row).toHaveCount(1)
    await row.getByRole('button', { name: `Follow ${name}` }).click()
    await expect(row.getByRole('button', { name: `Follow ${name}` })).toHaveAttribute('aria-pressed', 'true')
    await accessible(page)
    await page.goto('/travellers?show=following')
    await expect(page.getByRole('list', { name: 'People you follow' }).getByText(name)).toBeVisible()

    await page.goto(`/u/${zara.person.handle}`)
    await expect(page.getByText('Rain on the backwaters.')).toBeVisible()
    await accessible(page)
    await page.getByRole('button', { name: `More about ${name}` }).click()
    await page.getByRole('menuitem', { name: 'Block' }).click()
    await page.getByRole('dialog').getByRole('button', { name: 'Block' }).click()
    await expect(page.getByText(`You blocked ${name}`)).toBeVisible()
    await expect(page.getByText('Rain on the backwaters.')).toHaveCount(0)
    expect((await page.request.get(`/api/v1/community/posts/${post}`)).status()).toBe(404)
    await page.goto('/travellers?show=blocks')
    await page.getByRole('button', { name: `Unblock ${name}` }).click()
    await expect(page.getByText('Nobody is blocked')).toBeVisible()
    await zara.page.context().close()
  })

  test('a bucket-list collection is shared as a copy, with a guide in it', async ({ page, browser }) => {
    test.setTimeout(180_000)
    await join(page, 'Asha Rao')
    const guide = await share(page, { kind: 'guide', title: 'Jaipur on foot', body: 'Start early.', placeSlug: 'jaipur' })
    const list = ((await (await send(page, 'post', '/api/v1/me/collections', { name: 'Monsoon weekends' })).json()) as { id: string }).id
    await send(page, 'put', `/api/v1/me/collections/${list}/places/goa`)
    await page.goto(`/bucket-list/${list}`)
    await page.getByRole('button', { name: 'Share a copy' }).click()
    await expect(page.getByRole('dialog').getByLabel('Title')).toHaveValue('Monsoon weekends')
    await accessible(page)
    await page.getByRole('button', { name: 'Create collection' }).click()
    await expect(page).toHaveURL(/\/collections\/[0-9a-f-]{36}$/)
    const url = new URL(page.url()).pathname

    await page.goto(`/posts/${guide}`)
    await page.getByRole('button', { name: 'More about Jaipur on foot' }).click()
    await page.getByRole('menuitem', { name: 'Add to a collection' }).click()
    await page.getByRole('dialog').getByRole('button', { name: /Monsoon weekends/ }).click()
    await expect(page.getByRole('dialog').getByText('Added')).toBeVisible()

    const guest = await (await browser.newContext()).newPage()
    await guest.goto(url)
    const items = guest.getByRole('list', { name: 'In this collection' })
    await expect(items.getByRole('link', { name: 'Goa', exact: true })).toBeVisible()
    await expect(items.getByRole('link', { name: 'Jaipur on foot' })).toBeVisible()
    await accessible(guest)
    await guest.goto('/collections')
    await expect(guest.getByRole('link', { name: 'Monsoon weekends' }).first()).toBeVisible()
    await accessible(guest)
    await guest.context().close()

    await page.goto(url)
    await page.getByRole('button', { name: 'Take Goa out' }).click()
    await expect(page.getByRole('button', { name: 'Take Goa out' })).toHaveCount(0)
  })

  test('something is reported, and only moderators see the reports', async ({ page, browser }) => {
    test.setTimeout(120_000)
    await join(page, 'Asha Rao')
    const pest = await other(browser, 'Pesky Person')
    const post = await share(pest.page, { body: 'Cheap tickets here' })
    await page.goto(`/posts/${post}`)
    await page.getByRole('button', { name: /^More about the post/ }).click()
    await page.getByRole('menuitem', { name: 'Report' }).click()
    const dialog = page.getByRole('dialog')
    await dialog.getByRole('button', { name: 'Send report' }).click()
    await expect(dialog.getByText('Choose what is wrong.')).toBeVisible()
    await dialog.getByLabel('What is wrong?').selectOption('spam')
    await accessible(page)
    await dialog.getByRole('button', { name: 'Send report' }).click()
    await expect(dialog.getByText('Thank you. A moderator will look at it.')).toBeVisible()
    await page.goto('/moderation')
    await expect(page.getByRole('heading', { name: 'Reports' })).toHaveCount(0)
    await pest.page.context().close()
  })

  test('a moderator removes a post and puts it back', async ({ page, browser }) => {
    test.skip(!process.env.MODERATOR_EMAIL, 'Needs an account that an operator made a moderator (MODERATOR_EMAIL)')
    test.setTimeout(120_000)
    const author = await other(browser, 'Pesky Person')
    const body = `Cheap tickets ${crypto.randomUUID().slice(0, 8)}`
    const post = await share(author.page, { body })
    const reader = await other(browser, 'Ravi Menon')
    await send(reader.page, 'post', '/api/v1/community/reports', { subject: 'post', id: post, reason: 'spam', details: 'The same everywhere' })
    await signInThroughUi(page, process.env.MODERATOR_EMAIL!)
    await page.goto('/moderation')
    const card = page.getByRole('article').filter({ hasText: body })
    await expect(card.getByText('Spam or advertising')).toBeVisible()
    await expect(card).not.toContainText('Ravi')
    await accessible(page)
    await card.getByRole('button', { name: 'Remove it' }).click()
    await expect(card).toHaveCount(0)
    expect((await reader.page.request.get(`/api/v1/community/posts/${post}`)).status()).toBe(404)
    await author.page.goto(`/posts/${post}`)
    await expect(author.page.getByText('A moderator removed this post.')).toBeVisible()
    await page.goto('/moderation?show=decided')
    await card.getByRole('button', { name: 'Put it back' }).click()
    await expect(card.getByRole('button', { name: 'Remove it' })).toBeVisible()
    expect((await reader.page.request.get(`/api/v1/community/posts/${post}`)).status()).toBe(200)
    await author.page.context().close()
    await reader.page.context().close()
  })
})
