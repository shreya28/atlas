import { useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { apiGet, apiSend } from './api'
import { formatBytes, formatLongDate, localToday, useTrips } from './trips'

// ---- Types (mirror the API's contracts) ----

export type MediaItem = {
  id: string
  kind: 'photo' | 'video'
  width: number
  height: number
  durationSeconds: number | null
  date: string
  caption: string | null
  place: string | null
  isMine: boolean
  entryId: string | null
  tripId: string | null
  latitude: number | null
  longitude: number | null
  sizeBytes: number | null
}
export type TripTag = { id: string; title: string }
export type Visibility = 'private' | 'trip'
type Shared = { id: string; title: string; trip: TripTag | null; visibility: Visibility; isMine: boolean; author: string }
export type JournalSummary = Shared & { entries: number; from: string | null; to: string | null; coverId: string | null }
export type JournalEntry = { id: string; title: string | null; body: string; date: string; place: string | null; media: MediaItem[]; version: number }
export type Journal = Shared & { version: number; entries: JournalEntry[] }
export type AlbumSummary = Shared & { items: number; coverId: string | null }
export type Album = Shared & { version: number; items: MediaItem[] }
export type EntryNote = { id: string; journalId: string; journalTitle: string; title: string | null; excerpt: string; place: string | null }
export type TimelineItem = { date: string; media: MediaItem | null; entry: EntryNote | null }
export type TimelinePage = { items: TimelineItem[]; nextCursor: string | null; storage: { usedBytes: number; limitBytes: number } }

/** Best match first. Without `byMeaning` only the same words were looked for. */
export type MemorySearch = { items: TimelineItem[]; byMeaning: boolean }

// ---- Queries ----

export const memoriesKey = ['memories'] as const

export const useJournals = () => useQuery({ queryKey: [...memoriesKey, 'journals'], queryFn: () => apiGet<JournalSummary[]>('/api/v1/journals') })
export const useJournal = (id: string) => useQuery({ queryKey: [...memoriesKey, 'journal', id], queryFn: () => apiGet<Journal>(`/api/v1/journals/${id}`) })
export const useAlbums = () => useQuery({ queryKey: [...memoriesKey, 'albums'], queryFn: () => apiGet<AlbumSummary[]>('/api/v1/albums') })
export const useAlbum = (id: string) => useQuery({ queryKey: [...memoriesKey, 'album', id], queryFn: () => apiGet<Album>(`/api/v1/albums/${id}`) })

export function useTimeline(tripId: string, mediaOnly = false) {
  return useInfiniteQuery({
    queryKey: [...memoriesKey, 'timeline', tripId, mediaOnly],
    queryFn: ({ pageParam }) => {
      const query = new URLSearchParams({ ...(pageParam && { cursor: pageParam }), ...(tripId && { tripId }), ...(mediaOnly && { mediaOnly: 'true' }) })
      return apiGet<TimelinePage>(`/api/v1/media?${query}`)
    },
    initialPageParam: '',
    getNextPageParam: (last) => last.nextCursor ?? undefined,
  })
}

/** Sent in the body, never in an address: what people look for in their journal is as private as the journal. */
export const useMemorySearch = (text: string) =>
  useQuery({ queryKey: [...memoriesKey, 'search', text], queryFn: () => apiSend<MemorySearch>('POST', '/api/v1/memories/search', { text }), gcTime: 0 })

/** Every trip one is on, for choosing one: the next first, then the latest past ones. */
export function useTripChoices(): TripTag[] {
  const upcoming = useTrips('upcoming')
  const past = useTrips('past')
  return [...(upcoming.data ?? []), ...(past.data ?? [])].map((t) => ({ id: t.id, title: t.title }))
}

/** A change to memories: afterwards all of them are read again, because a photo can show in several places. */
export function useMemoryMutation<TVars, TResult = void>(fn: (vars: TVars) => Promise<TResult>) {
  const queryClient = useQueryClient()
  return useMutation({ mutationFn: fn, onSettled: () => queryClient.invalidateQueries({ queryKey: memoriesKey }) })
}

export const fileUrl = (id: string) => `/api/v1/media/${id}/file`
export const thumbnailUrl = (id: string) => `/api/v1/media/${id}/thumbnail`

// ---- Uploading ----

export const acceptedMedia = 'image/jpeg,image/png,image/webp,video/mp4,video/quicktime,.jpg,.jpeg,.png,.webp,.mp4,.mov'
const maxPhoto = 25 * 1024 * 1024
const maxVideo = 100 * 1024 * 1024

/** Why a file can't be used, known before anything is sent. The server decides by the file's content. */
export function uploadProblem(file: { name: string; type: string; size: number }): string | null {
  const isVideo = file.type.startsWith('video/') || /\.(mp4|mov)$/i.test(file.name)
  if (/\.(heic|heif)$/i.test(file.name) || /hei[cf]/.test(file.type)) return `${file.name} is a HEIC photo. Save it as a JPEG first.`
  if (!isVideo && !/^image\/(jpeg|png|webp)$/.test(file.type) && !/\.(jpe?g|png|webp)$/i.test(file.name)) return `${file.name} isn’t a photo or video Atlas can keep. Use JPEG, PNG, WebP, MP4 or MOV.`
  if (file.size > (isVideo ? maxVideo : maxPhoto)) return `${file.name} is ${formatBytes(file.size)}. The limit is ${isVideo ? '100 MB for a video' : '25 MB for a photo'}.`
  return null
}

/** The day a file was made on this device: used when the file itself doesn't say. Never in the future. */
export function fileDay(modified: number, now: Date = new Date()): string {
  const day = localToday(new Date(modified))
  const today = localToday(now)
  return day > today || day < '1900' ? today : day
}

export type UploadState = { total: number; done: number; busy: boolean; problems: string[] }

/** Sends files one after another, so that one that fails doesn't stop the rest. */
export function useUploads() {
  const queryClient = useQueryClient()
  const [state, setState] = useState<UploadState>({ total: 0, done: 0, busy: false, problems: [] })

  const start = async (files: File[], options: { tripId?: string; keepLocation?: boolean } = {}): Promise<MediaItem[]> => {
    const problems = files.map(uploadProblem).filter((p) => p !== null)
    const good = files.filter((f) => uploadProblem(f) === null)
    const added: MediaItem[] = []
    setState({ total: good.length, done: 0, busy: good.length > 0, problems: [...problems] })
    for (const file of good) {
      const form = new FormData()
      form.append('date', fileDay(file.lastModified))
      if (options.tripId) form.append('tripId', options.tripId)
      if (options.keepLocation) form.append('keepLocation', 'true')
      form.append('file', file)
      try {
        added.push(await apiSend<MediaItem>('POST', '/api/v1/media', form, { 'Idempotency-Key': crypto.randomUUID() }))
      } catch (error) {
        problems.push(`${file.name}: ${(error as Error).message}`)
      }
      setState({ total: good.length, done: added.length, busy: true, problems: [...problems] })
    }
    setState({ total: good.length, done: added.length, busy: false, problems })
    if (added.length > 0) await queryClient.invalidateQueries({ queryKey: memoriesKey })
    return added
  }

  return { ...state, start }
}

// ---- Words ----

const monthYear = new Intl.DateTimeFormat('en-IN', { timeZone: 'UTC', month: 'long', year: 'numeric' })
export const monthOf = (iso: string) => monthYear.format(new Date(`${iso.slice(0, 7)}-01T00:00:00Z`))

/** Runs of items that share a month, in the order given. */
export function byMonth<T extends { date: string }>(items: readonly T[]): { month: string; items: T[] }[] {
  const groups: { month: string; items: T[] }[] = []
  for (const item of items) {
    const month = item.date.slice(0, 7)
    const last = groups.at(-1)
    if (last?.month === month) last.items.push(item)
    else groups.push({ month, items: [item] })
  }
  return groups
}

export function duration(seconds: number): string {
  const h = Math.floor(seconds / 3600)
  const m = Math.floor((seconds % 3600) / 60)
  const s = String(seconds % 60).padStart(2, '0')
  return h > 0 ? `${h}:${String(m).padStart(2, '0')}:${s}` : `${m}:${s}`
}

/** What a photo or video is called for someone who can't see it. */
export function describeMedia(m: Pick<MediaItem, 'kind' | 'caption' | 'place' | 'date'>): string {
  const what = m.kind === 'video' ? 'Video' : 'Photo'
  if (m.caption) return `${what}: ${m.caption}`
  return `${what}${m.place ? ` in ${m.place}` : ''}, ${formatLongDate(m.date)}`
}

export function visibilityWords(item: { visibility: Visibility; trip: TripTag | null; isMine: boolean; author: string }): string {
  if (!item.isMine) return `Shared by ${item.author}`
  return item.visibility === 'trip' ? `Shared with the people on ${item.trip?.title ?? 'its trip'}` : 'Only you'
}
