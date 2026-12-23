import { useId } from 'react'
import { Link } from 'react-router'

/**
 * The notice a person accepts before anything goes to an AI provider (DPDP Act, 2023).
 * When its meaning changes, raise AiConsentRecord.CurrentNotice in the API so everyone is asked again.
 */
export function AiNotice({ accepted, onChange, error }: { accepted: boolean; onChange: (accepted: boolean) => void; error?: string }) {
  const id = useId()
  return (
    <section aria-labelledby={`${id}-title`} className="rounded-lg border border-line-strong bg-raised p-5">
      <h3 id={`${id}-title`} className="font-medium text-ink">
        Before AI helps with your trips
      </h3>
      <ul className="mt-2 list-disc space-y-1.5 pl-5 text-sm text-ink-muted">
        <li>We send your destination, dates, number of travellers, budget, interests, notes, plan and chat messages to outside AI companies. If you ask the assistant about a saved trip, we send that trip’s name, dates, places and planned items with their times and costs. Their servers may be outside India.</li>
        <li>They may keep what we send, use it to improve their services, and have people read it. We don’t send your name, email address or account.</li>
        <li>Don’t write names, contact details, health information, or ID or payment numbers in your notes, chat or planned items.</li>
        <li>AI makes mistakes. Check places, prices and opening times before you book.</li>
      </ul>
      <p className="mt-3 text-sm text-ink-muted">
        You can stop this at any time in Settings, and everything else works without AI.{' '}
        <Link to="/privacy#ai" className="text-forest underline underline-offset-2">
          More about AI and your data
        </Link>
      </p>
      <label className="mt-4 flex cursor-pointer items-start gap-3 text-sm text-ink">
        <input
          type="checkbox"
          checked={accepted}
          onChange={(e) => onChange(e.target.checked)}
          aria-invalid={error ? true : undefined}
          aria-describedby={error ? `${id}-error` : undefined}
          className="mt-0.5 size-5 shrink-0 accent-forest"
        />
        I’m 18 or over, and I agree to this use of my trip details.
      </label>
      {error && (
        <p id={`${id}-error`} className="mt-2 text-sm text-danger">
          {error}
        </p>
      )}
    </section>
  )
}
