import AxeBuilder from '@axe-core/playwright'
import type { Page } from '@playwright/test'
import { createVerifiedUser, servicesUp, signInThroughUi } from './accounts'
import { expect as baseExpect, settleTheme, test } from './fixtures'

const expect = baseExpect.configure({ timeout: 15_000 })

const day = (n: number) => new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Kolkata' }).format(Date.now() + n * 86_400_000)

const accessible = async (page: Page) => {
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0)
  for (const scheme of ['light', 'dark'] as const) {
    await settleTheme(page, scheme)
    const { violations } = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa']).disableRules('label-content-name-mismatch').analyze()
    expect(violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target).join(' | ')}`)).toEqual([])
  }
}

const plan = (title: string, on: number) => ({ date: day(on), title, kind: 'sight', startTime: '09:00:00', endTime: null, place: 'Amer', estimatedCost: 500 })

async function makeTrip(page: Page) {
  const { email } = await createVerifiedUser(page.request, 'Asha Rao')
  await signInThroughUi(page, email)
  const { token } = (await (await page.request.get('/api/v1/auth/csrf')).json()) as { token: string }
  const res = await page.request.post('/api/v1/trips', { headers: { 'X-XSRF-TOKEN': token }, data: { title: 'Pink City', startDate: day(30), endDate: day(32), currency: 'INR', places: ['jaipur'] } })
  expect(res.status()).toBe(201)
  return ((await res.json()) as { id: string }).id
}

/** Plays the assistant: only its answers are made up, the page and the notice are real. */
async function scripted(page: Page, trip: string) {
  const state = { asked: [] as string[], decided: [] as string[] }
  const proposals = [
    { id: 'p1', before: null, after: plan('Amber Fort', 31), status: 'pending' },
    { id: 'p2', before: plan('City walk', 30), after: { ...plan('City walk', 30), startTime: '16:00:00' }, status: 'pending' },
    { id: 'p3', before: plan('Bazaar', 32), after: null, status: 'pending' },
  ]
  const answer = () => ({
    canAsk: true,
    messages: state.asked.flatMap((text, i) => [
      { id: `q${i}`, fromPerson: true, text, createdAt: '2026-12-23T10:00:00Z', sources: [], proposals: [] },
      { id: `a${i}`, fromPerson: false, text: 'Mornings are cooler, so I would go early.', createdAt: '2026-12-23T10:00:01Z', sources: ['Your trip', 'Forecast for Jaipur from Open-Meteo.com'], proposals },
    ]),
  })
  await page.route(`**/api/v1/planner/trips/${trip}/assistant**`, async (r) => {
    if (r.request().method() === 'POST') state.asked.push((r.request().postDataJSON() as { text: string }).text)
    if (r.request().method() === 'DELETE') {
      state.asked = []
      return r.fulfill({ status: 204 })
    }
    return r.fulfill({ json: answer() })
  })
  await page.route('**/assistant/suggestions/**', (r) => {
    const [, id, how] = /suggestions\/(\w+)\/(\w+)/.exec(r.request().url())!
    state.decided.push(`${id} ${how}`)
    proposals.find((p) => p.id === id)!.status = how === 'confirm' ? 'applied' : 'dismissed'
    return r.fulfill({ json: answer() })
  })
  return state
}

test.describe('trip assistant', () => {
  test.beforeEach(async ({ request }) => {
    const down = await servicesUp(request)
    test.skip(!!down, down ?? '')
  })

  test('answers after the notice is accepted, and each suggestion waits for a yes', async ({ page }) => {
    const trip = await makeTrip(page)
    const state = await scripted(page, trip)
    await page.goto(`/trips/${trip}`)
    await page.getByRole('link', { name: 'Assistant' }).click()
    await expect(page).toHaveURL(/tab=assistant/)
    await page.getByRole('button', { name: 'What will the weather be like?' }).click()
    const ask = page.getByRole('button', { name: 'Ask', exact: true })
    await expect(page.getByRole('region', { name: 'Before AI helps with your trips' })).toBeVisible()
    await expect(ask).toBeDisabled()
    await page.getByRole('checkbox', { name: /18 or over/ }).check()
    await ask.click()

    await expect(page.getByRole('log', { name: 'Conversation' })).toContainText('Mornings are cooler')
    await expect(page.getByText('Based on: Your trip; Forecast for Jaipur from Open-Meteo.com.')).toBeVisible()
    await expect(page.getByRole('region', { name: 'Before AI helps with your trips' })).toHaveCount(0)
    await expect(page.getByLabel('Your question')).toHaveValue('')
    const cards = page.getByRole('list', { name: 'Suggested changes' })
    await expect(cards).toContainText(/Time: .+ \(now .+\)/)
    await expect(cards).toContainText('Its notes and booking reference go too.')
    expect(state.decided).toEqual([])
    await accessible(page)

    await page.getByRole('button', { name: 'Yes, add Amber Fort' }).click()
    await expect(cards).toContainText('Done. Your trip has changed.')
    await expect(cards.getByRole('listitem').filter({ hasText: 'Add Amber Fort' }).first(), 'the keyboard stays where it was').toBeFocused()
    await page.getByRole('button', { name: 'No, don’t remove Bazaar' }).click()
    await expect(cards).toContainText('You turned this down.')
    await expect(page.getByRole('button', { name: 'Yes, change City walk' })).toBeVisible()
    expect(state.decided).toEqual(['p1 confirm', 'p3 dismiss'])

    await page.getByRole('button', { name: 'Clear the conversation' }).click()
    await expect(page.getByRole('log')).toHaveCount(0)
  })

  test('a trip with others says why the assistant stays out of it', async ({ page }) => {
    const trip = await makeTrip(page)
    await page.route(`**/api/v1/planner/trips/${trip}/assistant`, (r) => r.fulfill({ json: { canAsk: false, messages: [] } }))
    await page.goto(`/trips/${trip}?tab=assistant`)
    await expect(page.getByText('Only for trips you’re on alone')).toBeVisible()
    await expect(page.getByLabel('Your question')).toHaveCount(0)
    await accessible(page)
  })
})

test.describe('when the assistant fails', () => {
  test.use({ expectApiErrors: true })
  test('the question is kept, and a stale suggestion explains itself', async ({ page, request }) => {
    const down = await servicesUp(request)
    test.skip(!!down, down ?? '')
    const trip = await makeTrip(page)
    const problem = (status: number, detail: string) => ({ status, contentType: 'application/problem+json', json: { detail } })
    let failed = false
    await page.route(`**/api/v1/planner/trips/${trip}/assistant**`, (r) =>
      r.request().method() === 'POST'
        ? r.fulfill(problem(503, 'No AI service could answer just now, and nothing has changed.'))
        : r.fulfill({ json: { canAsk: true, messages: [{ id: 'a', fromPerson: false, text: 'Go early.', createdAt: '2026-12-23T10:00:01Z', sources: [], proposals: [{ id: 'p1', before: null, after: plan('Amber Fort', 31), status: failed ? 'failed' : 'pending' }] }] } }),
    )
    await page.route('**/assistant/suggestions/**', (r) => {
      failed = true
      return r.fulfill(problem(409, 'This was changed somewhere else.'))
    })
    await page.goto(`/trips/${trip}?tab=assistant`)
    await page.getByRole('checkbox', { name: /18 or over/ }).check()
    await page.getByLabel('Your question').fill('When should I go?')
    await page.getByLabel('Your question').press('Enter')
    await expect(page.getByRole('alert')).toContainText('nothing has changed')
    await expect(page.getByLabel('Your question')).toHaveValue('When should I go?')
    await page.getByRole('button', { name: 'Yes, add Amber Fort' }).click()
    await expect(page.getByText(/Not done: the trip had changed/)).toBeVisible()
    await expect(page.getByRole('button', { name: 'Yes, add Amber Fort' })).toHaveCount(0)
  })
})
