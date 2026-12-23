import { zodResolver } from '@hookform/resolvers/zod'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Download, LoaderCircle, LogOut, Trash2 } from 'lucide-react'
import { Dialog } from 'radix-ui'
import { useState } from 'react'
import { useForm, useWatch } from 'react-hook-form'
import { Link, useNavigate } from 'react-router'
import { z } from 'zod'
import { FormMessage, SelectField, TextField } from '@/components/forms/fields'
import { Button } from '@/components/ui/button'
import { apiSend } from '@/lib/api'
import { applyServerErrors, describeError, newPassword } from '@/lib/forms'
import { plannerKey, usePlannerStatus } from '@/lib/planner'
import { currencies, travelStyles, useSession, useSetSession, type DistanceUnit, type Me } from '@/lib/session'
import { cn } from '@/lib/utils'

const Spinner = () => <LoaderCircle className="animate-spin" aria-hidden />

/** Account settings for a signed-in traveller; a prompt to sign in for guests. */
export function AccountSettings() {
  const session = useSession()
  if (session.isPending || session.isError) return null

  if (!session.data.authenticated) {
    return (
      <section aria-labelledby="account" className="mt-14 border-t border-line pt-10">
        <h2 id="account" className="text-lg font-medium text-ink">
          Account
        </h2>
        <p className="mt-1 text-ink-muted">Sign in to set your currency, travel styles and password, or to download or delete your data.</p>
        <div className="mt-5 flex flex-wrap gap-3">
          <Button asChild>
            <Link to="/sign-in?next=%2Fsettings">Sign in</Link>
          </Button>
          <Button variant="secondary" asChild>
            <Link to="/sign-up">Create an account</Link>
          </Button>
        </div>
      </section>
    )
  }

  const me = session.data.user!
  return (
    <>
      <PreferencesSection me={me} key={`prefs-${me.id}`} />
      <AiSection />
      <PasswordSection />
      <SessionsSection />
      <DataSection />
    </>
  )
}

function Section({ id, title, intro, children }: { id: string; title: string; intro: string; children: React.ReactNode }) {
  return (
    <section aria-labelledby={id} className="mt-14 border-t border-line pt-10">
      <h2 id={id} className="text-lg font-medium text-ink">
        {title}
      </h2>
      <p className="mt-1 text-ink-muted">{intro}</p>
      <div className="mt-6">{children}</div>
    </section>
  )
}

/* -------------------------------- Preferences -------------------------------- */

const currencyNames = new Intl.DisplayNames(undefined, { type: 'currency' })

type PreferenceValues = { currency: string; distanceUnit: DistanceUnit; travelStyles: string[] }

function PreferencesSection({ me }: { me: Me }) {
  const setSession = useSetSession()
  const form = useForm<PreferenceValues>({
    defaultValues: {
      currency: me.preferences.currency ?? '',
      distanceUnit: me.preferences.distanceUnit,
      travelStyles: me.preferences.travelStyles,
    },
  })
  const save = useMutation({
    mutationFn: (v: PreferenceValues) => apiSend<Me>('PUT', '/api/v1/me/preferences', { ...v, currency: v.currency || null }),
    onSuccess: (updated) => {
      setSession(updated)
      form.reset(form.getValues())
    },
  })
  const chosen = useWatch({ control: form.control, name: 'travelStyles' })
  const unit = useWatch({ control: form.control, name: 'distanceUnit' })

  return (
    <Section id="preferences" title="Travel preferences" intro="Used to show prices and distances your way, and to suggest places you’ll like.">
      <form noValidate onSubmit={form.handleSubmit((v) => save.mutate(v))} className="space-y-6">
        <div className="grid gap-6 sm:grid-cols-2">
          <SelectField label="Currency" {...form.register('currency')}>
            <option value="">No preference</option>
            {currencies.map((c) => (
              <option key={c} value={c}>
                {c} · {currencyNames.of(c)}
              </option>
            ))}
          </SelectField>
          <fieldset>
            <legend className="text-sm font-medium text-ink">Distances</legend>
            <div className="mt-1.5 inline-flex rounded-md border border-line-strong p-0.5">
              {(['km', 'mi'] as const).map((u) => (
                <label
                  key={u}
                  className={cn(
                    'cursor-pointer rounded px-4 py-2 text-sm transition-colors has-[:focus-visible]:outline-2 has-[:focus-visible]:outline-focus',
                    unit === u ? 'bg-forest text-on-forest' : 'text-ink-muted hover:text-ink',
                  )}
                >
                  <input type="radio" value={u} className="sr-only" {...form.register('distanceUnit')} />
                  {u === 'km' ? 'Kilometres' : 'Miles'}
                </label>
              ))}
            </div>
          </fieldset>
        </div>

        <fieldset>
          <legend className="text-sm font-medium text-ink">Trips you enjoy</legend>
          <div className="mt-2 flex flex-wrap gap-2">
            {travelStyles.map((s) => {
              const on = chosen.includes(s.value)
              return (
                <label
                  key={s.value}
                  className={cn(
                    'cursor-pointer rounded-full border px-3.5 py-1.5 text-sm transition-colors has-[:focus-visible]:outline-2 has-[:focus-visible]:outline-offset-2 has-[:focus-visible]:outline-focus',
                    on ? 'border-forest bg-sage-wash text-forest' : 'border-line-strong text-ink-muted hover:text-ink',
                  )}
                >
                  <input type="checkbox" value={s.value} className="sr-only" {...form.register('travelStyles')} />
                  {s.label}
                </label>
              )
            })}
          </div>
        </fieldset>

        {save.isError && <FormMessage tone="error">{describeError(save.error)}</FormMessage>}
        <div className="flex flex-wrap items-center gap-4">
          <Button type="submit" disabled={save.isPending}>
            {save.isPending && <Spinner />} Save preferences
          </Button>
          <p role="status" className="text-sm text-ink-muted">
            {save.isSuccess && !form.formState.isDirty ? 'Preferences saved.' : ''}
          </p>
        </div>
      </form>
    </Section>
  )
}

/* -------------------------------------- AI ------------------------------------ */

function AiSection() {
  const queryClient = useQueryClient()
  const status = usePlannerStatus()
  const withdraw = useMutation({
    mutationFn: () => apiSend('DELETE', '/api/v1/planner/consent'),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: [...plannerKey, 'status'] }),
  })
  return (
    <Section id="ai" title="AI and your trips" intro="Whether the trip planner and assistant may send your trip details to outside AI companies.">
      {status.isError || withdraw.isError ? (
        <div className="mb-4">
          <FormMessage tone="error">{describeError(withdraw.error ?? status.error)}</FormMessage>
        </div>
      ) : null}
      <p role="status" className="text-ink">
        {status.data ? (status.data.hasConsent ? 'You allow this. You can stop it now; your plans stay.' : 'Off. Nothing is sent. You’re asked before AI is used.') : ''}
      </p>
      {status.data?.hasConsent && (
        <Button variant="secondary" className="mt-4" onClick={() => withdraw.mutate()} disabled={withdraw.isPending}>
          {withdraw.isPending && <Spinner />} Stop using AI for my trips
        </Button>
      )}
    </Section>
  )
}

/* ---------------------------------- Password --------------------------------- */

const passwordSchema = z
  .object({ currentPassword: z.string().min(1, 'Enter your current password.'), newPassword, confirm: z.string() })
  .refine((v) => v.newPassword === v.confirm, { path: ['confirm'], message: 'The two passwords don’t match.' })
type PasswordValues = z.infer<typeof passwordSchema>

function PasswordSection() {
  const form = useForm<PasswordValues>({
    resolver: zodResolver(passwordSchema),
    defaultValues: { currentPassword: '', newPassword: '', confirm: '' },
  })
  const change = useMutation({
    mutationFn: (v: PasswordValues) =>
      apiSend('POST', '/api/v1/auth/change-password', { currentPassword: v.currentPassword, newPassword: v.newPassword }),
    onSuccess: () => form.reset(),
    onError: (error) => applyServerErrors(error, form.setError, ['currentPassword', 'newPassword']),
  })
  const errors = form.formState.errors
  const unexplained = change.isError && Object.keys(errors).length === 0

  return (
    <Section id="password" title="Password" intro="Changing it signs you out on your other devices.">
      <form noValidate onSubmit={form.handleSubmit((v) => change.mutate(v))} className="max-w-sm space-y-5">
        {change.isSuccess && <FormMessage tone="success">Password changed. Your other devices have been signed out.</FormMessage>}
        {unexplained && <FormMessage tone="error">{describeError(change.error)}</FormMessage>}
        <TextField
          label="Current password"
          type="password"
          autoComplete="current-password"
          error={errors.currentPassword?.message}
          {...form.register('currentPassword')}
        />
        <TextField
          label="New password"
          type="password"
          autoComplete="new-password"
          hint="At least 10 characters."
          error={errors.newPassword?.message}
          {...form.register('newPassword')}
        />
        <TextField label="Type it again" type="password" autoComplete="new-password" error={errors.confirm?.message} {...form.register('confirm')} />
        <Button type="submit" disabled={change.isPending}>
          {change.isPending && <Spinner />} Change password
        </Button>
      </form>
    </Section>
  )
}

/* ---------------------------------- Sessions --------------------------------- */

function SessionsSection() {
  const navigate = useNavigate()
  const setSession = useSetSession()
  const everywhere = useMutation({
    mutationFn: () => apiSend('POST', '/api/v1/auth/sign-out-everywhere'),
    onSuccess: () => {
      navigate('/sign-in', { replace: true, state: { notice: 'You’ve been signed out on every device, including this one.' } })
      setSession(null, { identityChanged: true })
    },
  })

  return (
    <Section
      id="devices"
      title="Signed-in devices"
      intro="Lost a phone or used a shared computer? Sign out everywhere, then sign in again here."
    >
      {everywhere.isError && (
        <div className="mb-4">
          <FormMessage tone="error">{describeError(everywhere.error)}</FormMessage>
        </div>
      )}
      <Button variant="secondary" onClick={() => everywhere.mutate()} disabled={everywhere.isPending}>
        {everywhere.isPending ? <Spinner /> : <LogOut aria-hidden />} Sign out everywhere
      </Button>
    </Section>
  )
}

/* ------------------------------------ Data ----------------------------------- */

function DataSection() {
  return (
    <Section id="data" title="Your data" intro="Take a copy of everything Atlas holds about you, or delete your account.">
      <div className="flex flex-wrap gap-3">
        <Button variant="secondary" asChild>
          <a href="/api/v1/me/export" download>
            <Download aria-hidden /> Download my data
          </a>
        </Button>
        <DeleteAccountDialog />
      </div>
    </Section>
  )
}

function DeleteAccountDialog() {
  const navigate = useNavigate()
  const setSession = useSetSession()
  const [open, setOpen] = useState(false)
  const form = useForm<{ password: string }>({
    resolver: zodResolver(z.object({ password: z.string().min(1, 'Enter your password to confirm.') })),
    defaultValues: { password: '' },
  })
  const remove = useMutation({
    mutationFn: (v: { password: string }) => apiSend('POST', '/api/v1/me/delete', v),
    onSuccess: () => {
      navigate('/sign-in', { replace: true, state: { notice: 'Your account and everything in it have been deleted.' } })
      setSession(null, { identityChanged: true })
    },
    onError: (error) => applyServerErrors(error, form.setError, ['password']),
  })
  const unexplained = remove.isError && !form.formState.errors.password

  return (
    <Dialog.Root
      open={open}
      onOpenChange={(next) => {
        setOpen(next)
        if (!next) {
          form.reset()
          remove.reset()
        }
      }}
    >
      <Dialog.Trigger asChild>
        <Button variant="ghost" className="text-danger hover:bg-danger/5 hover:text-danger">
          <Trash2 aria-hidden /> Delete account
        </Button>
      </Dialog.Trigger>
      <Dialog.Portal>
        <Dialog.Overlay className="fixed inset-0 z-50 bg-ink/40" />
        <Dialog.Content className="fixed top-1/2 left-1/2 z-50 w-[calc(100%-2.5rem)] max-w-md -translate-x-1/2 -translate-y-1/2 rounded-lg border border-line bg-paper p-6 shadow-lifted">
          <Dialog.Title className="text-lg font-medium text-ink">Delete your account?</Dialog.Title>
          <Dialog.Description className="mt-2 text-sm text-ink-muted">
            This permanently removes your profile, photo, preferences and sign-in. It can’t be undone. Download your data first if you want
            a copy.
          </Dialog.Description>
          <form noValidate onSubmit={form.handleSubmit((v) => remove.mutate(v))} className="mt-6 space-y-5">
            {unexplained && <FormMessage tone="error">{describeError(remove.error)}</FormMessage>}
            <TextField
              label="Your password"
              type="password"
              autoComplete="current-password"
              error={form.formState.errors.password?.message}
              {...form.register('password')}
            />
            <div className="flex flex-wrap justify-end gap-3">
              <Dialog.Close asChild>
                <Button type="button" variant="secondary">
                  Keep my account
                </Button>
              </Dialog.Close>
              <Button type="submit" className="bg-danger text-paper hover:bg-danger/90" disabled={remove.isPending}>
                {remove.isPending && <Spinner />} Delete my account
              </Button>
            </div>
          </form>
        </Dialog.Content>
      </Dialog.Portal>
    </Dialog.Root>
  )
}
