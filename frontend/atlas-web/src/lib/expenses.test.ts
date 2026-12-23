import { describe, expect, it } from 'vitest'
import { balanceWords, columnsByDay, digitsOf, leftOver, money, parseAmount, ticks, transferWords, type LedgerPerson } from './expenses'

describe('money', () => {
  it('shows every currency with its own decimals', () => {
    expect(money(125000.5, 'INR')).toBe('₹1,25,000.50')
    expect(money(1200, 'INR')).toBe('₹1,200')
    expect(money(1.234, 'KWD')).toContain('1.234')
    expect([digitsOf('JPY'), digitsOf('KWD'), digitsOf('EUR')]).toEqual([0, 3, 2])
  })

  it.each([
    ['1200', 1200],
    ['1,25,000.50', 125000.5],
    ['1,250', 1250],
    [' 0.5 ', 0.5],
    ['', null],
    ['12,5', null],
    ['-5', null],
    ['1e5', null],
    ['12.5.1', null],
    ['twelve', null],
  ])('reads %j as %j', (typed, value) => expect(parseAmount(typed)).toBe(value))

  it('counts what is left without floating-point dust', () => {
    expect(leftOver(0.3, [0.1, 0.2], 2)).toBe(0)
    expect(leftOver(100, [33.33, 33.33, null], 2)).toBe(33.34)
    expect(leftOver(100, [60, 50], 2)).toBe(-10)
  })
})

describe('words', () => {
  const people: LedgerPerson[] = [
    { id: 'a', name: 'Asha Rao', isMember: true, isYou: true },
    { id: 'r', name: 'Ravi Menon', isMember: true, isYou: false },
  ]
  it('speaks to the person reading', () => {
    expect(transferWords(people, { from: 'a', to: 'r' })).toBe('You pay Ravi Menon')
    expect(transferWords(people, { from: 'r', to: 'a' })).toBe('Ravi Menon pays you')
    expect(transferWords(people, { from: 'r', to: 'a' }, true)).toBe('Ravi Menon paid you')
    expect(balanceWords(-50, 'INR', true)).toBe('You owe ₹50')
    expect(balanceWords(50, 'INR', false)).toBe('Gets back ₹50')
    expect(balanceWords(0, 'INR', false)).toBe('Settled up')
  })
})

describe('spending by day', () => {
  it('has a column for every day, and one for what was paid before and after', () => {
    const columns = columnsByDay([{ date: '2026-11-01', spent: 900 }, { date: '2027-01-05', spent: 10 }, { date: '2027-01-07', spent: 30 }, { date: '2027-01-09', spent: 5 }], '2027-01-05', '2027-01-07')
    expect(columns.map((c) => [c.short, c.spent])).toEqual([['Before', 900], ['1', 10], ['2', 0], ['3', 30], ['After', 5]])
  })

  it('goes by week on a long trip', () => {
    const columns = columnsByDay([{ date: '2027-02-10', spent: 7 }], '2027-01-01', '2027-02-10')
    expect(columns).toHaveLength(6)
    expect(columns[5].spent).toBe(7)
  })

  it.each([[7, [0, 5, 10]], [950, [0, 500, 1000]], [6000, [0, 2000, 4000, 6000]], [0, [0]]])('has round ticks up to %d', (max, expected) => expect(ticks(max)).toEqual(expected))
})
