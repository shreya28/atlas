import type { FieldValues, Path, UseFormSetError } from 'react-hook-form'
import { z } from 'zod'
import { ApiError, fieldErrors } from './api'

// Zod would otherwise try to run code it makes up on the spot, to be faster. The site's content security policy forbids that.
z.config({ jitless: true })

export const email = z.string().trim().min(1, 'Enter your email address.').email('Enter a valid email address, like name@example.com.')
export const newPassword = z
  .string()
  .min(10, 'Use at least 10 characters. A few unrelated words work well.')
  .max(128, 'Use 128 characters or fewer.')

/** Puts the server's field errors on the matching inputs; returns true if any matched. */
export function applyServerErrors<T extends FieldValues>(error: unknown, setError: UseFormSetError<T>, fields: readonly string[]) {
  const errors = fieldErrors(error)
  const matched = Object.entries(errors).filter(([k]) => fields.includes(k))
  matched.forEach(([k, message]) => setError(k as Path<T>, { message }))
  return matched.length > 0
}

/** Plain-language text for errors that are not about one field. */
export function describeError(error: unknown): string {
  if (error instanceof ApiError) {
    if (error.status === 0) return error.message
    if (error.status === 429) return 'Too many attempts from this connection. Wait a minute, then try again.'
    if (error.problem?.detail) return error.problem.detail
  }
  return 'Something went wrong on our side. Try again in a moment.'
}
