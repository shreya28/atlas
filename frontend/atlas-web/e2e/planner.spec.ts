import AxeBuilder from '@axe-core/playwright'
import type { Page } from '@playwright/test'
import { createVerifiedUser, servicesUp, signInThroughUi } from './accounts'
import { expect as baseExpect, test } from './fixtures'

const expect = baseExpect.configure({ timeout: 15_000 })

async function noIssues(page: Page) {
  const { violations } = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21aa', 'wcag22aa']).analyze()
  expect(violations.map((v) => `${v.id}: ${v.nodes[0]?.html}`)).toEqual([])
}

const fits = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth)

/** Makes a plan for Jaipur without AI, so the test needs no provider. */
async function makePlan(page: Page) {
  await page.goto('/planner?place=jaipur')
  await page.getByText('Without AI', { exact: true }).click()
  await page.getByRole('button', { name: 'Make my plan' }).click()
  await expect(page.getByRole('heading', { level: 1, name: '3 days in Jaipur' })).toBeVisible()
}

/** Answers AI calls from the test itself: browser tests never send anything to an AI provider. */
async function scriptAi(page: Page, change: (plan: Record<string, never> & { [k: string]: unknown }, text: string) => object) {
  await page.route('**/api/v1/planner/plans/*/chat', async (route) => {
    const url = route.request().url().replace(/\/chat$/, '')
    const plan = await (await page.request.get(url)).json()
    const { text } = route.request().postDataJSON() as { text: string }
    await route.fulfill({ json: { ...plan, ...change(plan, text) } })
  })
}

test.describe('trip planner', () => {
  test.beforeEach(async ({ request, page }) => {
    const missing = await servicesUp(request)
    test.skip(missing !== null, missing ?? '')
    const user = await createVerifiedUser(request, 'Plan Tester')
    await signInThroughUi(page, user.email)
  })

  test('make a plan, change it by hand, undo, and save it as a trip', async ({ page }) => {
    test.slow()
    await page.goto('/destinations/jaipur')
    await page.getByRole('link', { name: 'Get a day-by-day plan' }).click()
    await expect(page.getByText('Jaipur, India')).toBeVisible()
    await makePlan(page)
    await expect(page.getByText('built from the Atlas catalogue, without AI')).toBeVisible()
    const day2 = page.getByRole('list', { name: 'Plans for day 2' })
    const before = await day2.getByRole('listitem').count()

    await page.getByRole('button', { name: 'Add to day 1' }).click()
    const dialog = page.getByRole('dialog')
    await dialog.getByLabel('What').fill('Tea at a rooftop café')
    await dialog.getByLabel('Day').selectOption('2')
    await dialog.getByLabel('Kind').selectOption('food')
    await dialog.getByLabel('From').fill('18:30')
    await dialog.getByLabel('Until').fill('18:00')
    await dialog.getByLabel('Estimated cost (INR)').fill('400')
    await expect(dialog.getByText('The end must be after the start.')).toBeVisible()
    await dialog.getByLabel('Until').fill('19:15')
    await dialog.getByRole('button', { name: 'Add', exact: true }).click()
    await expect(dialog).toBeHidden()

    const changes = page.getByRole('region', { name: 'Latest changes' })
    await expect(changes).toContainText('Added Tea at a rooftop café to day 2')
    await expect(day2.getByRole('listitem')).toHaveCount(before + 1)
    await expect(page.getByText('₹400').first()).toBeVisible()

    // A reload keeps the plan and still shows what changed.
    await page.reload()
    await expect(changes).toContainText('Added Tea at a rooftop café to day 2')
    await changes.getByRole('button', { name: 'Undo' }).click()
    await expect(changes).toContainText('Removed Tea at a rooftop café from day 2')
    await expect(day2.getByRole('listitem')).toHaveCount(before)
    await expect(changes.getByRole('button', { name: 'Undo' })).toBeHidden()

    await page.getByRole('button', { name: 'Save to My trips' }).click()
    await expect(page).toHaveURL(/\/trips\/[0-9a-f-]{36}$/)
    await expect(page.getByRole('heading', { level: 1, name: 'Trip to Jaipur' })).toBeVisible()
    await expect(page.getByRole('list', { name: 'Plans for day 2' }).getByRole('listitem')).toHaveCount(before)

    await page.goto('/planner')
    const mine = page.getByRole('list', { name: 'Your plans' })
    await expect(mine).toContainText('Saved to My trips')
    await mine.getByRole('link', { name: 'Jaipur' }).click()
    await expect(page.getByRole('link', { name: 'Open the trip' })).toBeVisible()
    await page.getByRole('button', { name: 'Delete this plan' }).click()
    await page.getByRole('dialog').getByRole('button', { name: 'Delete plan' }).click()
    await expect(page.getByText('Plans you make are kept here')).toBeVisible()
  })

  test('nothing is sent to AI until the notice is accepted, and Settings can stop it', async ({ page }) => {
    let made = 0
    await page.route('**/api/v1/planner/plans', async (route) => {
      if (route.request().method() !== 'POST') return route.continue()
      made++
      const body = route.request().postDataJSON() as { useAi: boolean }
      expect(body.useAi).toBe(true)
      return route.continue({ postData: JSON.stringify({ ...body, useAi: false }) })
    })
    await page.goto('/planner?place=jaipur')
    await expect(page.getByRole('region', { name: 'Before AI helps with your trips' })).toBeVisible()
    await page.getByRole('button', { name: 'Make my plan' }).click()
    await expect(page.getByText('Tick this to plan with AI')).toBeVisible()
    expect(made).toBe(0)

    await page.getByRole('checkbox', { name: /18 or over/ }).check()
    await page.getByRole('button', { name: 'Make my plan' }).click()
    await expect(page.getByRole('heading', { level: 1, name: '3 days in Jaipur' })).toBeVisible()
    expect(made).toBe(1)

    await page.goto('/settings')
    await page.getByRole('button', { name: 'Stop using AI for my trips' }).click()
    await expect(page.getByText('Off. Nothing is sent.')).toBeVisible()
    await page.goto('/planner?place=jaipur')
    await expect(page.getByRole('region', { name: 'Before AI helps with your trips' })).toBeVisible()
  })

  test('chat shows the question, the answer and exactly what changed', async ({ page }) => {
    await makePlan(page)
    await scriptAi(page, (plan, text) => ({
      revision: 2,
      usesAi: true,
      messages: [
        { id: 'm1', fromPerson: true, text, createdAt: '2026-12-23T10:00:00Z' },
        { id: 'm2', fromPerson: false, text: 'I added a sunset stop.', createdAt: '2026-12-23T10:00:01Z' },
      ],
      changes: [{ type: 'added', itemId: 'a99', title: 'Sunset view', day: 1 }],
      days: (plan.days as { number: number; items: object[] }[]).map((d) =>
        d.number === 1 ? { ...d, items: [...d.items, { id: 'a99', title: 'Sunset view', kind: 'sight', startTime: '17:30:00', endTime: null, place: null, estimatedCost: 0, notes: null, verified: false }] } : d,
      ),
    }))
    const box = page.getByLabel('What would you like to change?')
    await box.fill('Add a sunset stop')
    await expect(page.getByRole('button', { name: 'Send' })).toBeDisabled()
    await page.getByRole('checkbox', { name: /18 or over/ }).check()
    await box.press('Enter')
    const log = page.getByRole('log', { name: 'Conversation' })
    await expect(log).toContainText('Add a sunset stop')
    await expect(log).toContainText('I added a sunset stop.')
    await expect(box).toHaveValue('')
    await expect(page.getByRole('region', { name: 'Latest changes' })).toContainText('Added Sunset view to day 1')
    await expect(page.getByRole('list', { name: 'Plans for day 1' }).getByRole('listitem').last()).toContainText('New')
    await expect(page.getByText('AI suggested this plan, and it can be wrong.')).toBeVisible()
  })

  test.describe('when AI fails', () => {
    test.use({ expectApiErrors: true })

    test('the message says so and the text is kept', async ({ page }) => {
      await makePlan(page)
      await page.route('**/api/v1/planner/plans/*/chat', (route) =>
        route.fulfill({ status: 503, contentType: 'application/problem+json', json: { detail: 'No AI service could answer just now, so your plan hasn’t changed.', errorCode: 'planner.ai_unavailable' } }),
      )
      await page.getByRole('checkbox', { name: /18 or over/ }).check()
      const box = page.getByLabel('What would you like to change?')
      await box.fill('Add lunch')
      await page.getByRole('button', { name: 'Send' }).click()
      await expect(page.getByRole('alert')).toContainText('your plan hasn’t changed')
      await expect(box).toHaveValue('Add lunch')
    })
  })

  test('the form explains what is missing', async ({ page }) => {
    await page.goto('/planner')
    await page.getByText('Without AI', { exact: true }).click()
    await page.getByLabel('Last day').fill('2020-01-01')
    await page.getByRole('button', { name: 'Make my plan' }).click()
    await expect(page.getByText('Choose where you’re going.')).toBeVisible()
    await expect(page.getByText('The trip ends before it starts.')).toBeVisible()
  })

  for (const theme of ['light', 'dark'] as const) {
    test(`form and plan are accessible and fit the screen, ${theme}`, async ({ page }) => {
      test.slow()
      await page.emulateMedia({ colorScheme: theme, reducedMotion: 'reduce' })
      await page.goto('/planner?place=jaipur')
      await expect(page.getByRole('region', { name: 'Before AI helps with your trips' })).toBeVisible()
      await noIssues(page)
      expect(await fits(page)).toBe(true)
      await makePlan(page)
      await page.getByRole('button', { name: /^Remove / }).first().click()
      await expect(page.getByRole('region', { name: 'Latest changes' })).toBeVisible()
      await noIssues(page)
      expect(await fits(page)).toBe(true)
      await page.getByRole('button', { name: 'Add to day 1' }).click()
      await noIssues(page)
    })
  }
})
