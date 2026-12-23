import { Check, LoaderCircle, SendHorizontal, Trash2, Users, X } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { FormMessage, TextArea } from '@/components/forms/fields'
import { AiNotice } from '@/components/planner/AiNotice'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { suggestionDetails, suggestionTitle, useAsk, useAssistant, useClearConversation, useDecide, type AssistantMessage, type Suggestion } from '@/lib/assistant'
import { usePlannerStatus } from '@/lib/planner'
import type { TripDetail } from '@/lib/trips'
import { cn } from '@/lib/utils'

const ideas = ['What will the weather be like?', 'Which day is the fullest?', 'Suggest something for a free afternoon']

/** Questions about the trip. The assistant can only suggest changes: each one waits here for a yes or a no. */
export default function AssistantTab({ trip }: { trip: TripDetail }) {
  const conversation = useAssistant(trip.id)
  if (conversation.isPending) return <Skeleton className="h-72 w-full max-w-3xl" data-testid="assistant-loading" />
  if (conversation.isError) return <LoadError title="The assistant couldn’t be loaded" error={conversation.error} onRetry={() => conversation.refetch()} />
  const { canAsk, messages } = conversation.data
  return (
    <div className="max-w-3xl">
      <div className="flex items-start justify-between gap-4">
        <div>
          <h2 className="font-display text-display-sm text-ink">Trip assistant</h2>
          <p className="mt-2 text-ink-muted">Ask about your plans, the weather or distances. It uses AI, which can be wrong. It may suggest changes, and nothing changes until you say so.</p>
        </div>
        {messages.length > 0 && <Clear tripId={trip.id} />}
      </div>
      {messages.length > 0 && <Messages trip={trip} messages={messages} />}
      {canAsk ? (
        <Ask trip={trip} first={messages.length === 0} />
      ) : (
        <div className="mt-6">
          <EmptyState icon={<Users className="size-6 text-forest" aria-hidden />} title="Only for trips you’re on alone">
            Other people are on this trip, and they haven’t agreed to share their plans with an AI company. So the assistant doesn’t read it.
          </EmptyState>
        </div>
      )}
    </div>
  )
}

function Messages({ trip, messages }: { trip: TripDetail; messages: AssistantMessage[] }) {
  const end = useRef<HTMLDivElement>(null)
  const seen = useRef(messages.length)
  useEffect(() => {
    // Only for a new answer, so that opening the tab doesn't jump past the heading.
    if (messages.length > seen.current) end.current?.scrollIntoView({ block: 'nearest' })
    seen.current = messages.length
  }, [messages.length])
  return (
    <div role="log" aria-label="Conversation" className="mt-6 space-y-4">
      {messages.map((m) => (
        <div key={m.id} className={cn('flex flex-col', m.fromPerson ? 'items-end' : 'items-start')}>
          <p className={cn('max-w-[85%] rounded-lg px-4 py-2.5 whitespace-pre-line text-ink [overflow-wrap:anywhere]', m.fromPerson ? 'bg-sage-wash' : 'border border-line bg-raised')}>
            <span className="sr-only">{m.fromPerson ? 'You: ' : 'Assistant: '}</span>
            {m.text}
          </p>
          {m.sources.length > 0 && <p className="mt-1.5 max-w-[85%] text-sm text-ink-muted">Based on: {m.sources.join('; ')}.</p>}
          {m.proposals.length > 0 && (
            <ul aria-label="Suggested changes" className="mt-3 w-full space-y-3">
              {m.proposals.map((p) => (
                <SuggestionCard key={p.id} trip={trip} suggestion={p} />
              ))}
            </ul>
          )}
        </div>
      ))}
      <div ref={end} />
    </div>
  )
}

const outcomes = { applied: 'Done. Your trip has changed.', dismissed: 'You turned this down.', failed: 'Not done: the trip had changed, or it didn’t fit. Ask again if you still want it.' } as const

function SuggestionCard({ trip, suggestion: s }: { trip: TripDetail; suggestion: Suggestion }) {
  const decide = useDecide(trip.id)
  const card = useRef<HTMLLIElement>(null)
  const title = suggestionTitle(s)
  const answered = useRef(false)
  useEffect(() => {
    // The buttons go away with the answer. Keep the keyboard here, unless it has already moved on, and never scroll.
    if (s.status !== 'pending' && answered.current && document.activeElement === document.body) card.current?.focus({ preventScroll: true })
  }, [s.status])
  const act = (confirm: boolean) => {
    answered.current = true
    decide.mutate({ id: s.id, confirm })
  }
  return (
    <li ref={card} tabIndex={-1} className="rounded-lg border border-line-strong bg-raised p-4">
      <p className="font-medium text-ink [overflow-wrap:anywhere]">{title}</p>
      <ul className="mt-1 space-y-0.5 text-sm text-ink-muted [overflow-wrap:anywhere]">
        {suggestionDetails(s, trip.currency).map((d) => (
          <li key={d}>{d}</li>
        ))}
      </ul>
      {!s.after && <p className="mt-1 text-sm text-ink-muted">Its notes and booking reference go too. This can’t be undone.</p>}
      <div role="status" className="text-sm">
        {s.status !== 'pending' && <p className={cn('mt-3', s.status === 'applied' ? 'font-medium text-forest' : 'text-ink-muted')}>{outcomes[s.status]}</p>}
      </div>
      {decide.isError && (
        <div className="mt-3">
          <FormMessage tone="error">{decide.error.message}</FormMessage>
        </div>
      )}
      {s.status === 'pending' && (
        <div className="mt-3 flex flex-wrap gap-2">
          <Button size="sm" disabled={decide.isPending} onClick={() => act(true)} aria-label={`Yes, ${title.charAt(0).toLowerCase()}${title.slice(1)}`}>
            {decide.isPending && decide.variables.confirm ? <LoaderCircle className="animate-spin" aria-hidden /> : <Check aria-hidden />} {s.after ? (s.before ? 'Change it' : 'Add it') : 'Remove it'}
          </Button>
          <Button size="sm" variant="secondary" disabled={decide.isPending} onClick={() => act(false)} aria-label={`No, don’t ${title.charAt(0).toLowerCase()}${title.slice(1)}`}>
            <X aria-hidden /> No thanks
          </Button>
        </div>
      )}
    </li>
  )
}

function Ask({ trip, first }: { trip: TripDetail; first: boolean }) {
  const status = usePlannerStatus()
  const ask = useAsk(trip.id)
  const [text, setText] = useState('')
  const [accepted, setAccepted] = useState(false)
  const needsConsent = status.data?.hasConsent === false
  const left = status.data?.aiRequestsLeft
  const canSend = !!status.data && left !== 0 && (!needsConsent || accepted) && !ask.isPending && !!text.trim()
  const send = () => {
    if (canSend) ask.mutate({ text: text.trim(), accept: needsConsent ? status.data!.noticeVersion : undefined }, { onSuccess: () => setText('') })
  }
  return (
    <form
      className="mt-6 space-y-4"
      onSubmit={(e) => {
        e.preventDefault()
        send()
      }}
    >
      {first && (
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
        label="Your question"
        value={text}
        onChange={(e) => setText(e.target.value)}
        onKeyDown={(e) => {
          // Enter sends, Shift+Enter starts a line; never while an input method is composing.
          if (e.key === 'Enter' && !e.shiftKey && !e.nativeEvent.isComposing) {
            e.preventDefault()
            send()
          }
        }}
        maxLength={1000}
        rows={2}
        className="[&_textarea]:min-h-16"
      />
      <p role="status" className={ask.isPending ? 'flex items-center gap-2 text-sm text-ink-muted' : 'sr-only'}>
        {ask.isPending && (
          <>
            <LoaderCircle className="size-4 animate-spin" aria-hidden /> Looking into it. This can take up to a minute.
          </>
        )}
      </p>
      {(ask.isError || status.isError) && <FormMessage tone="error">{(ask.error ?? status.error)!.message}</FormMessage>}
      <div className="flex items-center justify-between gap-3">
        <p className="text-sm text-ink-muted">
          {left === undefined ? '' : left === 0 ? 'No AI requests left for now.' : `${left} AI ${left === 1 ? 'request' : 'requests'} left today. A question uses up to 3.`}
        </p>
        <Button type="submit" disabled={!canSend}>
          <SendHorizontal aria-hidden /> Ask
        </Button>
      </div>
    </form>
  )
}

function Clear({ tripId }: { tripId: string }) {
  const clear = useClearConversation(tripId)
  return (
    <div className="shrink-0 text-right">
      <Button variant="ghost" size="sm" disabled={clear.isPending} onClick={() => clear.mutate()}>
        <Trash2 aria-hidden /> Clear
        <span className="sr-only"> the conversation</span>
      </Button>
      {clear.isError && <FormMessage tone="error">{clear.error.message}</FormMessage>}
    </div>
  )
}
