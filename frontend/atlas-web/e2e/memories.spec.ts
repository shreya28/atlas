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

/** A real JPEG, drawn by the browser. */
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

async function companion(browser: Browser, owner: Page, trip: string, person: { email: string }) {
  const context = await browser.newContext()
  const page = await context.newPage()
  await signInThroughUi(page, person.email)
  const invitation = (await (await send(owner, 'post', `/api/v1/trips/${trip}/invitations`, { email: person.email, role: 'Viewer' })).json()) as { id: string }
  await send(page, 'post', `/api/v1/trips/invitations/${invitation.id}/accept`)
  return page
}

const noSideScroll = async (page: Page) =>
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0)

/** Both themes, by the same rules as the other specs (group.spec.ts says why one is off). */
const accessible = async (page: Page) => {
  for (const colorScheme of ['dark', 'light'] as const) {
    await settleTheme(page, colorScheme)
    const { violations } = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa']).disableRules('label-content-name-mismatch').analyze()
    expect(violations.map((v) => `${colorScheme} ${v.id}: ${v.nodes.map((n) => n.target).join(' ')}`)).toEqual([])
  }
}

test.describe('journal and memories', () => {
  test.beforeEach(async ({ request }) => {
    const missing = await servicesUp(request)
    test.skip(missing !== null, missing ?? '')
  })

  test('a journal is written, shared with the trip and read by someone else', async ({ page, browser, request }) => {
    test.setTimeout(180_000)
    const asha = await createVerifiedUser(request, 'Asha Rao')
    const ravi = await createVerifiedUser(request, 'Ravi Menon')
    await signInThroughUi(page, asha.email)
    const trip = ((await (await send(page, 'post', '/api/v1/trips', { title: 'Goa together', startDate: fromToday(-3), endDate: fromToday(2), currency: 'INR' })).json()) as { id: string }).id
    const other = await companion(browser, page, trip, ravi)

    await page.goto('/journal')
    await expect(page.getByText('No journals yet')).toBeVisible()
    await accessible(page)
    await page.getByRole('button', { name: 'New journal' }).click()
    const dialog = page.getByRole('dialog')
    await expect(dialog.getByRole('radio', { name: /The people on the trip/ })).toBeDisabled()
    await dialog.getByRole('button', { name: 'Create journal' }).click()
    await expect(dialog.getByText('Give the journal a title.')).toBeVisible()
    await dialog.getByLabel('Title').fill('Slow days in Goa')
    await dialog.getByLabel('Trip', { exact: true }).selectOption({ label: 'Goa together' })
    await accessible(page)
    await dialog.getByRole('button', { name: 'Create journal' }).click()
    await expect(page.getByRole('heading', { level: 1, name: 'Slow days in Goa' })).toBeVisible()
    await expect(page.getByText('Only you')).toBeVisible()

    // An entry with a photo.
    await page.getByRole('button', { name: 'New entry' }).click()
    await dialog.getByLabel('Title (optional)').fill('The empty beach')
    await dialog.getByLabel('Place (optional)').fill('Palolem')
    await dialog.getByLabel('What happened?').fill('We walked before sunrise.\n\nNobody else was there.')
    await dialog.getByLabel('Upload').setInputFiles([await photo(page, 'beach.jpg', 30), await photo(page, 'boats.jpg', 190)])
    await expect(dialog.getByText('2 added.')).toBeVisible()
    await accessible(page)
    await dialog.getByRole('button', { name: 'Save entry' }).click()
    await expect(dialog).toBeHidden()
    const entry = page.getByRole('article', { name: 'The empty beach' })
    await expect(entry.getByText('Nobody else was there.')).toBeVisible()
    await expect(entry.getByRole('img')).toHaveCount(2)
    await noSideScroll(page)
    await accessible(page)

    // Private: the other person can't open it. Shared: they can, but can't change it.
    const address = page.url()
    await other.goto(address)
    await expect(other.getByText('This journal couldn’t be opened')).toBeVisible()
    await page.getByRole('button', { name: 'Edit journal' }).click()
    await dialog.getByRole('radio', { name: /The people on the trip/ }).check()
    await dialog.getByRole('button', { name: 'Save changes' }).click()
    await expect(page.getByText('Shared with the people on Goa together')).toBeVisible()
    await other.goto('/journal')
    await other.getByRole('link', { name: 'Slow days in Goa' }).click()
    await expect(other.getByText('Shared by Asha Rao')).toBeVisible()
    await expect(other.getByRole('button', { name: /Edit|Delete|New entry/ })).toHaveCount(0)
    const shown = other.getByRole('article', { name: 'The empty beach' }).getByRole('img').first()
    await expect.poll(() => shown.evaluate((i: HTMLImageElement) => i.naturalWidth)).toBeGreaterThan(0)
    // A photo of someone else's is not among one's own.
    await other.goto('/memories')
    await expect(other.getByText('No memories yet')).toBeVisible()

    // Deleting the entry keeps its photos.
    await page.getByRole('button', { name: 'Delete The empty beach' }).click()
    await dialog.getByRole('button', { name: 'Delete entry' }).click()
    await expect(page.getByText('Nothing written yet')).toBeVisible()
    await page.goto('/memories')
    await expect(page.getByRole('main').getByRole('img')).toHaveCount(2)
    await other.context().close()
  })

  test('photos are added, looked at, described, put in an album and deleted', async ({ page, request }) => {
    test.setTimeout(180_000)
    const asha = await createVerifiedUser(request, 'Asha Rao')
    await signInThroughUi(page, asha.email)
    await page.goto('/memories')
    await expect(page.getByText('No memories yet')).toBeVisible()
    await accessible(page)

    // What can't be used is named; the rest still goes through.
    const add = page.getByLabel('Add photos and videos', { exact: true }).and(page.locator('input'))
    await add.setInputFiles([await photo(page, 'one.jpg', 20), { name: 'notes.pdf', mimeType: 'application/pdf', buffer: Buffer.from('%PDF-') }, await photo(page, 'two.jpg', 120), await photo(page, 'three.jpg', 220)])
    await expect(page.getByText('3 added.')).toBeVisible()
    await expect(page.getByText(/notes\.pdf isn’t a photo or video/)).toBeVisible()
    const tiles = page.getByRole('main').getByRole('list', { name: /^Photos and videos,/ }).getByRole('button')
    await expect(tiles).toHaveCount(3)
    await expect(page.getByText(/Your memories use .* of 1 GB/)).toBeVisible()
    await noSideScroll(page)
    await accessible(page)

    // The viewer works from the keyboard.
    await tiles.first().focus()
    await page.keyboard.press('Enter')
    const dialog = page.getByRole('dialog')
    await expect(dialog.getByText('1 of 3')).toBeVisible()
    await page.keyboard.press('ArrowRight')
    await expect(dialog.getByText('2 of 3')).toBeVisible()
    await accessible(page)
    await dialog.getByRole('button', { name: 'Edit details' }).click()
    await dialog.getByLabel('Caption').fill('Sunset from the fort')
    await dialog.getByLabel('Place').fill('Chapora')
    await accessible(page)
    await dialog.getByRole('button', { name: 'Save details' }).click()
    await expect(dialog.getByRole('heading', { name: 'Sunset from the fort' })).toBeVisible()
    await expect(dialog.getByText('Chapora')).toBeVisible()
    await page.keyboard.press('Escape')
    await expect(dialog).toBeHidden()

    // An album, filled from the memories.
    await page.getByRole('link', { name: 'Albums' }).click()
    await expect(page.getByText('No albums yet')).toBeVisible()
    await page.getByRole('button', { name: 'New album' }).click()
    await dialog.getByLabel('Title').fill('Best of Goa')
    await dialog.getByRole('button', { name: 'Create album' }).click()
    await expect(page.getByRole('heading', { level: 1, name: 'Best of Goa' })).toBeVisible()
    await page.getByRole('button', { name: 'Choose from your memories' }).click()
    await dialog.getByRole('button', { name: /Sunset from the fort/ }).click()
    await dialog.getByRole('list').getByRole('button', { pressed: false }).first().click()
    await accessible(page)
    await dialog.getByRole('button', { name: 'Add 2 to album' }).click()
    const album = page.getByRole('list', { name: 'Photos and videos in this album' }).getByRole('button')
    await expect(album).toHaveCount(2)
    await accessible(page)
    await noSideScroll(page)

    // A video goes straight in, and plays from the cleaned copy.
    await page.getByLabel('Upload to album').setInputFiles('e2e/assets/clip.mp4')
    await expect(album).toHaveCount(3)
    await page.getByRole('button', { name: /^Video/ }).click()
    const video = dialog.locator('video')
    await video.evaluate((v: HTMLVideoElement) => {
      v.muted = true
      return v.play()
    })
    await expect.poll(() => video.evaluate((v: HTMLVideoElement) => v.currentTime)).toBeGreaterThan(0.2)
    await accessible(page)
    await dialog.getByRole('button', { name: 'Take out of album' }).click()
    await expect(album).toHaveCount(2)

    // Taking one out keeps it; deleting one removes it everywhere.
    await album.first().click()
    await dialog.getByRole('button', { name: 'Take out of album' }).click()
    await expect(album).toHaveCount(1)
    await album.first().click()
    await dialog.getByRole('button', { name: 'Delete', exact: true }).click()
    await dialog.getByRole('button', { name: 'Delete photo' }).click()
    await expect(page.getByText('Nothing in this album yet')).toBeVisible()
    await page.goto('/memories')
    await expect(tiles).toHaveCount(3)
    await page.goto('/memories?view=albums')
    await expect(page.getByRole('list', { name: 'Albums' })).toContainText('Best of Goa')
    await accessible(page)
    await noSideScroll(page)
  })

  test('memories are found by what they are about', async ({ page, request }) => {
    test.setTimeout(180_000)
    const asha = await createVerifiedUser(request, 'Asha Rao')
    await signInThroughUi(page, asha.email)
    const journal = ((await (await send(page, 'post', '/api/v1/journals', { title: 'Rajasthan with Meera', visibility: 'private' })).json()) as { id: string }).id
    const write = async (title: string, place: string, body: string) =>
      send(page, 'post', `/api/v1/journals/${journal}/entries`, { title, place, body, date: fromToday(-20) })
    await write('Up before the crowds', 'Jaipur', `We climbed to Amber Fort at six.${'\n\nThe light came over the ridge.'.repeat(40)}`)
    await write('Night in the dunes', 'Jaisalmer', 'Rode out on a grumpy camel. We lay on blankets and counted shooting stars.')
    await page.goto('/memories')
    await page.getByLabel('Add photos and videos', { exact: true }).and(page.locator('input')).setInputFiles([await photo(page, 'one.jpg', 20)])
    await expect(page.getByText('1 added.')).toBeVisible()
    const id = ((await (await page.request.get('/api/v1/media?mediaOnly=true')).json()) as { items: { media: { id: string } }[] }).items[0]!.media.id
    await send(page, 'put', `/api/v1/media/${id}`, { caption: 'Camel at the well', place: 'Jaisalmer', date: fromToday(-20), tripId: null, keepLocation: false })

    const search = page.getByRole('search').getByRole('searchbox', { name: 'Search your memories' })
    const found = page.getByRole('list', { name: 'Memories found' }).getByRole('listitem')
    // The index follows within moments; ask again until it has.
    await expect(async () => {
      await search.fill('camel')
      await search.press('Enter')
      await expect(found).toHaveCount(2, { timeout: 2000 })
    }).toPass({ timeout: 60_000 })
    await expect(page).toHaveURL(/\/memories$/)
    await noSideScroll(page)
    await accessible(page)

    await found.getByRole('button', { name: 'Camel at the well' }).click()
    await expect(page.getByRole('dialog').getByRole('heading', { name: 'Camel at the well' })).toBeVisible()
    await page.keyboard.press('Escape')

    await search.fill('zzyzx')
    await search.press('Enter')
    await expect(page.getByText('Nothing found')).toBeVisible()
    await accessible(page)
    await page.getByRole('button', { name: 'Clear search' }).click()
    await expect(search).toHaveValue('')
    await expect(page.getByRole('navigation', { name: 'Memories' })).toBeVisible()

    // A result leads to the entry itself, also far down a journal.
    await search.fill('shooting stars')
    await search.press('Enter')
    await found.getByRole('link', { name: 'Night in the dunes' }).click()
    await expect(page.getByRole('article', { name: 'Night in the dunes' })).toBeInViewport()

    // Deleted, and no longer found.
    await page.getByRole('button', { name: 'Delete Night in the dunes' }).click()
    await page.getByRole('dialog').getByRole('button', { name: 'Delete entry' }).click()
    await expect(page.getByRole('article', { name: 'Night in the dunes' })).toHaveCount(0)
    await page.goto('/memories')
    await search.fill('shooting stars')
    await search.press('Enter')
    await expect(page.getByText('Nothing found').or(found.first())).toBeVisible()
    await expect(page.getByRole('link', { name: 'Night in the dunes' })).toHaveCount(0)
  })
})
