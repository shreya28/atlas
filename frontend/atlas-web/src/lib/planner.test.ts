import { describe, expect, it } from 'vitest'
import { describeChange, planEnd, planLength } from './planner'

describe('planLength', () => {
  it('counts both the first and the last day', () => expect(planLength('2027-02-27', '2027-03-02')).toEqual({ days: 4 }))
  it('accepts one day and fourteen, not fifteen', () => {
    expect(planLength('2027-01-01', '2027-01-01').error).toBeUndefined()
    expect(planLength('2027-01-01', '2027-01-14').error).toBeUndefined()
    expect(planLength('2027-01-01', '2027-01-15').error).toMatch(/up to 14 days/)
  })
  it('explains dates that are missing or the wrong way round', () => {
    expect(planLength('', '2027-01-01').error).toBeDefined()
    expect(planLength('2027-01-02', '2027-01-01').error).toMatch(/ends before/)
  })
})

it('planEnd is the last day, across a month end', () => expect(planEnd('2027-01-30', 3)).toBe('2027-02-01'))

it('describes every kind of change', () => {
  const change = (type: Parameters<typeof describeChange>[0]['type'], title = 'Tea stop') => describeChange({ type, itemId: 'a1', title, day: 2 })
  expect(change('added')).toBe('Added Tea stop to day 2')
  expect(change('removed')).toBe('Removed Tea stop from day 2')
  expect(change('moved')).toBe('Moved Tea stop to day 2')
  expect(change('changed')).toBe('Changed Tea stop on day 2')
  expect(change('retitled', 'Forts')).toBe('Renamed day 2 to Forts')
  expect(change('retitled', '')).toBe('Removed the name of day 2')
})
