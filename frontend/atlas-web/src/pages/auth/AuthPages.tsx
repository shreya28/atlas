import { zodResolver } from '@hookform/resolvers/zod'
import { useMutation } from '@tanstack/react-query'
import { CircleCheck, LoaderCircle } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { useForm } from 'react-hook-form'
import { Link, Navigate, useLocation, useNavigate, useSearchParams } from 'react-router'
import { z } from 'zod'
import { FormMessage, TextField } from '@/components/forms/fields'
import { Button } from '@/components/ui/button'
import { ApiError, apiSend, fieldErrors } from '@/lib/api'
import { applyServerErrors, describeError, email, newPassword } from '@/lib/forms'
import { safeNext, useSession, useSetSession, type Me } from '@/lib/session'
import { AuthLayout } from './AuthLayout'

const Spinner = () => <LoaderCircle className="animate-spin" aria-hidden />

/* ---------------------------------- Sign in ---------------------------------- */

const signInSchema = z.object({ email, password: z.string().min(1, 'Enter your password.'), rememberMe: z.boolean() })
type SignInValues = z.infer<typeof signInSchema>

export function SignInPage() {
  const [params] = useSearchParams()
  const location = useLocation()
  const navigate = useNavigate()
  const session = useSession()
  const setSession = useSetSession()
  const next = safeNext(params.get('next'))
  const notice = (location.state as { notice?: string } | null)?.notice

  const form = useForm<SignInValues>({ resolver: zodResolver(signInSchema), defaultValues: { email: '', password: '', rememberMe: true } })
  const signIn = useMutation({
    mutationFn: (values: SignInValues) => apiSend<Me>('POST', '/api/v1/auth/sign-in', values),
    onSuccess: (me) => {
      setSession(me, { identityChanged: true })
      navigate(next, { replace: true })
    },
  })
  const resend = useMutation({
    mutationFn: () => apiSend('POST', '/api/v1/auth/resend-verification', { email: form.getValues('email') }),
  })

  if (session.data?.authenticated && !signIn.isPending) return <Navigate to={next} replace />

  const code = signIn.error instanceof ApiError ? signIn.error.problem?.errorCode : undefined
  const signUpLink = params.get('next') ? `/sign-up?next=${encodeURIComponent(next)}` : '/sign-up'

  return (
    <AuthLayout
      title="Sign in"
      intro="Pick up where you left off: your trips, saved places and plans."
      footer={
        <>
          New to Atlas?{' '}
          <Link to={signUpLink} className="font-medium text-forest underline-offset-4 hover:underline">
            Create an account
          </Link>
        </>
      }
    >
      <form noValidate onSubmit={form.handleSubmit((v) => signIn.mutate(v))} className="space-y-5">
        {notice && !signIn.error && <FormMessage tone="success">{notice}</FormMessage>}
        {signIn.error &&
          (code === 'auth.email_not_verified' ? (
            <FormMessage tone="error">
              <p>Confirm your email address before signing in. Use the link we sent you.</p>
              {resend.isSuccess ? (
                <p className="mt-2 font-medium">We’ve sent a new link. Check your inbox.</p>
              ) : (
                <Button type="button" variant="link" className="mt-1 h-auto" onClick={() => resend.mutate()} disabled={resend.isPending}>
                  Send a new link
                </Button>
              )}
            </FormMessage>
          ) : (
            <FormMessage tone="error">{describeError(signIn.error)}</FormMessage>
          ))}
        <TextField label="Email" type="email" autoComplete="email" error={form.formState.errors.email?.message} {...form.register('email')} />
        <TextField
          label="Password"
          type="password"
          autoComplete="current-password"
          error={form.formState.errors.password?.message}
          {...form.register('password')}
        />
        <div className="flex flex-wrap items-center justify-between gap-3">
          <label className="flex items-center gap-2 text-sm text-ink">
            <input type="checkbox" className="size-4 accent-forest" {...form.register('rememberMe')} />
            Keep me signed in
          </label>
          <Link to="/forgot-password" className="text-sm font-medium text-forest underline-offset-4 hover:underline">
            Forgot your password?
          </Link>
        </div>
        <Button type="submit" size="lg" className="w-full" disabled={signIn.isPending}>
          {signIn.isPending && <Spinner />} Sign in
        </Button>
      </form>
    </AuthLayout>
  )
}

/* ---------------------------------- Sign up ---------------------------------- */

const signUpSchema = z.object({
  displayName: z.string().trim().min(1, 'Enter the name other travellers will see.').max(60, 'Use 60 characters or fewer.'),
  email,
  password: newPassword,
  acceptTerms: z.boolean().refine((v) => v, 'Agree to the terms and privacy notice to create an account.'),
})
type SignUpValues = z.infer<typeof signUpSchema>

export function SignUpPage() {
  const navigate = useNavigate()
  const session = useSession()
  const [params] = useSearchParams()
  const form = useForm<SignUpValues>({
    resolver: zodResolver(signUpSchema),
    defaultValues: { displayName: '', email: '', password: '', acceptTerms: false },
  })
  const register = useMutation({
    mutationFn: (values: SignUpValues) => apiSend('POST', '/api/v1/auth/register', values),
    // The address travels in router state, never in the URL.
    onSuccess: (_, values) => navigate('/check-email', { state: { email: values.email.trim() } }),
    onError: (error) => applyServerErrors(error, form.setError, ['displayName', 'email', 'password', 'acceptTerms']),
  })

  if (session.data?.authenticated) return <Navigate to={safeNext(params.get('next'))} replace />
  const formError = register.error && Object.keys(fieldErrors(register.error)).length === 0

  return (
    <AuthLayout
      title="Create your account"
      intro="Save places, plan trips and travel with friends. It’s free."
      footer={
        <>
          Already have an account?{' '}
          <Link to="/sign-in" className="font-medium text-forest underline-offset-4 hover:underline">
            Sign in
          </Link>
        </>
      }
    >
      <form noValidate onSubmit={form.handleSubmit((v) => register.mutate(v))} className="space-y-5">
        {formError && <FormMessage tone="error">{describeError(register.error)}</FormMessage>}
        <TextField
          label="Your name"
          autoComplete="name"
          hint="Shown on anything you share. You can change it later."
          error={form.formState.errors.displayName?.message}
          {...form.register('displayName')}
        />
        <TextField label="Email" type="email" autoComplete="email" error={form.formState.errors.email?.message} {...form.register('email')} />
        <TextField
          label="Password"
          type="password"
          autoComplete="new-password"
          hint="At least 10 characters. A few unrelated words are easy to remember and hard to guess."
          error={form.formState.errors.password?.message}
          {...form.register('password')}
        />
        <div>
          <label className="flex items-start gap-2.5 text-sm text-ink">
            <input
              type="checkbox"
              className="mt-0.5 size-4 shrink-0 accent-forest"
              aria-invalid={form.formState.errors.acceptTerms ? true : undefined}
              {...form.register('acceptTerms')}
            />
            <span>
              I agree to the{' '}
              <Link to="/privacy#terms" target="_blank" className="font-medium text-forest underline underline-offset-4">
                terms of use
              </Link>{' '}
              and have read the{' '}
              <Link to="/privacy" target="_blank" className="font-medium text-forest underline underline-offset-4">
                privacy notice
              </Link>
              .
            </span>
          </label>
          {form.formState.errors.acceptTerms && (
            <p className="mt-1.5 text-sm text-danger" role="alert">
              {form.formState.errors.acceptTerms.message}
            </p>
          )}
        </div>
        <Button type="submit" size="lg" className="w-full" disabled={register.isPending}>
          {register.isPending && <Spinner />} Create account
        </Button>
      </form>
    </AuthLayout>
  )
}

/* -------------------------------- Check email -------------------------------- */

export function CheckEmailPage() {
  const location = useLocation()
  const address = (location.state as { email?: string } | null)?.email
  const [sentAgainAt, setSentAgainAt] = useState<number | null>(null)
  const resend = useMutation({
    mutationFn: () => apiSend('POST', '/api/v1/auth/resend-verification', { email: address }),
    onSuccess: () => setSentAgainAt(Date.now()),
  })

  return (
    <AuthLayout
      title="Check your email"
      intro={
        address ? (
          <>
            We’ve sent a link to <span className="font-medium text-ink">{address}</span>. Open it to confirm your address. It works for 24
            hours.
          </>
        ) : (
          'We’ve sent you a link. Open it to confirm your address. It works for 24 hours.'
        )
      }
      footer={
        <>
          Confirmed already?{' '}
          <Link to="/sign-in" className="font-medium text-forest underline-offset-4 hover:underline">
            Sign in
          </Link>
        </>
      }
    >
      <p className="text-sm text-ink-muted">Nothing there after a few minutes? Check your spam folder, or ask for another link.</p>
      {address && (
        <div className="mt-5 space-y-4">
          {sentAgainAt && <FormMessage tone="success">We’ve sent another link. The earlier one still works too.</FormMessage>}
          {resend.isError && <FormMessage tone="error">{describeError(resend.error)}</FormMessage>}
          <Button variant="secondary" onClick={() => resend.mutate()} disabled={resend.isPending || sentAgainAt !== null}>
            {resend.isPending && <Spinner />} Send another link
          </Button>
        </div>
      )}
    </AuthLayout>
  )
}

/* -------------------------------- Verify email ------------------------------- */

/** Links in emails carry their code after the #, which browsers don't send to any server. */
function useEmailLink() {
  const { hash } = useLocation()
  return new URLSearchParams(hash.slice(1))
}

export function VerifyEmailPage() {
  const params = useEmailLink()
  const userId = params.get('user')
  const token = params.get('token')
  const verify = useMutation({ mutationFn: () => apiSend('POST', '/api/v1/auth/verify-email', { userId, token }) })
  const started = useRef(false)
  const linkIsComplete = Boolean(userId && token)

  useEffect(() => {
    // Strict mode runs effects twice in development; the link must only be used once.
    if (linkIsComplete && !started.current) {
      started.current = true
      verify.mutate()
    }
  }, [linkIsComplete, verify])

  if (!linkIsComplete || verify.isError) {
    const expired = !linkIsComplete || (verify.error instanceof ApiError && verify.error.problem?.errorCode === 'auth.invalid_link')
    return (
      <AuthLayout title={expired ? 'This link doesn’t work' : 'We couldn’t confirm your email'}>
        <FormMessage tone="error">
          {expired
            ? 'It may have expired, been used already, or been cut short when copied. Sign in and we’ll offer to send a new one.'
            : describeError(verify.error)}
        </FormMessage>
        <div className="mt-6 flex flex-wrap gap-3">
          {!expired && <Button onClick={() => verify.mutate()}>Try again</Button>}
          <Button variant={expired ? 'primary' : 'secondary'} asChild>
            <Link to="/sign-in">Go to sign in</Link>
          </Button>
        </div>
      </AuthLayout>
    )
  }

  if (verify.isSuccess) {
    return (
      <AuthLayout title="Email confirmed">
        <div className="flex gap-3" role="status">
          <CircleCheck className="mt-0.5 size-5 shrink-0 text-forest" aria-hidden />
          <p className="text-ink">Your account is ready. Sign in to start planning.</p>
        </div>
        <Button size="lg" className="mt-8" asChild>
          <Link to="/sign-in">Sign in</Link>
        </Button>
      </AuthLayout>
    )
  }

  return (
    <AuthLayout title="Confirming your email">
      <p className="flex items-center gap-2 text-ink-muted" role="status">
        <Spinner /> One moment…
      </p>
    </AuthLayout>
  )
}

/* ------------------------------ Forgot password ------------------------------ */

const forgotSchema = z.object({ email })

export function ForgotPasswordPage() {
  const form = useForm<{ email: string }>({ resolver: zodResolver(forgotSchema), defaultValues: { email: '' } })
  const request = useMutation({ mutationFn: (values: { email: string }) => apiSend('POST', '/api/v1/auth/forgot-password', values) })

  return (
    <AuthLayout
      title="Reset your password"
      intro="Enter the email address you signed up with and we’ll send you a link to choose a new password."
      footer={
        <>
          Remembered it?{' '}
          <Link to="/sign-in" className="font-medium text-forest underline-offset-4 hover:underline">
            Sign in
          </Link>
        </>
      }
    >
      {request.isSuccess ? (
        <FormMessage tone="success">
          If an account uses that address, a reset link is on its way. It works for one hour. Check your spam folder if it doesn’t arrive.
        </FormMessage>
      ) : (
        <form noValidate onSubmit={form.handleSubmit((v) => request.mutate(v))} className="space-y-5">
          {request.isError && <FormMessage tone="error">{describeError(request.error)}</FormMessage>}
          <TextField label="Email" type="email" autoComplete="email" error={form.formState.errors.email?.message} {...form.register('email')} />
          <Button type="submit" size="lg" className="w-full" disabled={request.isPending}>
            {request.isPending && <Spinner />} Send reset link
          </Button>
        </form>
      )}
    </AuthLayout>
  )
}

/* ------------------------------- Reset password ------------------------------ */

const resetSchema = z
  .object({ newPassword, confirm: z.string() })
  .refine((v) => v.newPassword === v.confirm, { path: ['confirm'], message: 'The two passwords don’t match.' })
type ResetValues = z.infer<typeof resetSchema>

export function ResetPasswordPage() {
  const params = useEmailLink()
  const navigate = useNavigate()
  const userId = params.get('user')
  const token = params.get('token')
  const form = useForm<ResetValues>({ resolver: zodResolver(resetSchema), defaultValues: { newPassword: '', confirm: '' } })
  const reset = useMutation({
    mutationFn: (v: ResetValues) => apiSend('POST', '/api/v1/auth/reset-password', { userId, token, newPassword: v.newPassword }),
    onSuccess: () => navigate('/sign-in', { replace: true, state: { notice: 'Password changed. Sign in with your new password.' } }),
    onError: (error) => applyServerErrors(error, form.setError, ['newPassword']),
  })

  const invalid = !userId || !token || (reset.error instanceof ApiError && reset.error.problem?.errorCode === 'auth.invalid_link')
  if (invalid) {
    return (
      <AuthLayout title="This link doesn’t work">
        <FormMessage tone="error">Reset links work once, for one hour. Ask for a new one and use the newest email.</FormMessage>
        <Button className="mt-6" asChild>
          <Link to="/forgot-password">Send a new link</Link>
        </Button>
      </AuthLayout>
    )
  }

  const formError = reset.error && Object.keys(fieldErrors(reset.error)).length === 0
  return (
    <AuthLayout title="Choose a new password" intro="This also signs you out everywhere else, in case someone else had your old one.">
      <form noValidate onSubmit={form.handleSubmit((v) => reset.mutate(v))} className="space-y-5">
        {formError && <FormMessage tone="error">{describeError(reset.error)}</FormMessage>}
        <TextField
          label="New password"
          type="password"
          autoComplete="new-password"
          hint="At least 10 characters."
          error={form.formState.errors.newPassword?.message}
          {...form.register('newPassword')}
        />
        <TextField
          label="Type it again"
          type="password"
          autoComplete="new-password"
          error={form.formState.errors.confirm?.message}
          {...form.register('confirm')}
        />
        <Button type="submit" size="lg" className="w-full" disabled={reset.isPending}>
          {reset.isPending && <Spinner />} Save new password
        </Button>
      </form>
    </AuthLayout>
  )
}
