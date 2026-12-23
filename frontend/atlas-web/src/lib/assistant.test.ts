import { describe, expect, it } from 'vitest'
import { suggestionDetails, suggestionTitle, type ItemPlan, type Suggestion } from './assistant'

const walk: ItemPlan = { date: '2027-01-10', title: 'City walk', kind: 'experience', startTime: '10:00:00', endTime: '12:00:00', place: 'Old city', estimatedCost: 300 }
const make = (before: ItemPlan | null, after: ItemPlan | null): Suggestion => ({ id: '1', status: 'pending', before, after })

describe('suggestions', () => {
  it('says what it is about', () => {
    expect([make(null, walk), make(walk, { ...walk, title: 'Tour' }), make(walk, null)].map(suggestionTitle)).toEqual(['Add City walk', 'Change City walk', 'Remove City walk'])
  })

  it('lists every field that a change touches, and no other', () => {
    const after: ItemPlan = { date: '2027-01-11', title: 'Tour', kind: 'sight', startTime: null, endTime: null, place: null, estimatedCost: 0 }
    const lines = suggestionDetails(make(walk, after), 'INR')
    expect(lines.map((l) => l.split(':')[0])).toEqual(['Name', 'Day', 'Time', 'Kind', 'Place', 'Cost'])
    expect(lines[0]).toBe('Name: Tour (now City walk)')
    expect(lines[5]).toContain('free (now about')
    expect(suggestionDetails(make(walk, { ...walk, place: 'Bazaar' }), 'INR')).toEqual(['Place: Bazaar (now Old city)'])
  })

  it('shows all of a new item', () => {
    const lines = suggestionDetails(make(null, walk), 'INR')
    expect(lines).toHaveLength(5)
    expect(lines).toContain('Old city')
  })
})
