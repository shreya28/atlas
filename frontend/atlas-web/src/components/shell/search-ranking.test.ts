import { describe, expect, it } from 'vitest'
import { rankPages, scorePage } from './search-ranking'

describe('page search ranking', () => {
  it('puts a page-name match above a description match', () => {
    const results = rankPages('budget')
    expect(results[0]?.label).toBe('Budget & expenses')
    expect(results.map((r) => r.label)).toContain('Destinations') // still found via its description
  })

  it('matches the start of any word in the name', () => {
    expect(rankPages('planner')[0]?.label).toBe('AI trip planner')
    expect(rankPages('expenses')[0]?.label).toBe('Budget & expenses')
  })

  it('is case- and whitespace-insensitive', () => {
    expect(rankPages('  MAP ')[0]?.label).toBe('Interactive map')
  })

  it('returns nothing for empty or unmatched queries', () => {
    expect(rankPages('')).toEqual([])
    expect(rankPages('zzzz')).toEqual([])
  })

  it('scores tiers in the documented order', () => {
    const item = { label: 'Travel journal', summary: 'Write about your journeys.' }
    expect(scorePage(item, 'travel')).toBeGreaterThan(scorePage(item, 'journal'))
    expect(scorePage(item, 'journal')).toBeGreaterThan(scorePage(item, 'ourn'))
    expect(scorePage(item, 'ourn')).toBeGreaterThan(scorePage(item, 'write'))
  })
})
