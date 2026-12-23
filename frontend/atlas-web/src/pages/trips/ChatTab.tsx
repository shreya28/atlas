import { LoaderCircle, MessagesSquare, Send, Trash2 } from 'lucide-react'
import { useLayoutEffect, useRef, useState } from 'react'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { FormMessage, TextArea } from '@/components/forms/fields'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { formatMoment, useMessages, type Message } from '@/lib/group'
import { tripApi, useTripMutation, type TripDetail } from '@/lib/trips'
import { cn } from '@/lib/utils'

export default function ChatTab({ trip }: { trip: TripDetail }) {
  const chat = useMessages(trip.id)
  const [text, setText] = useState('')
  const send = useTripMutation((body: string) => tripApi(trip.id).send('POST', '/messages', { text: body }))
  const remove = useTripMutation((id: string) => tripApi(trip.id).send('DELETE', `/messages/${id}`))
  const box = useRef<HTMLDivElement>(null)
  // Follow new messages only while the reader is at the end; never pull them away from older ones.
  const atEnd = useRef(true)
  const messages: Message[] = chat.data ? [...chat.data.pages].reverse().flatMap((p) => p.messages) : []
  const last = messages.at(-1)?.id

  useLayoutEffect(() => {
    if (atEnd.current && box.current) box.current.scrollTop = box.current.scrollHeight
  }, [last])

  const submit = () => {
    const body = text.trim()
    if (!body || send.isPending) return
    atEnd.current = true
    setText('')
    // On failure the words come back, unless something new was typed meanwhile.
    send.mutate(body, { onError: () => setText((current) => current || body) })
  }

  return (
    <div className="max-w-3xl">
      <h2 className="font-display text-display-sm text-ink">Chat</h2>
      <p className="mt-2 text-ink-muted">Everyone on this trip can read and write here.</p>
      <div className="mt-6">
        {chat.isPending ? (
          <Skeleton className="h-64 w-full" />
        ) : chat.isError && !chat.data ? (
          <LoadError title="The chat couldn’t be loaded" error={chat.error} onRetry={() => chat.refetch()} />
        ) : messages.length === 0 ? (
          <EmptyState icon={<MessagesSquare className="size-6 text-forest" aria-hidden />} title="No messages yet">
            {trip.people > 1 ? 'Say hello to the others.' : 'Invite someone under People to start talking.'}
          </EmptyState>
        ) : (
          <div
            ref={box}
            role="log"
            aria-label="Messages"
            tabIndex={0}
            onScroll={(e) => {
              const el = e.currentTarget
              atEnd.current = el.scrollHeight - el.scrollTop - el.clientHeight < 48
            }}
            className="max-h-[55dvh] overflow-y-auto rounded-lg border border-line bg-raised p-4"
          >
            {chat.hasNextPage && (
              <div className="mb-4 text-center">
                <Button variant="ghost" size="sm" disabled={chat.isFetchingNextPage} onClick={() => chat.fetchNextPage()}>
                  {chat.isFetchingNextPage && <LoaderCircle className="animate-spin" aria-hidden />} Earlier messages
                </Button>
              </div>
            )}
            <ol className="space-y-3">
              {messages.map((m) => (
                <li key={m.id} className={cn('group flex items-start gap-1', m.isMine && 'flex-row-reverse')}>
                  <div className={cn('max-w-[85%] rounded-lg px-3.5 py-2.5', m.isMine ? 'bg-sage-wash' : 'bg-surface')}>
                    <p className="text-sm text-ink-muted">
                      <span className="font-medium text-ink">{m.isMine ? 'You' : m.author}</span> <time dateTime={m.createdAt}>{formatMoment(m.createdAt)}</time>
                    </p>
                    <p className="mt-0.5 whitespace-pre-wrap text-ink [overflow-wrap:anywhere]">{m.text}</p>
                  </div>
                  {(m.isMine || trip.role === 'Owner') && (
                    <Button
                      variant="ghost"
                      size="icon"
                      className="size-8 shrink-0"
                      aria-label={`Delete ${m.isMine ? 'your' : `${m.author}’s`} message: ${m.text.slice(0, 40)}`}
                      title="Delete"
                      disabled={remove.isPending}
                      onClick={() => remove.mutate(m.id)}
                    >
                      <Trash2 aria-hidden />
                    </Button>
                  )}
                </li>
              ))}
            </ol>
          </div>
        )}
      </div>
      <form
        className="mt-4 space-y-3"
        onSubmit={(e) => {
          e.preventDefault()
          submit()
        }}
      >
        <TextArea
          label="Your message"
          value={text}
          onChange={(e) => setText(e.target.value)}
          onKeyDown={(e) => {
            // Not while an input method (Tamil, Hindi, Japanese…) is still composing a word.
            if (e.key === 'Enter' && !e.shiftKey && !e.nativeEvent.isComposing) {
              e.preventDefault()
              submit()
            }
          }}
          maxLength={2000}
          rows={2}
          hint="Enter sends. Shift and Enter starts a new line."
        />
        {(send.error ?? remove.error) && <FormMessage tone="error">{(send.error ?? remove.error)?.message}</FormMessage>}
        <Button type="submit" disabled={!text.trim() || send.isPending}>
          {send.isPending ? <LoaderCircle className="animate-spin" aria-hidden /> : <Send aria-hidden />} Send
        </Button>
      </form>
    </div>
  )
}
