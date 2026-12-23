import { describe, expect, it } from 'vitest'
import { ago, count, itemsOf, itineraryProblem, withPost, type Post } from './community'

const post = (id: string, likes = 0) => ({ id, likes, liked: false }) as Post

describe('community', () => {
  it('changes a post wherever it shows and leaves the rest as it was', () => {
    const feed = { pages: [{ items: [post('a'), post('b')], nextCursor: null }, { items: [post('c')], nextCursor: null }], pageParams: [''] }
    const next = withPost(feed, 'b', (p) => ({ ...p, likes: 1 }))
    expect(next.pages[0]!.items[1]!.likes).toBe(1)
    expect(next.pages[1]).toBe(feed.pages[1])
    expect(feed.pages[0]!.items[1]!.likes).toBe(0)
    expect(withPost(post('b'), 'b', (p) => ({ ...p, likes: 2 })).likes).toBe(2)
    const list = { collection: { id: 'x' }, items: [{ id: 'i', place: null, post: post('b') }], unavailable: 0, version: 1 }
    expect(withPost(list, 'b', (p) => ({ ...p, likes: 3 })).items[0]!.post.likes).toBe(3)
    expect(withPost(feed, 'none', (p) => ({ ...p, likes: 9 }))).toBe(feed)
    expect(withPost(undefined, 'b', (p) => p)).toBeUndefined()
  })

  it('shows an item once when it moved to the next page', () => {
    expect(itemsOf([{ items: [{ id: 'a' }, { id: 'b' }], nextCursor: 'x' }, { items: [{ id: 'b' }, { id: 'c' }], nextCursor: null }]).map((i) => i.id)).toEqual(['a', 'b', 'c'])
    expect(itemsOf(undefined)).toEqual([])
  })

  it('says how long ago', () => {
    const now = new Date(2026, 5, 15, 12, 0)
    const at = (minutes: number) => ago(new Date(now.getTime() - minutes * 60_000).toISOString(), now)
    expect([at(0), at(-3), at(5), at(130)]).toEqual(['Just now', 'Just now', '5 min ago', '2 h ago'])
    expect(at(3 * 24 * 60)).toBe('12 Jun')
    expect(at(400 * 24 * 60)).toMatch(/2025$/)
  })

  it('counts in words', () => {
    expect([count(1, 'reply', 'replies'), count(0, 'reply', 'replies'), count(123456, 'post')]).toEqual(['1 reply', '0 replies', '1,23,456 posts'])
  })

  it('knows when an itinerary is not ready', () => {
    expect(itineraryProblem([{ title: null, items: [] }])).toMatch(/at least one/)
    expect(itineraryProblem([{ title: null, items: [{ title: ' ', kind: 'sight', place: null }] }])).toMatch(/name/)
    expect(itineraryProblem([{ title: null, items: [{ title: 'Fort', kind: 'sight', place: null }] }, { title: null, items: [] }])).toBeUndefined()
  })
})
