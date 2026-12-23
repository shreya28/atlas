import AxeBuilder from '@axe-core/playwright'
import {
  apiUp,
  createVerifiedUser,
  servicesUp,
  signInThroughUi,
} from './accounts'
import { expect as baseExpect, settleTheme, test } from './fixtures'

const expect = baseExpect.configure({ timeout: 15_000 })
const cards = (page: import('@playwright/test').Page) =>
  page.getByRole('article')

test.describe('without the API', () => {
  test.use({ expectApiErrors: true })

  test('destinations show a designed error with a working retry', async ({
    page,
  }) => {
    let fail = true
    await page.route('**/api/v1/destinations?**', (route) =>
      fail ? route.abort() : route.fallback(),
    )
    await page.route('**/api/v1/destinations', (route) =>
      fail ? route.abort() : route.fallback(),
    )
    await page.goto('/destinations')
    const alert = page
      .getByRole('alert')
      .filter({ hasText: 'We couldn’t load destinations' })
    await expect(alert).toBeVisible()
    await expect(alert).toContainText('could not reach the server')

    fail = false
    await page.route('**/api/v1/destinations**', (route) =>
      route.fulfill({
        json: {
          items: [
            {
              slug: 'sample-town',
              name: 'Sample Town',
              kind: 'town',
              countryCode: 'IN',
              countryName: 'India',
              continent: 'Asia',
              summary: 'A stand-in place used only by this test.',
              budgetLevel: 2,
              bestMonths: [1, 2],
              styles: ['culture'],
              latitude: 10,
              longitude: 20,
              isSaved: false,
            },
          ],
          total: 1,
          nextCursor: null,
        },
      }),
    )
    await alert.getByRole('button', { name: 'Try again' }).click()
    await expect(cards(page)).toHaveCount(1)
    await expect(page.getByText('1 place', { exact: true })).toBeVisible()
  })

  test('an unknown place says so and offers the search', async ({ page }) => {
    await page.route('**/api/v1/destinations/atlantis', (route) =>
      route.fulfill({
        status: 404,
        json: {
          status: 404,
          errorCode: 'destinations.not_found',
          detail: 'We couldn’t find that place.',
        },
      }),
    )
    await page.goto('/destinations/atlantis')
    await expect(page.getByText('We couldn’t find that place')).toBeVisible()
    await page.getByRole('link', { name: 'Search destinations' }).click()
    await expect(page).toHaveURL(/\/destinations$/)
  })
})

test.describe('catalogue', () => {
  test.beforeEach(async ({ request }) => {
    test.skip(!(await apiUp(request)), 'The API is not running.')
  })

  test('search tolerates typos, and filters live in the address bar', async ({
    page,
  }) => {
    await page.goto('/destinations')
    await expect(page.getByText('67 places', { exact: true })).toBeVisible()

    await page.getByLabel('Search destinations').fill('kyto')
    await expect(page).toHaveURL(/q=kyto/)
    await expect(cards(page).first().getByRole('heading')).toHaveText('Kyoto')

    await page.getByLabel('Search destinations').fill('')
    await page.getByLabel('Continent').selectOption('Asia')
    await page.getByLabel('Budget').selectOption('1')
    await page
      .getByRole('button', { name: 'Food and drink', exact: true })
      .click()
    await expect(page).toHaveURL(/continent=Asia/)
    await expect(page).toHaveURL(/budget=1/)
    await expect(page).toHaveURL(/style=food/)
    await expect(
      page.getByRole('button', { name: 'Food and drink', exact: true }),
    ).toHaveAttribute('aria-pressed', 'true')
    // Seeded catalogue: six shoestring places in Asia are good for food.
    await expect(page.getByText('6 places', { exact: true })).toBeVisible()
    const filtered = 6
    await expect(cards(page)).toHaveCount(filtered)
    await expect(cards(page).getByText(/^(Moderate|Comfortable|Premium)$/)).toHaveCount(0)

    // The search survives a reload, because it lives in the URL.
    await page.reload()
    await expect(page.getByLabel('Continent')).toHaveValue('Asia')
    await expect(cards(page)).toHaveCount(filtered)

    await page.getByLabel('Search destinations').fill('zzqx')
    await expect(page.getByText('No places match')).toBeVisible()
    await page
      .getByRole('button', { name: 'Clear search and filters' })
      .last()
      .click()
    await expect(page.getByText('67 places', { exact: true })).toBeVisible()
    await expect(page).toHaveURL(/\/destinations$/)
  })

  test('a description that no place has word for word gets suggestions', async ({
    page,
  }) => {
    await page.goto('/destinations?q=sandy+beaches+and+nightlife+please')
    await expect(page.getByText('No places match')).toBeVisible()
    const suggestions = page.getByRole('region', { name: 'Places that may fit' })
    await expect(suggestions.getByRole('article').first()).toBeVisible()
    expect(await suggestions.getByRole('article').count()).toBeLessThanOrEqual(6)
    for (const colorScheme of ['dark', 'light'] as const) {
      await settleTheme(page, colorScheme)
      const { violations } = await new AxeBuilder({ page })
        .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'])
        .disableRules('label-content-name-mismatch')
        .analyze()
      expect(violations.map((v) => v.id)).toEqual([])
    }
    // With a filter on, "try fewer filters" is the better advice.
    await page.goto('/destinations?q=sandy+beaches+and+nightlife+please&continent=Asia')
    await expect(page.getByText('No places match')).toBeVisible()
    await expect(suggestions).toHaveCount(0)
  })

  test('the catalogue pages with “Show more places”', async ({ page }) => {
    await page.goto('/destinations')
    await expect(cards(page)).toHaveCount(24)
    await page.getByRole('button', { name: 'Show more places' }).click()
    await expect(cards(page)).toHaveCount(48)
    await page.getByRole('button', { name: 'Show more places' }).click()
    await expect(cards(page)).toHaveCount(67)
    await expect(
      page.getByRole('button', { name: 'Show more places' }),
    ).toHaveCount(0)
  })

  test('a place shows when to go, nearby places and its sources', async ({
    page,
  }) => {
    await page.goto('/destinations?q=kyoto')
    await cards(page)
      .first()
      .getByRole('link', { name: 'Kyoto', exact: true })
      .click()
    await expect(page).toHaveURL(/\/destinations\/kyoto$/)
    await expect(
      page.getByRole('heading', { level: 1, name: 'Kyoto' }),
    ).toBeVisible()
    await expect(
      page
        .getByRole('img', {
          name: 'Best months: March to May, October to November',
        })
        .first(),
    ).toBeVisible()
    await expect(page.getByText(/^\d[\d,]* km away$/).first()).toHaveText(
      /^3\d0 km away$/,
    )
    await expect(
      page
        .getByRole('list', { name: 'Sources' })
        .getByRole('link', { name: /Wikidata/ }),
    ).toHaveAttribute(
      'href',
      /^https:\/\/www\.wikidata\.org\/wiki\/Q\d+$/,
    )

    // Guests are asked to sign in to save, and come back here afterwards.
    await expect(
      page.getByRole('link', { name: 'Sign in to save Kyoto' }),
    ).toHaveAttribute('href', '/sign-in?next=%2Fdestinations%2Fkyoto')
  })

  test('discover shows what is in season and links to the catalogue', async ({
    page,
  }) => {
    await page.goto('/discover')
    const month = new Date().toLocaleString('en-GB', { month: 'long' })
    const row = page.getByRole('region', { name: `Good in ${month}` })
    await expect(row.getByRole('article').first()).toBeVisible()
    await page.getByRole('link', { name: /^Asia/ }).click()
    await expect(page).toHaveURL(/continent=Asia/)
    // By role: while the pages change over, Discover's "By continent" section matches the label too.
    await expect(page.getByRole('combobox', { name: 'Continent' })).toHaveValue('Asia')
  })
})

test.describe('bucket list', () => {
  test.beforeEach(async ({ request }) => {
    const missing = await servicesUp(request)
    test.skip(missing !== null, missing ?? '')
    test.slow()
  })

  test('a traveller saves places, builds a collection, renames it and deletes it', async ({
    page,
    request,
  }) => {
    const user = await createVerifiedUser(request, 'Bucket Lister')
    await signInThroughUi(page, user.email)

    await page.goto('/bucket-list')
    await expect(page.getByText('Nothing saved yet')).toBeVisible()

    await page.goto('/destinations/hampi')
    await page.getByRole('button', { name: 'Save', exact: true }).click()
    await expect(
      page.getByRole('button', { name: 'Saved', exact: true }),
    ).toHaveAttribute('aria-pressed', 'true')

    await page.getByRole('button', { name: 'Add to a collection' }).click()
    const dialog = page.getByRole('dialog')
    await dialog
      .getByLabel('Name your first collection')
      .fill('Ruins and rocks')
    await dialog.getByRole('button', { name: 'Create' }).click()
    await expect(
      dialog.getByRole('checkbox', { name: /Ruins and rocks/ }),
    ).toHaveAttribute('aria-checked', 'true')
    await dialog.getByRole('button', { name: 'Done' }).click()
    await expect(
      page.getByRole('link', { name: 'Ruins and rocks' }),
    ).toBeVisible()

    // Save a second place straight from a card in the search results.
    await page.goto('/destinations?q=petra')
    const saved = page.waitForResponse((r) => r.url().endsWith('/me/saved-places/petra') && r.request().method() === 'PUT')
    await cards(page).first().getByRole('button', { name: 'Save Petra to your bucket list' }).click()
    expect((await saved).status()).toBe(204)
    await expect(
      cards(page)
        .first()
        .getByRole('button', { name: 'Remove Petra from your bucket list' }),
    ).toBeVisible()

    await page.goto('/bucket-list')
    await expect(
      page.getByRole('heading', { name: /Saved places/ }),
    ).toContainText('2')
    await page.getByRole('link', { name: /Ruins and rocks/ }).click()
    await expect(
      page.getByRole('heading', { level: 1, name: 'Ruins and rocks' }),
    ).toBeVisible()
    await expect(cards(page)).toHaveCount(1)

    await page.getByRole('button', { name: 'Rename' }).click()
    await page.getByRole('dialog').getByLabel('Name').fill('Stone cities')
    await page
      .getByRole('dialog')
      .getByRole('button', { name: 'Save changes' })
      .click()
    await expect(
      page.getByRole('heading', { level: 1, name: 'Stone cities' }),
    ).toBeVisible()

    await page
      .getByRole('button', { name: 'Remove Hampi from Stone cities' })
      .click()
    await expect(
      page.getByText('No places in this collection yet'),
    ).toBeVisible()

    await page.getByRole('button', { name: 'Delete' }).click()
    await page
      .getByRole('dialog')
      .getByRole('button', { name: 'Delete collection' })
      .click()
    await expect(page).toHaveURL(/\/bucket-list$/)
    await expect(page.getByText('No collections yet')).toBeVisible()
    // Saved places are untouched by deleting a collection.
    await expect(
      page.getByRole('heading', { name: /Saved places/ }),
    ).toContainText('2')
  })

  test.describe(() => {
    // The browser logs the deliberate 404 as a failed resource; the page's designed state is what counts.
    test.use({ expectApiErrors: true })

    test('someone else’s collection link shows not found', async ({
      page,
      request,
    }) => {
      const user = await createVerifiedUser(request, 'Nosy Neighbour')
      await signInThroughUi(page, user.email)
      await page.goto(`/bucket-list/${crypto.randomUUID()}`)
      await expect(
        page.getByText('We couldn’t find that collection'),
      ).toBeVisible()
    })
  })
})

for (const theme of ['light', 'dark'] as const) {
  test(`destination pages pass axe in ${theme} theme`, async ({
    page,
    request,
  }) => {
    const missing = await servicesUp(request)
    test.skip(missing !== null, missing ?? '')
    test.slow()
    await page.addInitScript(
      (t) => localStorage.setItem('atlas.theme', t),
      theme,
    )
    const axe = async () => {
      const results = await new AxeBuilder({ page })
        .withTags(['wcag2a', 'wcag2aa', 'wcag21aa', 'wcag22aa'])
        .analyze()
      return results.violations.map(
        (v) =>
          `${page.url()} ${v.id}: ${v.nodes.length} node(s) — ${v.nodes[0]?.target}`,
      )
    }

    const violations: string[] = []
    const visit = async (path: string) => {
      await page.goto(path)
      await page.getByRole('heading', { level: 1 }).waitFor()
      await expect(page.getByTestId(/loading/)).toHaveCount(0)
      await expect(page.locator('.animate-pulse')).toHaveCount(0)
      violations.push(...(await axe()))
    }
    await visit('/discover')
    await visit('/destinations?style=beaches')
    await visit('/destinations/kyoto')

    const user = await createVerifiedUser(request, 'Axe Bucket')
    await signInThroughUi(page, user.email)
    await visit('/bucket-list')
    await page.goto('/destinations/goa')
    await page.getByRole('button', { name: 'Add to a collection' }).click()
    await page
      .getByRole('dialog')
      .getByLabel('Name your first collection')
      .waitFor()
    violations.push(...(await axe()))
    expect(violations).toEqual([])
  })
}
