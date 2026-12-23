import { LoaderCircle, SendHorizontal } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { AiNotice } from '@/components/planner/AiNotice'
import { FormMessage, TextArea } from '@/components/forms/fields'
import { Button } from '@/components/ui/button'
import { apiSend } from '@/lib/api'
import { planUrl, usePlanChange, usePlannerStatus, type Plan } from '@/lib/planner'
import { cn } from '@/lib/utils'

const ideas = ['Make day 1 more relaxed', 'Add a good place for dinner each day', 'Swap a museum for something outdoors']

/** Changes the plan by asking. What comes back is the changed plan; the page shows exactly what is different. */
export function PlanChat({ plan }: { plan: Plan }) {
  const status = usePlannerStatus()
  const [text, setText] = useState('')
  const [accepted, setAccepted] = useState(false)
  const log = useRef<HTMLDivElement>(null)
  const needsConsent = status.data?.hasConsent === false
  const left = status.data?.aiRequestsLeft

  const ask = usePlanChange(async (message: string) => {
    if (needsConsent) await apiSend('PUT', '/api/v1/planner/consent', { isAdult: true, noticeVersion: status.data!.noticeVersion })
    return apiSend<Plan>('POST', planUrl(plan, '/chat'), { revision: plan.revision, text: message })
  })
  const waiting = ask.isPending ? ask.variables : null

  useEffect(() => {
    if (log.current) log.current.scrollTop = log.current.scrollHeight
  }, [plan.messages.length, waiting])

  const canAsk = !!status.data && left !== 0 && (!needsConsent || accepted) && !ask.isPending
  const send = () => {
    const message = text.trim()
    if (message && canAsk) ask.mutate(message, { onSuccess: () => setText('') })
  }

  return (
    <section aria-labelledby="plan-chat" className="rounded-lg border border-line bg-raised">
      <div className="border-b border-line px-5 py-4">
        <h2 id="plan-chat" className="font-medium text-ink">
          Ask for changes
        </h2>
        <p className="mt-1 text-sm text-ink-muted">Only what you ask for changes, and you can always undo it.</p>
      </div>

      {(plan.messages.length > 0 || waiting) && (
        <div ref={log} role="log" aria-label="Conversation" tabIndex={0} className="max-h-72 space-y-3 overflow-y-auto px-5 py-4 xl:max-h-96">
          {plan.messages.map((m) => (
            <Bubble key={m.id} fromPerson={m.fromPerson} text={m.text} />
          ))}
          {waiting && (
            <>
              <Bubble fromPerson text={waiting} />
              <p className="flex items-center gap-2 text-sm text-ink-muted">
                <LoaderCircle className="size-4 animate-spin" aria-hidden /> Working on it…
              </p>
            </>
          )}
        </div>
      )}

      <form
        className="space-y-3 border-t border-line p-5"
        onSubmit={(e) => {
          e.preventDefault()
          send()
        }}
      >
        {plan.messages.length === 0 && !waiting && (
          <ul aria-label="Ideas" className="flex flex-wrap gap-2">
            {ideas.map((idea) => (
              <li key={idea}>
                <button type="button" onClick={() => setText(idea)} className="rounded-full border border-line-strong px-3 py-1.5 text-left text-sm text-ink-muted hover:text-ink">
                  {idea}
                </button>
              </li>
            ))}
          </ul>
        )}
        {needsConsent && <AiNotice accepted={accepted} onChange={setAccepted} />}
        <TextArea
          label="What would you like to change?"
          value={text}
          onChange={(e) => setText(e.target.value)}
          onKeyDown={(e) => {
            // Enter sends, Shift+Enter starts a line; never while an input method is composing (Tamil, Hindi, Japanese).
            if (e.key === 'Enter' && !e.shiftKey && !e.nativeEvent.isComposing) {
              e.preventDefault()
              send()
            }
          }}
          maxLength={1000}
          rows={2}
          className="[&_textarea]:min-h-16"
        />
        {ask.isError && <FormMessage tone="error">{ask.error.message}</FormMessage>}
        <div className="flex items-center justify-between gap-3">
          <p className="text-sm text-ink-muted">{left === undefined ? '' : left === 0 ? 'No AI requests left for now. You can still edit by hand.' : `${left} AI ${left === 1 ? 'request' : 'requests'} left today`}</p>
          <Button type="submit" disabled={!canAsk || !text.trim()}>
            <SendHorizontal aria-hidden /> Send
          </Button>
        </div>
      </form>
    </section>
  )
}

function Bubble({ fromPerson, text }: { fromPerson: boolean; text: string }) {
  return (
    <div className={cn('flex', fromPerson && 'justify-end')}>
      <p className={cn('max-w-[85%] rounded-lg px-3.5 py-2 text-sm whitespace-pre-line text-ink [overflow-wrap:anywhere]', fromPerson ? 'bg-sage-wash' : 'border border-line bg-paper')}>
        <span className="sr-only">{fromPerson ? 'You: ' : 'Atlas: '}</span>
        {text}
      </p>
    </div>
  )
}
