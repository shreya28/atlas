import { useQuery, useQueryClient } from '@tanstack/react-query'
import { apiGet, resetCsrf } from './api'

export type Visibility = 'private' | 'public'
export type DistanceUnit = 'km' | 'mi'

export type Profile = {
  displayName: string
  handle: string | null
  bio: string | null
  homeCity: string | null
  visibility: Visibility
  /** Listed under Travellers, with travel styles. Only with a public profile. */
  discoverable: boolean
  avatarUrl: string | null
}

export type Preferences = { currency: string | null; distanceUnit: DistanceUnit; travelStyles: string[] }

export type Me = {
  id: string
  email: string
  memberSince: string
  profile: Profile
  preferences: Preferences
  roles: string[]
}

export type Session = { authenticated: boolean; user: Me | null }

export const sessionKey = ['session'] as const

/** Who is signed in. The endpoint always answers 200, so anonymous visitors cause no console errors. */
export function useSession() {
  return useQuery({
    queryKey: sessionKey,
    queryFn: ({ signal }) => apiGet<Session>('/api/v1/auth/session', { signal }),
    staleTime: 60_000,
    retry: 1,
  })
}

/** Records a sign-in, sign-out or account change everywhere at once. */
export function useSetSession() {
  const queryClient = useQueryClient()
  return (user: Me | null, { identityChanged = false }: { identityChanged?: boolean } = {}) => {
    if (identityChanged) {
      resetCsrf()
      // Nothing cached for one person may be shown to the next.
      queryClient.removeQueries({ predicate: (q) => q.queryKey[0] !== 'meta' })
    }
    queryClient.setQueryData<Session>(sessionKey, { authenticated: user !== null, user })
  }
}

/** Only same-site paths are accepted as a return address, so a crafted link cannot send people elsewhere. */
export function safeNext(raw: string | null | undefined, fallback = '/discover'): string {
  if (!raw || !raw.startsWith('/') || raw.startsWith('//') || raw.startsWith('/\\')) return fallback
  if (/^\/(sign-in|sign-up)(\/|\?|$)/.test(raw)) return fallback
  return raw
}

export const currencies = [
  'AUD', 'BGN', 'BRL', 'CAD', 'CHF', 'CNY', 'CZK', 'DKK', 'EUR', 'GBP', 'HKD', 'HUF', 'IDR', 'ILS', 'INR',
  'ISK', 'JPY', 'KRW', 'MXN', 'MYR', 'NZD', 'PHP', 'PLN', 'RON', 'SEK', 'SGD', 'THB', 'TRY', 'USD', 'ZAR',
] as const

export const travelStyles = [
  { value: 'beaches', label: 'Beaches' },
  { value: 'mountains', label: 'Mountains' },
  { value: 'cities', label: 'Cities' },
  { value: 'culture', label: 'Culture and history' },
  { value: 'food', label: 'Food and drink' },
  { value: 'nature', label: 'Nature and wildlife' },
  { value: 'adventure', label: 'Adventure' },
  { value: 'wellness', label: 'Wellness' },
  { value: 'nightlife', label: 'Nightlife' },
  { value: 'road-trips', label: 'Road trips' },
] as const
