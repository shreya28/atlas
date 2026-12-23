import { ArrowDown, ArrowLeft, ArrowUp, LoaderCircle, MapPin, Plus, Trash2, X } from 'lucide-react'
import { useState } from 'react'
import { Link, useLocation, useNavigate, useParams, useSearchParams } from 'react-router'
import { AudienceField, JoinNotice, LinkTabs } from '@/components/community/Bits'
import { PostSkeleton } from '@/components/community/PostCard'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { FormMessage, SelectField, TextArea, TextField } from '@/components/forms/fields'
import { MediaGrid } from '@/components/memories/MediaGrid'
import { ChooseFiles, UploadProgress } from '@/components/memories/UploadPanel'
import { PlacePicker } from '@/components/trips/PlacePicker'
import { Button } from '@/components/ui/button'
import { apiGet, apiSend, ApiError, fieldErrors } from '@/lib/api'
import {
  api,
  bodyLimit,
  itineraryProblem,
  maxDays,
  maxItemsPerDay,
  maxPhotos,
  photoThumbnail,
  useCommunity,
  useCommunityMutation,
  useMembership,
  type Audience,
  type Itinerary,
  type ItineraryDay,
  type PlaceTag,
  type Post,
  type PostKind,
} from '@/lib/community'
import { thumbnailUrl, useTimeline, useUploads, type MediaItem } from '@/lib/memories'
import { activityKinds, useTrips, type ActivityKind } from '@/lib/trips'

const kinds: { key: PostKind; label: string; to: string }[] = [
  { key: 'post', label: 'Post', to: '/posts/new' },
  { key: 'guide', label: 'Guide', to: '/posts/new?kind=guide' },
  { key: 'itinerary', label: 'Itinerary', to: '/posts/new?kind=itinerary' },
]

export function ComposePage() {
  const [params] = useSearchParams()
  const { state } = useLocation() as { state: { place?: PlaceTag } | null }
  const need = useMembership()
  const kind = kinds.find((k) => k.key === params.get('kind'))?.key ?? 'post'
  return (
    <Frame title="Share something">
      {need === 'loading' ? (
        <PostSkeleton />
      ) : need ? (
        <JoinNotice need={need} to="share something" />
      ) : (
        <>
          <LinkTabs label="Kind of post" tabs={kinds} current={kind} />
          <PostForm key={kind} kind={kind} tripId={params.get('trip')} place={state?.place ?? null} />
        </>
      )}
    </Frame>
  )
}

export function EditPostPage() {
  const { id = '' } = useParams()
  const post = useCommunity<Post>(`/posts/${id}`)
  const missing = post.error instanceof ApiError && post.error.status === 404
  return (
    <Frame title={post.data ? `Edit your ${post.data.kind}` : 'Edit'}>
      {post.isPending ? (
        <PostSkeleton />
      ) : missing || (post.data && !post.data.isMine) ? (
        <EmptyState title="You can’t edit this post" action={<Button asChild><Link to="/feed">Go to the feed</Link></Button>}>
          It isn’t yours, or it was deleted.
        </EmptyState>
      ) : post.isError ? (
        <LoadError title="Your post couldn’t be loaded" error={post.error} onRetry={() => post.refetch()} />
      ) : (
        <PostForm existing={post.data} kind={post.data.kind} tripId={null} place={post.data.place} />
      )}
    </Frame>
  )
}

function Frame({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <div className="mx-auto max-w-3xl px-5 py-8 sm:px-8 lg:py-12">
      <Link to="/feed" className="mb-6 inline-flex items-center gap-1.5 text-sm text-ink-muted hover:text-ink">
        <ArrowLeft className="size-4" aria-hidden /> Travel feed
      </Link>
      <h1 className="font-display text-display-md text-ink">{title}</h1>
      <div className="mt-6">{children}</div>
    </div>
  )
}

/** `key` is the photo's own id: of the copy in the post, or of the memory it will be copied from. */
type Photo = { key: string; kept: boolean; url: string; description: string }

function PostForm({ kind, existing, tripId, place: firstPlace }: { kind: PostKind; existing?: Post; tripId: string | null; place: PlaceTag | null }) {
  const navigate = useNavigate()
  // What was there when editing began. A later reading in the background must not hide that somebody changed it meanwhile.
  const [revision] = useState(existing?.revision ?? null)
  const [title, setTitle] = useState(existing?.title ?? '')
  const [body, setBody] = useState(existing?.body ?? '')
  const [place, setPlace] = useState<PlaceTag | null>(firstPlace)
  const [audience, setAudience] = useState<Audience>(existing?.audience ?? 'public')
  const [photos, setPhotos] = useState<Photo[]>(existing?.photos.map((p) => ({ key: p.id, kept: true, url: photoThumbnail(p.id), description: p.description ?? '' })) ?? [])
  const [days, setDays] = useState<ItineraryDay[]>(existing?.itinerary?.days ?? [])
  const [uploading, setUploading] = useState(false)
  const [tried, setTried] = useState(false)

  const save = useCommunityMutation(async () => {
    const request = {
      kind,
      title: kind === 'post' ? null : title.trim(),
      body: body.trim(),
      audience,
      placeSlug: place?.slug ?? null,
      itinerary: kind === 'itinerary' ? { days: days.map((d) => ({ title: d.title?.trim() || null, items: d.items.map((i) => ({ ...i, title: i.title.trim(), place: i.place?.trim() || null })) })) } : null,
      photos: photos.map((p) => ({ ...(p.kept ? { id: p.key } : { mediaId: p.key }), description: p.description.trim() || null })),
      revision,
    }
    if (!existing) return (await apiSend<{ id: string }>('POST', `${api}/posts`, request)).id
    await apiSend('PUT', `${api}/posts/${existing.id}`, request)
    return existing.id
  })

  const missing: Record<string, string> = {}
  if (kind !== 'post' && !title.trim()) missing.title = 'Give it a title.'
  if (!body.trim() && (kind === 'guide' || (kind === 'post' && photos.length === 0))) missing.body = kind === 'post' ? 'Write something, or add a photo.' : 'Write something first.'
  const wrong = kind === 'itinerary' ? itineraryProblem(days) : undefined
  if (wrong) missing.itinerary = wrong
  const errors: Record<string, string> = { ...fieldErrors(save.error), ...(tried && missing) }

  return (
    <form
      noValidate
      className="mt-6 space-y-8"
      onSubmit={(e) => {
        e.preventDefault()
        setTried(true)
        if (Object.keys(missing).length === 0 && !uploading) save.mutate(undefined, { onSuccess: (id) => navigate(`/posts/${id}`, { replace: existing !== undefined }) })
      }}
    >
      {kind === 'itinerary' && !existing && days.length === 0 && (
        <FromTrip
          first={tripId}
          onPick={(outline) => {
            setTitle((t) => t || outline.title)
            setPlace((p) => p ?? outline.place)
            setDays(outline.itinerary.days)
          }}
          onBlank={() => setDays([{ title: null, items: [{ title: '', kind: 'sight', place: null }] }])}
        />
      )}
      {(kind !== 'itinerary' || days.length > 0) && (
        <>
          <div className="space-y-4">
            {kind !== 'post' && <TextField label="Title" value={title} maxLength={120} placeholder={kind === 'guide' ? 'Goa by local bus' : 'Two slow days in Goa'} onChange={(e) => setTitle(e.target.value)} error={errors.title} />}
            <TextArea
              label={kind === 'post' ? 'What would you like to share?' : kind === 'guide' ? 'Your guide' : 'Anything to know before going? (optional)'}
              rows={kind === 'guide' ? 16 : 5}
              maxLength={bodyLimit(kind)}
              value={body}
              onChange={(e) => setBody(e.target.value)}
              error={errors.body}
            />
          </div>
          {kind === 'itinerary' && <DaysEditor days={days} onChange={setDays} error={errors.itinerary} />}
          <PhotosEditor photos={photos} onChange={setPhotos} onBusy={setUploading} error={errors.photos} />
          {place ? (
            <div>
              <p className="text-sm font-medium text-ink">Place</p>
              <p className="mt-2 inline-flex items-center gap-2 rounded-full border border-line-strong py-1 pr-1 pl-3 text-ink">
                <MapPin className="size-4 text-forest" aria-hidden /> {place.name}
                <Button type="button" variant="ghost" size="icon" className="size-7" aria-label={`Remove ${place.name}`} onClick={() => setPlace(null)}>
                  <X aria-hidden />
                </Button>
              </p>
            </div>
          ) : (
            <PlacePicker label="Place (optional)" exclude={[]} onPick={(p) => setPlace({ slug: p.slug, name: p.name })} />
          )}
          {errors.placeSlug && <FormMessage tone="error">{errors.placeSlug}</FormMessage>}
          <AudienceField value={audience} onChange={setAudience} />
          {tried && Object.keys(missing).length > 0 && <FormMessage tone="error">Something is still missing. Look at the fields marked above.</FormMessage>}
          {save.isError && Object.keys(fieldErrors(save.error)).length === 0 && <FormMessage tone="error">{save.error.message}</FormMessage>}
          <div className="flex flex-wrap items-center gap-3 border-t border-line pt-6">
            <Button type="submit" size="lg" disabled={save.isPending || uploading}>
              {save.isPending && <LoaderCircle className="animate-spin" aria-hidden />}
              {existing ? 'Save changes' : audience === 'private' ? 'Keep it for now' : 'Post'}
            </Button>
            <Button type="button" variant="ghost" size="lg" onClick={() => navigate(existing ? `/posts/${existing.id}` : '/feed')}>
              Cancel
            </Button>
          </div>
        </>
      )}
    </form>
  )
}

type Outline = { title: string; place: PlaceTag | null; itinerary: Itinerary }

/** Starts an itinerary from a trip. Nothing is shared by choosing one: what comes back is text to read and change first. */
function FromTrip({ first, onPick, onBlank }: { first: string | null; onPick: (outline: Outline) => void; onBlank: () => void }) {
  const past = useTrips('past')
  const upcoming = useTrips('upcoming')
  const own = [...(past.data ?? []), ...(upcoming.data ?? [])].filter((t) => t.role === 'Owner')
  const [trip, setTrip] = useState(first ?? '')
  const load = useCommunityMutation((id: string) => apiGet<Outline>(`${api}/trips/${encodeURIComponent(id)}/outline`))
  const chosen = own.some((t) => t.id === trip) ? trip : ''
  return (
    <div className="space-y-5 rounded-lg border border-line bg-raised p-5 sm:p-6">
      <div>
        <h2 className="text-lg font-medium text-ink">Start from one of your trips</h2>
        <p className="mt-1 max-w-prose text-ink-muted">
          You get a copy of the day titles, what you did and where, to go through before anything is posted. Dates, times, costs, notes, stays, bookings and the people you went with are left out, and later changes to the trip don’t reach the post.
        </p>
      </div>
      {past.isPending || upcoming.isPending ? (
        <p className="text-sm text-ink-muted">Loading your trips…</p>
      ) : own.length === 0 ? (
        <p className="text-ink-muted">You have no trips of your own yet.</p>
      ) : (
        <div className="flex flex-wrap items-end gap-3">
          <SelectField label="Trip" className="w-full sm:w-72" value={chosen} onChange={(e) => setTrip(e.target.value)}>
            <option value="">Choose a trip</option>
            {own.map((t) => (
              <option key={t.id} value={t.id}>
                {t.title}
              </option>
            ))}
          </SelectField>
          <Button type="button" disabled={!chosen || load.isPending} onClick={() => load.mutate(chosen, { onSuccess: onPick })}>
            {load.isPending && <LoaderCircle className="animate-spin" aria-hidden />}
            Use this trip
          </Button>
        </div>
      )}
      {load.isError && <FormMessage tone="error">{load.error.message}</FormMessage>}
      <p>
        <Button type="button" variant="link" onClick={onBlank}>
          Write one from scratch
        </Button>
      </p>
    </div>
  )
}

const kindOptions = Object.entries(activityKinds) as [ActivityKind, string][]

function DaysEditor({ days, onChange, error }: { days: ItineraryDay[]; onChange: (days: ItineraryDay[]) => void; error?: string }) {
  const setDay = (at: number, day: ItineraryDay) => onChange(days.map((d, i) => (i === at ? day : d)))
  return (
    <section aria-labelledby="days" className="space-y-4">
      <div>
        <h2 id="days" className="text-lg font-medium text-ink">
          Day by day
        </h2>
        <p className="mt-1 text-ink-muted">Read it through: everything here will be in the post. Take out anything you’d rather keep to yourself, such as a friend’s address.</p>
      </div>
      {days.map((d, i) => (
        <fieldset key={i} className="rounded-lg border border-line bg-raised p-4 sm:p-5">
          <legend className="sr-only">Day {i + 1}</legend>
          <div className="flex items-end gap-2">
            <TextField label={`Day ${i + 1} title (optional)`} className="min-w-0 flex-1" value={d.title ?? ''} maxLength={120} onChange={(e) => setDay(i, { ...d, title: e.target.value })} />
            <Button type="button" variant="ghost" size="icon" className="mb-1 sm:mb-0.5" aria-label={`Remove day ${i + 1}`} disabled={days.length === 1} onClick={() => onChange(days.filter((_, n) => n !== i))}>
              <Trash2 aria-hidden />
            </Button>
          </div>
          <ul className="mt-4 space-y-4">
            {d.items.map((item, n) => {
              const set = (change: Partial<typeof item>) => setDay(i, { ...d, items: d.items.map((x, k) => (k === n ? { ...x, ...change } : x)) })
              return (
                <li key={n} className="grid items-end gap-2 border-t border-line pt-4 sm:grid-cols-[minmax(0,2fr)_minmax(0,1.4fr)_8.5rem_auto]">
                  <TextField label="What" value={item.title} maxLength={120} onChange={(e) => set({ title: e.target.value })} />
                  <TextField label="Where (optional)" value={item.place ?? ''} maxLength={200} onChange={(e) => set({ place: e.target.value })} />
                  <SelectField label="Kind" value={item.kind} onChange={(e) => set({ kind: e.target.value as ActivityKind })}>
                    {kindOptions.map(([value, label]) => (
                      <option key={value} value={value}>
                        {label}
                      </option>
                    ))}
                  </SelectField>
                  <Button type="button" variant="ghost" size="icon" className="mb-0.5" aria-label={`Remove ${item.title || `item ${n + 1}`} from day ${i + 1}`} onClick={() => setDay(i, { ...d, items: d.items.filter((_, k) => k !== n) })}>
                    <X aria-hidden />
                  </Button>
                </li>
              )
            })}
          </ul>
          {d.items.length < maxItemsPerDay && (
            <Button type="button" variant="ghost" size="sm" className="mt-3 -ml-3" aria-label={`Add to day ${i + 1}`} onClick={() => setDay(i, { ...d, items: [...d.items, { title: '', kind: 'sight', place: null }] })}>
              <Plus aria-hidden /> Add something
            </Button>
          )}
        </fieldset>
      ))}
      {days.length < maxDays && (
        <Button type="button" variant="secondary" onClick={() => onChange([...days, { title: null, items: [] }])}>
          <Plus aria-hidden /> Add a day
        </Button>
      )}
      {error && <FormMessage tone="error">{error}</FormMessage>}
    </section>
  )
}

function PhotosEditor({ photos, onChange, onBusy, error }: { photos: Photo[]; onChange: (update: (now: Photo[]) => Photo[]) => void; onBusy: (busy: boolean) => void; error?: string }) {
  const uploads = useUploads()
  const [picking, setPicking] = useState(false)
  const chosen = new Set(photos.map((p) => p.key))
  const add = (items: MediaItem[]) =>
    onChange((now) => [...now, ...items.filter((m) => m.kind === 'photo' && !now.some((p) => p.key === m.id)).map((m) => ({ key: m.id, kept: false, url: thumbnailUrl(m.id), description: m.caption ?? '' }))].slice(0, maxPhotos))
  const move = (at: number, by: -1 | 1) =>
    onChange((now) => {
      const next = [...now]
      ;[next[at], next[at + by]] = [next[at + by]!, next[at]!]
      return next
    })
  return (
    <section aria-labelledby="photos">
      <h2 id="photos" className="text-sm font-medium text-ink">
        Photos (optional)
      </h2>
      <p className="mt-1 text-sm text-ink-muted">Up to {maxPhotos}. The post gets its own copies, without the place they were taken. New ones are also kept in your memories.</p>
      {photos.length > 0 && (
        <ul aria-label="Photos in this post" className="mt-3 space-y-3">
          {photos.map((p, i) => (
            <li key={p.key} className="flex items-end gap-3">
              <img src={p.url} alt="" className="size-20 shrink-0 rounded-md bg-surface object-cover" />
              <TextField label={`Describe photo ${i + 1}`} hint="Read out to people who can’t see it." className="min-w-0 flex-1" value={p.description} maxLength={300} onChange={(e) => onChange((now) => now.map((x) => (x.key === p.key ? { ...x, description: e.target.value } : x)))} />
              <div className="flex shrink-0 flex-col sm:flex-row">
                <Button type="button" variant="ghost" size="icon" aria-label={`Move photo ${i + 1} up`} disabled={i === 0} onClick={() => move(i, -1)}>
                  <ArrowUp aria-hidden />
                </Button>
                <Button type="button" variant="ghost" size="icon" aria-label={`Move photo ${i + 1} down`} disabled={i === photos.length - 1} onClick={() => move(i, 1)}>
                  <ArrowDown aria-hidden />
                </Button>
                <Button type="button" variant="ghost" size="icon" aria-label={`Remove photo ${i + 1}`} onClick={() => onChange((now) => now.filter((x) => x.key !== p.key))}>
                  <X aria-hidden />
                </Button>
              </div>
            </li>
          ))}
        </ul>
      )}
      {photos.length < maxPhotos && (
        <div className="mt-3 flex flex-wrap gap-2">
          <ChooseFiles
            label="Upload"
            primary={false}
            busy={uploads.busy}
            onFiles={async (files) => {
              onBusy(true)
              add(await uploads.start(files.slice(0, maxPhotos - photos.length)))
              onBusy(false)
            }}
          />
          <Button type="button" variant="secondary" aria-expanded={picking} onClick={() => setPicking(!picking)}>
            Choose from your memories
          </Button>
        </div>
      )}
      <UploadProgress state={uploads} />
      {picking && <Picker chosen={chosen} onToggle={(m) => (chosen.has(m.id) ? onChange((now) => now.filter((p) => p.key !== m.id)) : add([m]))} />}
      {error && <FormMessage tone="error">{error}</FormMessage>}
    </section>
  )
}

function Picker({ chosen, onToggle }: { chosen: ReadonlySet<string>; onToggle: (m: MediaItem) => void }) {
  const timeline = useTimeline('', true)
  const mine = timeline.data?.pages.flatMap((p) => p.items.flatMap((i) => (i.media?.kind === 'photo' ? [i.media] : []))) ?? []
  return (
    <div className="mt-3 max-h-72 overflow-y-auto rounded-md border border-line p-3">
      {timeline.isPending ? (
        <p className="text-sm text-ink-muted">Loading…</p>
      ) : timeline.isError ? (
        <p className="text-sm text-danger">{timeline.error.message}</p>
      ) : mine.length === 0 ? (
        <p className="text-sm text-ink-muted">You have no photos in your memories yet.</p>
      ) : (
        <MediaGrid label="Your photos" items={mine} onOpen={onToggle} chosen={chosen} compact />
      )}
      {timeline.hasNextPage && (
        <Button type="button" variant="ghost" size="sm" className="mt-3" disabled={timeline.isFetchingNextPage} onClick={() => timeline.fetchNextPage()}>
          Show older ones
        </Button>
      )}
    </div>
  )
}
