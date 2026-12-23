import { describe, expect, it } from 'vitest'
import { byMonth, describeMedia, duration, fileDay, uploadProblem, visibilityWords } from './memories'

describe('uploadProblem', () => {
  const file = (name: string, type: string, size = 1000) => ({ name, type, size })
  it('takes the photos and videos Atlas can keep', () => {
    expect(uploadProblem(file('a.jpg', 'image/jpeg'))).toBeNull()
    expect(uploadProblem(file('a.MOV', ''))).toBeNull()
    expect(uploadProblem(file('a.mp4', 'video/mp4', 99 * 1024 * 1024))).toBeNull()
  })
  it('says what is wrong with others', () => {
    expect(uploadProblem(file('IMG_1.HEIC', ''))).toMatch(/HEIC photo/)
    expect(uploadProblem(file('notes.pdf', 'application/pdf'))).toMatch(/isn’t a photo or video/)
    expect(uploadProblem(file('a.jpg', 'image/jpeg', 26 * 1024 * 1024))).toMatch(/25 MB for a photo/)
    expect(uploadProblem(file('a.mp4', 'video/mp4', 101 * 1024 * 1024))).toMatch(/100 MB for a video/)
  })
})

describe('fileDay', () => {
  const now = new Date(2026, 11, 23, 12)
  it('uses the day the file was made, and today when that makes no sense', () => {
    expect(fileDay(new Date(2024, 2, 5, 9).getTime(), now)).toBe('2024-03-05')
    expect(fileDay(new Date(2030, 0, 1).getTime(), now)).toBe('2026-12-23')
  })
})

describe('byMonth', () => {
  it('groups neighbours and keeps the order', () => {
    const groups = byMonth([{ date: '2026-12-23' }, { date: '2026-12-01' }, { date: '2026-10-05' }])
    expect(groups.map((g) => [g.month, g.items.length])).toEqual([['2026-12', 2], ['2026-10', 1]])
  })
})

describe('words', () => {
  it('names media for people who cannot see it', () => {
    const base = { kind: 'photo' as const, caption: null, place: null, date: '2024-03-05' }
    expect(describeMedia({ ...base, caption: 'Sunset' })).toBe('Photo: Sunset')
    expect(describeMedia({ ...base, kind: 'video', place: 'Palolem' })).toMatch(/^Video in Palolem, .*5 March/)
  })
  it('formats durations', () => {
    expect([duration(5), duration(65), duration(3725)]).toEqual(['0:05', '1:05', '1:02:05'])
  })
  it('says who can see something', () => {
    const trip = { id: '1', title: 'Goa' }
    expect(visibilityWords({ visibility: 'private', trip, isMine: true, author: 'Asha' })).toBe('Only you')
    expect(visibilityWords({ visibility: 'trip', trip, isMine: true, author: 'Asha' })).toBe('Shared with the people on Goa')
    expect(visibilityWords({ visibility: 'trip', trip, isMine: false, author: 'Asha' })).toBe('Shared by Asha')
  })
})
