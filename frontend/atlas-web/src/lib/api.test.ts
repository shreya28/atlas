import { afterEach, describe, expect, it, vi } from 'vitest'
import { ApiError, apiGet } from './api'

afterEach(() => vi.unstubAllGlobals())

describe('apiGet', () => {
  it('sends cookies and returns JSON', async () => {
    const fetchMock = vi.fn().mockResolvedValue(new Response('{"ok":true}', { status: 200, headers: { 'content-type': 'application/json' } }))
    vi.stubGlobal('fetch', fetchMock)
    await expect(apiGet('/api/v1/meta')).resolves.toEqual({ ok: true })
    expect(fetchMock.mock.calls[0][1].credentials).toBe('include')
  })

  it('surfaces ProblemDetails from the server', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response('{"title":"Not Found","detail":"No such trip.","errorCode":"trips.not_found"}', { status: 404, headers: { 'content-type': 'application/problem+json' } })))
    const error = await apiGet('/api/v1/trips/x').catch((e: unknown) => e)
    expect(error).toBeInstanceOf(ApiError)
    expect((error as ApiError).status).toBe(404)
    expect((error as ApiError).message).toBe('No such trip.')
    expect((error as ApiError).problem?.errorCode).toBe('trips.not_found')
  })

  it('reports network failures in plain language', async () => {
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('fetch failed')))
    await expect(apiGet('/api/v1/meta')).rejects.toMatchObject({ status: 0, message: expect.stringContaining('could not reach') })
  })
})
