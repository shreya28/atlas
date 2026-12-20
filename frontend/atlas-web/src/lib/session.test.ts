import { describe, expect, it } from 'vitest'
import { safeNext } from './session'

describe('safeNext', () => {
  it.each([
    ['/trips', '/trips'],
    ['/profile?tab=photo', '/profile?tab=photo'],
  ])('keeps the same-site path %s', (raw, expected) => expect(safeNext(raw)).toBe(expected))

  it.each([null, '', 'https://evil.example', '//evil.example/x', '/\\evil.example', 'javascript:alert(1)', '/sign-in', '/sign-up?next=/x'])(
    'falls back for %s',
    (raw) => expect(safeNext(raw)).toBe('/discover'),
  )
})
