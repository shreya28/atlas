import AxeBuilder from '@axe-core/playwright'
import type { APIRequestContext, Page } from '@playwright/test'
import { createVerifiedUser, MAILPIT, servicesUp, signInThroughUi, tinyPng, PASSWORD } from './accounts'
import { expect as baseExpect, test } from './fixtures'

const expect = baseExpect.configure({ timeout: 15_000 })

function fromToday(days: number) {
  const d = new Date()
  d.setDate(d.getDate() + days)
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
}

/** Makes a trip through the API with the page's own session. */
async function tripFor(page: Page, title: string): Promise<string> {
  const { token } = (await (await page.request.get('/api/v1/auth/csrf')).json()) as { token: string }
  const res = await page.request.post('/api/v1/trips', { headers: { 'X-XSRF-TOKEN': token }, data: { title, startDate: fromToday(20), endDate: fromToday(22) } })
  expect(res.status()).toBe(201)
  return ((await res.json()) as { id: string }).id
}

async function send(page: Page, method: 'post' | 'put' | 'delete', path: string, data?: unknown) {
  const { token } = (await (await page.request.get('/api/v1/auth/csrf')).json()) as { token: string }
  const res = await page.request[method](path, { headers: { 'X-XSRF-TOKEN': token }, data })
  expect(res.ok(), `${method} ${path} → ${res.status()}`).toBe(true)
  return res
}

/** The path in the invitation email. */
async function invitationLink(to: string): Promise<string> {
  for (let attempt = 0; attempt < 60; attempt++) {
    const found = (await (await fetch(`${MAILPIT}/api/v1/search?query=${encodeURIComponent(`to:"${to}"`)}`)).json()) as { messages: { ID: string; Subject: string }[] }
    const hit = found.messages.find((m) => m.Subject.includes('invited you to a trip'))
    if (hit) {
      const { Text } = (await (await fetch(`${MAILPIT}/api/v1/message/${hit.ID}`)).json()) as { Text: string }
      const path = /\/invitations\/[0-9a-f-]{36}/.exec(Text)?.[0]
      if (path) return path
    }
    await new Promise((r) => setTimeout(r, 250))
  }
  throw new Error(`No invitation email to ${to} within 15 seconds`)
}

async function signedIn(page: Page, request: APIRequestContext, name: string) {
  const user = await createVerifiedUser(request, name)
  await signInThroughUi(page, user.email)
  return user
}

const openTab = (page: Page, name: string) => page.getByRole('navigation', { name: 'Trip sections' }).getByRole('link', { name }).click()

test.describe('group travel', () => {
  test.beforeEach(async ({ request }) => {
    const missing = await servicesUp(request)
    test.skip(missing !== null, missing ?? '')
  })

  test('two people plan a trip together, live, in two browsers', async ({ page, browser, request }) => {
    test.setTimeout(150_000)
    await signedIn(page, request, 'Asha Rao')
    const ravi = await createVerifiedUser(request, 'Ravi Menon')
    const trip = await tripFor(page, 'Goa together')

    // Asha invites Ravi from the People page.
    await page.goto(`/trips/${trip}?tab=people`)
    await page.getByLabel('Invite by email').fill(ravi.email)
    await page.getByRole('button', { name: 'Send invitation' }).click()
    await expect(page.getByText(`Invitation sent to ${ravi.email}.`)).toBeVisible()
    await expect(page.getByRole('list', { name: 'Invitations sent' })).toContainText('Waiting for an answer')

    // Ravi follows the link in the email, signs in on the way, and joins.
    const context = await browser.newContext()
    const other = await context.newPage()
    const sockets: string[] = []
    other.on('websocket', (ws) => sockets.push(ws.url()))
    await other.goto(await invitationLink(ravi.email))
    await expect(other).toHaveURL(/\/sign-in\?next=/)
    await other.getByLabel('Email').fill(ravi.email)
    await other.getByLabel('Password').fill(PASSWORD)
    await other.getByRole('button', { name: 'Sign in' }).click()
    await expect(other.getByRole('heading', { level: 1, name: 'Goa together' })).toBeVisible()
    await expect(other.getByText('Asha Rao invited you to')).toBeVisible()
    await other.getByRole('button', { name: 'Join the trip' }).click()
    await expect(other).toHaveURL(new RegExp(`/trips/${trip}$`))

    // From here on, neither page is reloaded.
    await expect(page.getByRole('list', { name: 'People on this trip' })).toContainText('Ravi Menon')
    await expect(page.getByText('Here now: Ravi Menon')).toBeVisible()
    await expect(other.getByText('Here now: Asha Rao')).toBeVisible()
    await expect(page.getByRole('button', { name: /Notifications, \d+ new/ })).toBeVisible()
    await page.getByRole('button', { name: /Notifications/ }).click()
    await expect(page.getByRole('list', { name: 'Your notifications' })).toContainText('Ravi Menon joined “Goa together”.')
    await page.keyboard.press('Escape')
    await expect(page.getByRole('button', { name: 'Notifications', exact: true })).toBeVisible()

    // An idea, a vote, and onto the plan.
    await openTab(page, 'Ideas')
    await openTab(other, 'Ideas')
    await other.getByRole('button', { name: 'Suggest an idea' }).click()
    await other.getByLabel('What').fill('Spice farm lunch')
    await other.getByRole('button', { name: 'Suggest', exact: true }).click()
    await expect(page.getByRole('list', { name: 'Ideas' })).toContainText('Spice farm lunch')
    await page.getByRole('button', { name: 'Vote for Spice farm lunch, 1 so far' }).click()
    await expect(other.getByRole('button', { name: 'Vote for Spice farm lunch, 2 so far' })).toBeVisible()
    await page.getByRole('button', { name: 'Put Spice farm lunch on the plan' }).click()
    await page.getByRole('dialog').getByRole('button', { name: 'Add to plan' }).click()
    await expect(other.getByText(/On the plan for/)).toBeVisible()

    // Chat.
    await openTab(page, 'Chat')
    await openTab(other, 'Chat')
    await page.getByLabel('Your message').fill('Train or bus?')
    await page.getByLabel('Your message').press('Enter')
    await expect(other.getByRole('log', { name: 'Messages' })).toContainText('Train or bus?')

    // Both edit the same plan. Ravi has the window open while Asha saves, and the page behind it refreshes.
    await openTab(page, 'Day by day')
    await openTab(other, 'Day by day')
    await other.getByRole('button', { name: 'Edit Spice farm lunch' }).click()
    await other.getByLabel('What').fill('Ravi’s version')
    await page.getByRole('button', { name: 'Edit Spice farm lunch' }).click()
    await page.getByLabel('What').fill('Asha’s version')
    await page.getByRole('button', { name: 'Save changes' }).click()
    await expect(page.getByRole('dialog')).toBeHidden()
    await expect(other.locator('ol', { hasText: 'Asha’s version' }).first()).toBeAttached()
    await other.getByRole('button', { name: 'Save changes' }).click()
    await expect(other.getByRole('dialog')).toContainText('Close this window to see the latest version.')
    await other.getByRole('button', { name: 'Cancel' }).click()
    await expect(other.getByText('Asha’s version')).toBeVisible()
    await expect(page.getByText('Ravi’s version')).toHaveCount(0)

    // A new role counts at once, and so does being removed.
    await openTab(page, 'People')
    await page.getByLabel('What Ravi Menon can do').selectOption('Viewer')
    await expect(other.getByRole('button', { name: /^Add a plan to/ })).toHaveCount(0)
    await page.getByRole('button', { name: 'Remove Ravi Menon' }).click()
    await page.getByRole('dialog').getByRole('button', { name: 'Remove' }).click()
    await expect(other.getByText('We couldn’t find that trip')).toBeVisible()
    await expect(page.getByText('Here now: Ravi Menon')).toHaveCount(0)
    expect(sockets.some((u) => u.includes('/hubs/live')), 'a real WebSocket was used').toBe(true)
    await context.close()
  })

  test('an invitation link opens nothing for anyone else', async ({ page, request }) => {
    const owner = await createVerifiedUser(request, 'Asha Rao')
    await signInThroughUi(page, owner.email)
    const trip = await tripFor(page, 'Quiet weekend')
    const invited = await createVerifiedUser(request, 'Ravi Menon')
    await send(page, 'post', `/api/v1/trips/${trip}/invitations`, { email: invited.email, role: 'Viewer' })
    // The owner is signed in here, and it was not sent to them.
    await page.goto(await invitationLink(invited.email))
    await expect(page.getByText('This invitation isn’t open')).toBeVisible()
    await expect(page.getByText(owner.email)).toBeVisible()
    await expect(page.getByText('Quiet weekend')).toHaveCount(0)
  })

  test('a viewer joins from the group page, sees shared files only, and can leave', async ({ page, browser, request }) => {
    test.setTimeout(90_000)
    const context = await browser.newContext()
    const owner = await context.newPage()
    await signedIn(owner, request, 'Asha Rao')
    const trip = await tripFor(owner, 'Kerala by boat')
    await owner.goto(`/trips/${trip}?tab=documents`)
    for (const [name, share] of [['passport.png', false], ['houseboat.png', true]] as const) {
      await owner.getByLabel('File', { exact: true }).setInputFiles({ name, mimeType: 'image/png', buffer: tinyPng })
      if (share) await owner.getByLabel('Share with everyone on this trip').check()
      await owner.getByRole('button', { name: 'Upload' }).click()
      await expect(owner.getByRole('list', { name: 'Documents' })).toContainText(name)
    }

    const viewer = await signedIn(page, request, 'Meera Nair')
    await send(owner, 'post', `/api/v1/trips/${trip}/invitations`, { email: viewer.email, role: 'Viewer' })
    await page.goto('/group')
    await expect(page.getByRole('heading', { name: 'Waiting for your answer' })).toBeVisible()
    await page.getByRole('button', { name: 'Join the trip' }).click()
    await expect(page.getByRole('heading', { level: 1, name: 'Kerala by boat' })).toBeVisible()
    await expect(page.getByRole('button', { name: /^Add a plan to/ })).toHaveCount(0)

    await openTab(page, 'Documents')
    const files = page.getByRole('list', { name: 'Documents' })
    await expect(files).toContainText('houseboat.png')
    await expect(files).toContainText('by Asha Rao')
    await expect(files).not.toContainText('passport.png')
    await expect(page.getByRole('button', { name: 'Delete houseboat.png' })).toHaveCount(0)

    // Shared later: it appears without a reload.
    await owner.getByRole('button', { name: 'Share passport.png with the trip' }).click()
    await expect(files).toContainText('passport.png')

    await openTab(page, 'People')
    await page.getByRole('button', { name: 'Leave this trip' }).click()
    await page.getByRole('dialog').getByRole('button', { name: 'Leave trip' }).click()
    await expect(page).toHaveURL(/\/trips$/)
    await expect(page.getByText('No trips coming up')).toBeVisible()
    await context.close()
  })

  test('the group screens are accessible in light and dark, and fit the screen', async ({ page, request }) => {
    test.setTimeout(120_000)
    await signedIn(page, request, 'Asha Rao')
    await page.goto('/group')
    await expect(page.getByText('No shared trips coming up')).toBeVisible()
    const trip = await tripFor(page, 'A trip with a rather long name that has to wrap somewhere sensible')
    await send(page, 'post', `/api/v1/trips/${trip}/invitations`, { email: `someone-with-a-long-address-${crypto.randomUUID()}@example.test`, role: 'Editor' })
    await send(page, 'post', `/api/v1/trips/${trip}/ideas`, { title: 'Kayaking', kind: 'experience', place: 'Palolem', notes: 'Go early.' })
    await send(page, 'post', `/api/v1/trips/${trip}/messages`, { text: `https://example.test/${'x'.repeat(200)}` })

    for (const scheme of ['light', 'dark'] as const) {
      await page.emulateMedia({ colorScheme: scheme, reducedMotion: 'reduce' })
      for (const [path, ready] of [
        ['/group', page.getByRole('list', { name: 'Invite people to' })],
        [`/trips/${trip}?tab=people`, page.getByRole('list', { name: 'Invitations sent' })],
        [`/trips/${trip}?tab=ideas`, page.getByRole('list', { name: 'Ideas' })],
        [`/trips/${trip}?tab=chat`, page.getByRole('log', { name: 'Messages' })],
      ] as const) {
        await page.goto(path)
        await expect(ready).toBeVisible()
        if (path !== '/group') await expect(page.getByRole('navigation', { name: 'Trip sections' }).locator('[aria-current]')).toBeInViewport({ ratio: 0.9 })
        // The one rule left out is experimental: it reads decoration in the header (initials, "Ctrl K") as part of the button's label.
        const axe = new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa']).disableRules('label-content-name-mismatch')
        const { violations } = await axe.analyze()
        expect(violations.map((v) => `${path} ${scheme} ${v.id}: ${v.nodes.map((n) => n.target).join(' | ')}`)).toEqual([])
        expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth), `${path} scrolls sideways`).toBeLessThanOrEqual(0)
      }
    }
  })
})
