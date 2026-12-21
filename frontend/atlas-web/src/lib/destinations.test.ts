import { describe, expect, it } from 'vitest'
import { describeMonths, formatCoordinates, formatDistance, searchQueryString } from './destinations'

describe('describeMonths', () => {
  it('names a single run', () => expect(describeMonths([6, 7, 8, 9])).toBe('June to September'))
  it('joins a run across the new year', () => expect(describeMonths([10, 11, 12, 1, 2, 3])).toBe('October to March'))
  it('lists separate runs', () => expect(describeMonths([3, 4, 5, 10, 11])).toBe('March to May, October to November'))
  it('handles a single month and the whole year', () => {
    expect(describeMonths([4])).toBe('April')
    expect(describeMonths([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12])).toBe('All year')
    expect(describeMonths([])).toBe('Not set')
  })
  it('ignores order', () => expect(describeMonths([2, 12, 1, 11])).toBe('November to February'))
})

describe('formatting', () => {
  it('prints coordinates with hemispheres', () => expect(formatCoordinates(-33.86778, 151.21)).toBe('33.87° S, 151.21° E'))
  it('converts and rounds distances', () => {
    expect(formatDistance(364.6, 'km')).toBe('360 km')
    expect(formatDistance(42.4, 'km')).toBe('42 km')
    expect(formatDistance(100, 'mi')).toBe('62 mi')
  })
})

describe('searchQueryString', () => {
  it('omits empty values and repeats styles', () => {
    expect(searchQueryString({ q: '  goa ', styles: ['beaches', 'food'], budget: 2 })).toBe('?q=goa&budget=2&style=beaches&style=food')
    expect(searchQueryString({ q: '   ' })).toBe('')
  })
  it('adds the cursor last', () => expect(searchQueryString({ month: 3 }, 'abc')).toBe('?month=3&cursor=abc'))
})

describe('shouldRetry', async () => {
  const { ApiError, shouldRetry } = await import('./api')
  it('never retries a client error', () => expect(shouldRetry(0, new ApiError(404, null, 'x'))).toBe(false))
  it('retries network and server errors twice', () => {
    expect(shouldRetry(0, new ApiError(0, null, 'offline'))).toBe(true)
    expect(shouldRetry(1, new ApiError(503, null, 'down'))).toBe(true)
    expect(shouldRetry(2, new ApiError(503, null, 'down'))).toBe(false)
  })
})
