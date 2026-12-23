import { useInfiniteQuery, useMutation, useQuery, useQueryClient, type QueryClient } from '@tanstack/react-query'
import { apiGet, apiSend } from './api'
import { useSession } from './session'
import type { ActivityKind } from './trips'

// ---- Types (mirror the API's contracts) ----

export type PostKind = 'post' | 'guide' | 'itinerary'
export type Audience = 'private' | 'followers' | 'public'
export type Subject = 'post' | 'comment' | 'collection' | 'profile'
export type PlaceTag = { slug: string; name: string }
export type AuthorTag = { id: string; name: string; handle: string | null; avatarUrl: string | null }
export type PostPhoto = { id: string; width: number; height: number; description: string | null }
export type ItineraryItem = { title: string; kind: ActivityKind; place: string | null }
export type ItineraryDay = { title: string | null; items: ItineraryItem[] }
export type Itinerary = { days: ItineraryDay[] }
export type Post = {
  id: string
  kind: PostKind
  title: string | null
  body: string
  isExcerpt: boolean
  author: AuthorTag
  place: PlaceTag | null
  audience: Audience
  publishedAt: string
  editedAt: string | null
  photos: PostPhoto[]
  days: number
  itinerary: Itinerary | null
  likes: number
  comments: number
  liked: boolean
  saved: boolean
  isMine: boolean
  removed: boolean
  revision: number
}
export type Page<T> = { items: T[]; nextCursor: string | null }
export type PostComment = { id: string; author: AuthorTag; body: string; createdAt: string; isMine: boolean; canDelete: boolean; replies: PostComment[] }
export type Person = { id: string; name: string; handle: string | null; bio: string | null; homeCity: string | null; avatarUrl: string | null; travelStyles: string[]; isMe: boolean; following: boolean }
export type PersonProfile = { person: Person; isPublic: boolean; followsYou: boolean; blocked: boolean; posts: number; followers: number; following: number }
export type ListSummary = { id: string; title: string; description: string | null; audience: Audience; owner: AuthorTag; items: number; isMine: boolean; removed: boolean }
export type ListItem = { id: string; place: { slug: string; name: string; country: string | null } | null; post: Post | null }
export type ListDetail = { collection: ListSummary; items: ListItem[]; unavailable: number; version: number }
export type Reported = {
  subject: Subject
  id: string
  ownerId: string
  ownerName: string
  ownerHandle: string | null
  ownerSuspended: boolean
  removed: boolean
  exists: boolean
  postId: string | null
  title: string | null
  text: string | null
  photos: PostPhoto[]
  reasons: string[]
  details: string[]
  reports: number
  firstReportedAt: string
  decidedAt: string | null
}
export type Decision = 'dismiss' | 'remove' | 'restore' | 'suspend' | 'reinstate'

export const maxPhotos = 10
export const maxDays = 90
export const maxItemsPerDay = 40
export const bodyLimit = (kind: PostKind) => (kind === 'post' ? 2000 : 20_000)

// ---- Reading ----

export const api = '/api/v1/community'
export const communityKey = ['community'] as const
export const photoUrl = (id: string) => `${api}/photos/${id}`
export const photoThumbnail = (id: string) => `${api}/photos/${id}/thumbnail`

/** A list that is read a page at a time. `path` may hold its own query. */
export function usePaged<T>(path: string, enabled = true, cursorName = 'cursor') {
  return useInfiniteQuery({
    queryKey: [...communityKey, 'list', path],
    queryFn: ({ pageParam, signal }) => apiGet<Page<T>>(`${api}${path}${pageParam && `${path.includes('?') ? '&' : '?'}${cursorName}=${encodeURIComponent(pageParam)}`}`, { signal }),
    initialPageParam: '',
    getNextPageParam: (last) => last.nextCursor ?? undefined,
    enabled,
  })
}

/** Newer things can push an item to the next page while reading, so it is shown once. */
export function itemsOf<T extends { id: string }>(pages: Page<T>[] | undefined): T[] {
  const seen = new Set<string>()
  return (pages ?? []).flatMap((p) => p.items).filter((i) => !seen.has(i.id) && seen.add(i.id))
}

export function useCommunity<T>(path: string, enabled = true) {
  return useQuery({ queryKey: [...communityKey, 'one', path], queryFn: ({ signal }) => apiGet<T>(`${api}${path}`, { signal }), enabled })
}

export const useReports = (decided: boolean) =>
  useQuery({ queryKey: [...communityKey, 'reports', decided], queryFn: ({ signal }) => apiGet<Reported[]>(`/api/v1/moderation/reports?decided=${decided}`, { signal }) })

/** What is missing before somebody can take part; null when nothing is. */
export function useMembership(): 'loading' | 'guest' | 'private' | null {
  const session = useSession()
  if (session.isPending) return 'loading'
  if (!session.data?.user) return 'guest'
  return session.data.user.profile.visibility === 'public' ? null : 'private'
}

// ---- Changing ----

/**
 * A change that can show in several lists: afterwards they are read again. `gone` is the id of what the change takes away
 * (a deleted post): the page about it is still open for a moment and must not ask for it again.
 */
export function useCommunityMutation<TVars, TResult = void>(fn: (vars: TVars) => Promise<TResult>, gone?: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: fn,
    onSettled: (_, error) => {
      const isGone = (key: readonly unknown[]) => !error && gone !== undefined && key.some((k) => typeof k === 'string' && k.includes(gone))
      void queryClient.invalidateQueries({ queryKey: communityKey, refetchType: 'none', predicate: (q) => isGone(q.queryKey) })
      return queryClient.invalidateQueries({ queryKey: communityKey, predicate: (q) => !isGone(q.queryKey) })
    },
  })
}

/** The same data with one post changed, wherever in it the post is. What doesn't hold the post is returned as it was. */
export function withPost<T>(data: T, id: string, change: (post: Post) => Post): T {
  if (Array.isArray(data)) {
    const next = data.map((d) => withPost(d, id, change))
    return next.some((n, i) => n !== data[i]) ? (next as T) : data
  }
  if (typeof data !== 'object' || data === null) return data
  const value = data as Record<string, unknown>
  if (value.id === id && 'likes' in value) return change(value as unknown as Post) as T
  let next = value
  for (const key of ['pages', 'items', 'post']) {
    if (key in value) {
      const inner = withPost(value[key], id, change)
      if (inner !== value[key]) next = { ...next, [key]: inner }
    }
  }
  return next as T
}

const patchPost = (queryClient: QueryClient, id: string, change: (post: Post) => Post) =>
  queryClient.setQueriesData({ queryKey: communityKey }, (data: unknown) => withPost(data, id, change))

/** Shows at once, and goes back if the server refuses. The lists are not read again: that would move them under the reader. */
export function useLike() {
  const queryClient = useQueryClient()
  const set = (id: string, on: boolean) => patchPost(queryClient, id, (p) => (p.liked === on ? p : { ...p, liked: on, likes: p.likes + (on ? 1 : -1) }))
  return useMutation({
    mutationFn: ({ id, on }: { id: string; on: boolean }) => apiSend(on ? 'PUT' : 'DELETE', `${api}/posts/${id}/like`),
    onMutate: ({ id, on }) => set(id, on),
    onError: (_, { id, on }) => set(id, !on),
  })
}

export function useKeep() {
  const queryClient = useQueryClient()
  const set = (id: string, on: boolean) => patchPost(queryClient, id, (p) => ({ ...p, saved: on }))
  return useMutation({
    mutationFn: ({ id, on }: { id: string; on: boolean }) => apiSend(on ? 'PUT' : 'DELETE', `${api}/posts/${id}/save`),
    onMutate: ({ id, on }) => set(id, on),
    onError: (_, { id, on }) => set(id, !on),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: [...communityKey, 'list', '/feed/saved'], refetchType: 'none' }),
  })
}

export const setFollow = ({ id, on }: { id: string; on: boolean }) => apiSend(on ? 'PUT' : 'DELETE', `${api}/people/${id}/follow`)
export const setBlock = ({ id, on }: { id: string; on: boolean }) => apiSend(on ? 'PUT' : 'DELETE', `${api}/people/${id}/block`)

// ---- Words ----

export const kindWords: Record<PostKind, string> = { post: 'Post', guide: 'Guide', itinerary: 'Itinerary' }
export const audienceWords: Record<Audience, string> = { public: 'Everyone', followers: 'Followers', private: 'Only you' }

export const reportReasons = [
  { value: 'spam', label: 'Spam or advertising' },
  { value: 'harassment', label: 'Harassment or bullying' },
  { value: 'hate', label: 'Hate' },
  { value: 'sexual', label: 'Sexual content' },
  { value: 'violence', label: 'Violence or threats' },
  { value: 'privacy', label: 'Shows someone’s private details' },
  { value: 'falseInformation', label: 'False or dangerous information' },
  { value: 'other', label: 'Something else' },
] as const
export const reasonLabel = (value: string) => reportReasons.find((r) => r.value === value)?.label ?? value

export const describePhoto = (post: Post, i: number) =>
  post.photos[i]!.description ?? (post.photos.length > 1 ? `Photo ${i + 1} of ${post.photos.length} by ${post.author.name}` : `Photo by ${post.author.name}`)

const day = new Intl.DateTimeFormat('en-IN', { day: 'numeric', month: 'short' })
const dayYear = new Intl.DateTimeFormat('en-IN', { day: 'numeric', month: 'short', year: 'numeric' })

/** How long ago, for as long as that says something; then the date. */
export function ago(iso: string, now: Date = new Date()): string {
  const at = new Date(iso)
  const minutes = Math.floor((now.getTime() - at.getTime()) / 60_000)
  if (minutes < 1) return 'Just now'
  if (minutes < 60) return `${minutes} min ago`
  if (minutes < 24 * 60) return `${Math.floor(minutes / 60)} h ago`
  return (at.getFullYear() === now.getFullYear() ? day : dayYear).format(at)
}

export const count = (n: number, one: string, many = `${one}s`) => `${n.toLocaleString('en-IN')} ${n === 1 ? one : many}`

/** What stops an itinerary from being posted, by the same rules as the server. */
export function itineraryProblem(days: ItineraryDay[]): string | undefined {
  if (!days.some((d) => d.items.length > 0)) return 'Add at least one thing to do.'
  if (days.some((d) => d.items.some((i) => !i.title.trim()))) return 'Give everything a name, or remove it.'
  return undefined
}
