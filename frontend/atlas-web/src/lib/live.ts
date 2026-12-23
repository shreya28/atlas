import type { HubConnection } from '@microsoft/signalr'
import { useQueryClient, type QueryClient, type QueryKey } from '@tanstack/react-query'
import { useEffect, useSyncExternalStore } from 'react'
import { invitationsKey, notificationsKey } from './group'
import { useSession } from './session'
import { tripsKey } from './trips'

/*
 * One live connection per tab while someone is signed in. The server only says *what* changed; the page then reads it
 * through the normal API, which checks access again. Without the connection everything still works, just not live.
 */

export type TripArea = 'trip' | 'documents' | 'packing' | 'reminders' | 'ideas' | 'messages' | 'members' | 'expenses' | 'all'

const parts: Record<Exclude<TripArea, 'all'>, string[]> = {
  // The currency of unused books, and the name in the overview, follow the trip.
  trip: ['detail', 'expenses'],
  documents: ['documents', 'detail'],
  packing: ['packing', 'detail'],
  reminders: ['reminders', 'detail'],
  ideas: ['ideas'],
  messages: ['messages'],
  // Someone who leaves takes their files along.
  members: ['people', 'detail', 'documents', 'expenses'],
  expenses: ['expenses'],
}

/** Which cached data a change makes stale. An area this version does not know refreshes the whole trip. */
export function staleKeys(tripId: string, area: string): QueryKey[] {
  const known = area in parts ? parts[area as keyof typeof parts] : [...new Set(Object.values(parts).flat())]
  const keys: QueryKey[] = known.map((part) => [...tripsKey, part, tripId])
  if (known.includes('detail')) keys.push([...tripsKey, 'list'])
  if (known.includes('expenses')) keys.push([...tripsKey, 'ledgers'])
  return keys
}

/** Waits a little longer after each failure, never more than 30 seconds, with some spread so tabs don't return in step. */
export const retryDelay = (attempt: number, random = Math.random()) => Math.min(30_000, 1000 * 2 ** Math.min(attempt, 5)) * (0.75 + random / 2)

// ---- Who is looking at the open trip (outside React: the connection outlives pages) ----

type Presence = { tripId: string; userIds: string[] }
const nobody: string[] = []
let connection: HubConnection | null = null
let watching: string | null = null
let presence: Presence | null = null
const listeners = new Set<() => void>()

function setPresence(next: Presence | null) {
  presence = next
  listeners.forEach((l) => l())
}

function tellServer() {
  if (connection?.state !== 'Connected') return
  // A failed call means the connection is going down; reconnecting sends it again.
  void (watching ? connection.invoke('Watch', watching) : connection.invoke('Unwatch')).catch(() => {})
}

/** Says this tab is looking at a trip, and returns the ids of everyone who is. */
export function useWatchTrip(tripId: string): string[] {
  useEffect(() => {
    watching = tripId
    tellServer()
    return () => {
      watching = null
      setPresence(null)
      tellServer()
    }
  }, [tripId])
  return useSyncExternalStore(
    (l) => {
      listeners.add(l)
      return () => listeners.delete(l)
    },
    () => (presence?.tripId === tripId ? presence.userIds : nobody),
  )
}

// ---- The connection ----

function refreshAll(queryClient: QueryClient) {
  for (const queryKey of [tripsKey, invitationsKey, notificationsKey]) void queryClient.invalidateQueries({ queryKey })
}

/** Keeps the connection open for as long as the same person is signed in. Used once, by the app shell. */
export function useLiveUpdates() {
  const queryClient = useQueryClient()
  const userId = useSession().data?.user?.id ?? null

  useEffect(() => {
    if (!userId) return
    let stopped = false
    let timer: ReturnType<typeof setTimeout> | undefined
    let hub: HubConnection | null = null

    const connect = async () => {
      const { HubConnectionBuilder, LogLevel } = await import('@microsoft/signalr')
      if (stopped) return
      hub = new HubConnectionBuilder()
        .withUrl('/hubs/live')
        .configureLogging(LogLevel.None)
        .withAutomaticReconnect({ nextRetryDelayInMilliseconds: (r) => retryDelay(r.previousRetryCount) })
        .build()
      hub.on('tripChanged', (e: { tripId: string; area: string }) => {
        for (const queryKey of staleKeys(e.tripId, e.area)) void queryClient.invalidateQueries({ queryKey })
      })
      hub.on('notifications', () => {
        void queryClient.invalidateQueries({ queryKey: notificationsKey })
        // Being removed from a trip, or a trip being deleted, changes the list as well.
        void queryClient.invalidateQueries({ queryKey: [...tripsKey, 'list'] })
        void queryClient.invalidateQueries({ queryKey: [...tripsKey, 'ledgers'] })
      })
      hub.on('presence', (e: Presence) => {
        if (e.tripId === watching) setPresence(e)
      })
      hub.onreconnecting(() => setPresence(null))
      hub.onreconnected(() => {
        tellServer()
        refreshAll(queryClient) // Anything may have changed while the line was down.
      })
      connection = hub
      await start(0)
    }

    const start = async (attempt: number): Promise<void> => {
      try {
        await hub?.start()
        if (stopped) return
        tellServer()
        if (attempt > 0) refreshAll(queryClient)
      } catch {
        if (!stopped) timer = setTimeout(() => void start(attempt + 1), retryDelay(attempt))
      }
    }

    // Reading the page comes first; the live connection can wait a moment.
    timer = setTimeout(() => void connect().catch(() => {}), 300)
    return () => {
      stopped = true
      clearTimeout(timer)
      if (connection === hub) connection = null
      setPresence(null)
      void hub?.stop()
    }
  }, [userId, queryClient])
}
