import type { APIRequestContext, Page } from '@playwright/test'
import { expect } from './fixtures'

/** Mailpit catches every email the API sends in development (http://localhost:8025). */
export const MAILPIT = process.env.MAILPIT_URL ?? 'http://localhost:8025'
export const PASSWORD = 'correct horse battery'

/** Throwaway, clearly fake addresses (DPDP: never real people's data in tests). */
export const newEmail = (prefix = 'e2e') => `${prefix}-${crypto.randomUUID().slice(0, 12)}@example.test`

export async function apiUp(request: APIRequestContext): Promise<boolean> {
  const api = await request.get('/health/ready', { timeout: 30_000 }).catch(() => null)
  return api?.ok() ?? false
}

export async function servicesUp(request: APIRequestContext): Promise<string | null> {
  if (!(await apiUp(request))) return 'API is not running (start Atlas.AppHost or the API); account flows need the real backend'
  const mail = await fetch(`${MAILPIT}/api/v1/info`, { signal: AbortSignal.timeout(15_000) }).catch(() => null)
  if (!mail?.ok) return 'Mailpit is not running; account flows read the emails the API sends'
  return null
}

/** Waits for the newest email to `to` whose subject contains `subject`, and returns the account link's path. */
export async function mailLink(to: string, subject: string): Promise<string> {
  const query = encodeURIComponent(`to:"${to}"`)
  for (let attempt = 0; attempt < 60; attempt++) {
    const search = (await (await fetch(`${MAILPIT}/api/v1/search?query=${query}`)).json()) as { messages: { ID: string; Subject: string }[] }
    const hit = search.messages.find((m) => m.Subject.includes(subject))
    if (hit) {
      const message = (await (await fetch(`${MAILPIT}/api/v1/message/${hit.ID}`)).json()) as { Text: string }
      const path = /\/(verify-email|reset-password)#user=[0-9a-f-]{36}&token=[A-Za-z0-9_-]+/.exec(message.Text)?.[0]
      if (!path) throw new Error(`No account link in "${hit.Subject}"`)
      return path
    }
    await new Promise((r) => setTimeout(r, 250))
  }
  throw new Error(`No email to ${to} about "${subject}" within 15 seconds`)
}

/** Creates and confirms an account through the API (not the UI), for tests about something else. */
export async function createVerifiedUser(request: APIRequestContext, displayName = 'Test Traveller') {
  const email = newEmail()
  const csrf = async () => ((await (await request.get('/api/v1/auth/csrf')).json()) as { token: string }).token
  const register = await request.post('/api/v1/auth/register', {
    headers: { 'X-XSRF-TOKEN': await csrf() },
    data: { email, password: PASSWORD, displayName, acceptTerms: true },
  })
  expect(register.status()).toBe(202)
  const params = new URLSearchParams((await mailLink(email, 'Confirm your email')).split('#')[1])
  const verify = await request.post('/api/v1/auth/verify-email', {
    headers: { 'X-XSRF-TOKEN': await csrf() },
    data: { userId: params.get('user'), token: params.get('token') },
  })
  expect(verify.status()).toBe(204)
  return { email, displayName }
}

export async function signInThroughUi(page: Page, email: string, password = PASSWORD) {
  await page.goto('/sign-in')
  await page.getByLabel('Email').fill(email)
  await page.getByLabel('Password').fill(password)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page).toHaveURL(/\/discover$/, { timeout: 15_000 })
}

/** A valid 1×1 PNG, enough to exercise the real upload and re-encoding path. */
export const tinyPng = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==',
  'base64',
)
