import AxeBuilder from '@axe-core/playwright'
import { expect, test } from './fixtures'

// WCAG 2.2 AA automated checks (colour contrast, names, landmarks) in both themes.
for (const theme of ['light', 'dark'] as const) {
  for (const path of ['/', '/discover', '/settings']) {
    test(`${path} passes axe in ${theme} theme`, async ({ page }) => {
      await page.addInitScript((t) => localStorage.setItem('atlas.theme', t), theme)
      await page.goto(path)
      await page.waitForTimeout(800) // let the hero route animation settle
      const results = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21aa', 'wcag22aa']).analyze()
      expect(results.violations.map((v) => `${v.id}: ${v.nodes.length} node(s) — ${v.nodes[0]?.target}`)).toEqual([])
    })
  }
}
