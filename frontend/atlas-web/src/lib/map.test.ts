import { describe, expect, it } from 'vitest'
import { formatDistance } from './destinations'
import { boundsOf, inBounds, sightLine } from './map'

describe('short distances', () => {
  it('uses metres under a kilometre, rounded to 50 m', () => {
    expect(formatDistance(0.43, 'km')).toBe('450 m')
    expect(formatDistance(0.06, 'km')).toBe('50 m')
    expect(formatDistance(0, 'km')).toBe('under 50 m')
    expect(formatDistance(0, 'mi')).toBe('under 0.1 mi')
  })
  it('keeps one decimal under 10', () => {
    expect(formatDistance(3.26, 'km')).toBe('3.3 km')
    expect(formatDistance(1, 'mi')).toBe('0.6 mi')
  })
})

describe('bounds', () => {
  it('fits every point and is null for none', () => {
    expect(boundsOf([])).toBeNull()
    expect(boundsOf([{ latitude: 10, longitude: 20 }, { latitude: -5, longitude: 30 }])).toEqual([20, -5, 30, 10])
  })
  it('handles a view across the antimeridian', () => {
    const pacific: [number, number, number, number] = [170, -50, -170, 0]
    expect(inBounds({ latitude: -41, longitude: 174.8 }, pacific)).toBe(true) // Wellington side
    expect(inBounds({ latitude: -20, longitude: -175 }, pacific)).toBe(true) // Tonga side
    expect(inBounds({ latitude: -33.9, longitude: 151.2 }, pacific)).toBe(false) // Sydney
  })
})

describe('sight lines', () => {
  it('does not repeat the kind', () => {
    expect(sightLine('museum', 'museum in Jaipur, Rajasthan, India')).toBe('Museum in Jaipur, Rajasthan, India')
    expect(sightLine('historic', 'palace in Jaipur')).toBe('Historic site, palace in Jaipur')
    expect(sightLine('nature', null)).toBe('Nature')
  })
})
