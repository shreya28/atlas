import { zodResolver } from '@hookform/resolvers/zod'
import { useMutation } from '@tanstack/react-query'
import { Camera, Globe, LoaderCircle, Lock, Trash2 } from 'lucide-react'
import { useRef, useState } from 'react'
import { useForm, useWatch } from 'react-hook-form'
import { Link } from 'react-router'
import { z } from 'zod'
import { Avatar } from '@/components/account/Avatar'
import { FormMessage, TextArea, TextField } from '@/components/forms/fields'
import { Button } from '@/components/ui/button'
import { ApiError, apiSend } from '@/lib/api'
import { applyServerErrors, describeError } from '@/lib/forms'
import { useSession, useSetSession, type Me, type Visibility } from '@/lib/session'
import { cn } from '@/lib/utils'

const MAX_PHOTO_BYTES = 5 * 1024 * 1024
const PHOTO_TYPES = ['image/jpeg', 'image/png', 'image/webp']

const profileSchema = z
  .object({
    displayName: z.string().trim().min(1, 'Enter a name.').max(60, 'Use 60 characters or fewer.'),
    handle: z
      .string()
      .trim()
      .toLowerCase()
      .refine((v) => v === '' || /^[a-z0-9_]{3,30}$/.test(v), 'Use 3–30 lowercase letters, numbers or underscores.'),
    bio: z.string().trim().max(280, 'Use 280 characters or fewer.'),
    homeCity: z.string().trim().max(100, 'Use 100 characters or fewer.'),
    visibility: z.enum(['private', 'public']),
    discoverable: z.boolean(),
  })
  .refine((v) => v.visibility === 'private' || v.handle !== '', {
    path: ['handle'],
    message: 'A public profile needs a profile address.',
  })
type ProfileValues = z.infer<typeof profileSchema>

export function ProfilePage() {
  const { data } = useSession()
  // RequireAccount guarantees a signed-in user here.
  const me = data!.user!
  return (
    <div className="mx-auto max-w-3xl px-5 py-10 sm:px-8 lg:py-14">
      <ProfileHeader me={me} />
      <PhotoSection me={me} />
      <DetailsSection me={me} key={me.id} />
    </div>
  )
}

function ProfileHeader({ me }: { me: Me }) {
  const { profile } = me
  const since = new Date(me.memberSince).toLocaleDateString(undefined, { month: 'long', year: 'numeric' })
  return (
    <header className="flex flex-col gap-5 border-b border-line pb-8 sm:flex-row sm:items-center">
      <Avatar name={profile.displayName} src={profile.avatarUrl} className="size-20 text-2xl" />
      <div className="min-w-0">
        <h1 className="font-display text-display-md text-ink [overflow-wrap:anywhere]">{profile.displayName}</h1>
        <p className="mt-1 text-ink-muted">
          {profile.handle ? `@${profile.handle}` : 'No profile address yet'} · Member since {since}
        </p>
        <p className="mt-2 inline-flex items-center gap-1.5 text-sm text-ink-muted">
          {profile.visibility === 'public' ? (
            <>
              <Globe className="size-4" aria-hidden /> Public.{' '}
              <Link to={`/u/${profile.handle}`} className="font-medium text-forest underline-offset-4 hover:underline">
                See it as others do
              </Link>
            </>
          ) : (
            <>
              <Lock className="size-4" aria-hidden /> Private. Only you can see your profile.
            </>
          )}
        </p>
      </div>
    </header>
  )
}

function PhotoSection({ me }: { me: Me }) {
  const setSession = useSetSession()
  const input = useRef<HTMLInputElement>(null)
  const [localError, setLocalError] = useState<string | null>(null)
  const upload = useMutation({
    mutationFn: (file: File) => {
      const form = new FormData()
      form.append('file', file)
      return apiSend<Me>('PUT', '/api/v1/me/avatar', form)
    },
    onSuccess: (updated) => setSession(updated),
  })
  const remove = useMutation({
    mutationFn: () => apiSend<Me>('DELETE', '/api/v1/me/avatar'),
    onSuccess: (updated) => setSession(updated),
  })

  const choose = (file: File | undefined) => {
    if (!file) return
    upload.reset()
    if (!PHOTO_TYPES.includes(file.type)) return setLocalError('Choose a JPEG, PNG or WebP photo.')
    if (file.size > MAX_PHOTO_BYTES) return setLocalError('Choose a photo smaller than 5 MB.')
    setLocalError(null)
    upload.mutate(file)
  }

  const busy = upload.isPending || remove.isPending
  const error = localError ?? (upload.error ? describeError(upload.error) : remove.error ? describeError(remove.error) : null)

  return (
    <section aria-labelledby="photo" className="mt-10">
      <h2 id="photo" className="text-lg font-medium text-ink">
        Photo
      </h2>
      <p className="mt-1 text-ink-muted">
        JPEG, PNG or WebP up to 5 MB. We crop it to a square and remove hidden details such as where it was taken.
      </p>
      <div className="mt-5 flex flex-wrap items-center gap-3">
        <input
          ref={input}
          type="file"
          accept={PHOTO_TYPES.join(',')}
          className="sr-only"
          tabIndex={-1}
          aria-hidden
          data-testid="avatar-input"
          onChange={(e) => {
            choose(e.target.files?.[0])
            e.target.value = ''
          }}
        />
        <Button variant="secondary" onClick={() => input.current?.click()} disabled={busy}>
          {upload.isPending ? <LoaderCircle className="animate-spin" aria-hidden /> : <Camera aria-hidden />}
          {me.profile.avatarUrl ? 'Change photo' : 'Add a photo'}
        </Button>
        {me.profile.avatarUrl && (
          <Button variant="ghost" onClick={() => remove.mutate()} disabled={busy}>
            <Trash2 aria-hidden /> Remove photo
          </Button>
        )}
        <span className="sr-only" role="status">
          {upload.isPending ? 'Uploading photo' : upload.isSuccess ? 'Photo updated' : remove.isSuccess ? 'Photo removed' : ''}
        </span>
      </div>
      {error && (
        <div className="mt-4">
          <FormMessage tone="error">{error}</FormMessage>
        </div>
      )}
    </section>
  )
}

const visibilityOptions: { value: Visibility; label: string; hint: string; icon: typeof Lock }[] = [
  { value: 'private', label: 'Private', hint: 'Only you can see your profile and what you shared.', icon: Lock },
  { value: 'public', label: 'Public', hint: 'Anyone can see your name, photo, bio, home city, follower counts and what you share. You need this to post.', icon: Globe },
]

function DetailsSection({ me }: { me: Me }) {
  const setSession = useSetSession()
  const { profile } = me
  const form = useForm<ProfileValues>({
    resolver: zodResolver(profileSchema),
    defaultValues: {
      displayName: profile.displayName,
      handle: profile.handle ?? '',
      bio: profile.bio ?? '',
      homeCity: profile.homeCity ?? '',
      visibility: profile.visibility,
      discoverable: profile.discoverable,
    },
  })
  const save = useMutation({
    mutationFn: (v: ProfileValues) =>
      apiSend<Me>('PUT', '/api/v1/me/profile', {
        displayName: v.displayName,
        handle: v.handle || null,
        bio: v.bio || null,
        homeCity: v.homeCity || null,
        visibility: v.visibility,
        discoverable: v.visibility === 'public' && v.discoverable,
      }),
    onSuccess: (updated) => {
      setSession(updated)
      form.reset(form.getValues())
    },
    onError: (error) => {
      if (error instanceof ApiError && error.problem?.errorCode === 'profile.handle_taken') {
        form.setError('handle', { message: 'Someone already uses that address. Try another.' })
        return
      }
      applyServerErrors(error, form.setError, ['displayName', 'handle', 'bio', 'homeCity', 'visibility'])
    },
  })

  const visibility = useWatch({ control: form.control, name: 'visibility' })
  const bioLength = useWatch({ control: form.control, name: 'bio' }).length
  const errors = form.formState.errors
  const unexplained = save.isError && Object.keys(errors).length === 0

  return (
    <section aria-labelledby="details" className="mt-14 border-t border-line pt-10">
      <h2 id="details" className="text-lg font-medium text-ink">
        About you
      </h2>
      <form noValidate onSubmit={form.handleSubmit((v) => save.mutate(v))} className="mt-6 space-y-6">
        <div className="grid gap-6 sm:grid-cols-2">
          <TextField label="Name" autoComplete="name" error={errors.displayName?.message} {...form.register('displayName')} />
          <TextField
            label="Profile address"
            autoComplete="off"
            spellCheck={false}
            hint="Your page will be at /u/your-address."
            placeholder="e.g. slow_traveller"
            error={errors.handle?.message}
            {...form.register('handle')}
          />
        </div>
        <TextArea
          label="Bio"
          rows={3}
          hint={`${bioLength} of 280 characters`}
          error={errors.bio?.message}
          {...form.register('bio')}
        />
        <TextField
          label="Home city"
          autoComplete="address-level2"
          className="sm:max-w-sm"
          error={errors.homeCity?.message}
          {...form.register('homeCity')}
        />

        <fieldset>
          <legend className="text-sm font-medium text-ink">Who can see your profile</legend>
          <div className="mt-2 grid gap-3 sm:grid-cols-2">
            {visibilityOptions.map((o) => (
              <label
                key={o.value}
                className={cn(
                  'flex cursor-pointer gap-3 rounded-lg border p-4 transition-colors has-[:focus-visible]:outline-2 has-[:focus-visible]:outline-offset-2 has-[:focus-visible]:outline-focus',
                  visibility === o.value ? 'border-forest bg-raised shadow-soft' : 'border-line bg-paper hover:border-line-strong',
                )}
              >
                <input type="radio" value={o.value} className="sr-only" {...form.register('visibility')} />
                <o.icon className={cn('mt-0.5 size-5 shrink-0', visibility === o.value ? 'text-forest' : 'text-ink-faint')} aria-hidden />
                <span>
                  <span className="block text-sm font-medium text-ink">{o.label}</span>
                  <span className="block text-sm text-ink-muted">{o.hint}</span>
                </span>
              </label>
            ))}
          </div>
          {visibility === 'public' && (
            <label className="mt-4 flex cursor-pointer items-start gap-3">
              <input type="checkbox" className="mt-1 size-4 accent-forest" {...form.register('discoverable')} />
              <span>
                <span className="block text-sm font-medium text-ink">List me under Travellers</span>
                <span className="block text-sm text-ink-muted">People with an account can find you there by name, city and the travel styles in your settings.</span>
              </span>
            </label>
          )}
        </fieldset>

        {unexplained && <FormMessage tone="error">{describeError(save.error)}</FormMessage>}
        <div className="flex flex-wrap items-center gap-4">
          <Button type="submit" disabled={save.isPending}>
            {save.isPending && <LoaderCircle className="animate-spin" aria-hidden />} Save profile
          </Button>
          <p role="status" className="text-sm text-ink-muted">
            {save.isSuccess && !form.formState.isDirty ? 'Profile saved.' : ''}
          </p>
        </div>
      </form>
    </section>
  )
}
