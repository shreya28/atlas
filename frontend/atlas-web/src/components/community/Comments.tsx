import { Flag, LoaderCircle, Reply, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { LoadError } from '@/components/destinations/States'
import { TextArea } from '@/components/forms/fields'
import { Modal, ModalActions, ModalError } from '@/components/trips/Modal'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { apiSend, fieldErrors } from '@/lib/api'
import { api, count, itemsOf, useCommunityMutation, useMembership, usePaged, type Post, type PostComment } from '@/lib/community'
import { AuthorLine, JoinNotice, MoreButton } from './Bits'
import { ReportDialog } from './Dialogs'

export function Comments({ post }: { post: Post }) {
  const comments = usePaged<PostComment>(`/posts/${post.id}/comments`)
  const need = useMembership()
  const items = itemsOf(comments.data?.pages)
  return (
    <section id="comments" aria-labelledby="comments-title" className="mt-10 scroll-mt-20 border-t border-line pt-8">
      <h2 id="comments-title" className="font-display text-display-sm text-ink">
        {post.comments === 0 ? 'Comments' : count(post.comments, 'comment')}
      </h2>
      <div className="mt-5">{need === null ? <CommentForm postId={post.id} label="Add a comment" /> : need !== 'loading' && <JoinNotice need={need} to="comment" />}</div>
      <div className="mt-8">
        {comments.isPending ? (
          <Skeleton className="h-20 w-full" />
        ) : comments.isError && !comments.data ? (
          <LoadError title="The comments couldn’t be loaded" error={comments.error} onRetry={() => comments.refetch()} />
        ) : (
          items.length > 0 && (
            <ul aria-label="Comments" className="space-y-8">
              {items.map((c) => (
                <li key={c.id}>
                  <CommentView postId={post.id} comment={c} canReply={need === null} />
                </li>
              ))}
            </ul>
          )
        )}
        <MoreButton query={comments}>Show more comments</MoreButton>
      </div>
    </section>
  )
}

function CommentView({ postId, comment: c, canReply, parentId }: { postId: string; comment: PostComment; canReply: boolean; parentId?: string }) {
  const [replying, setReplying] = useState(false)
  const [dialog, setDialog] = useState<'report' | 'delete' | null>(null)
  const signedIn = useMembership() !== 'guest'
  const remove = useCommunityMutation(() => apiSend('DELETE', `${api}/comments/${c.id}`))
  return (
    <>
      <article aria-label={`Comment by ${c.author.name}`}>
        <AuthorLine author={c.author} at={c.createdAt} />
        <p className="mt-2 max-w-prose whitespace-pre-line text-ink [overflow-wrap:anywhere] sm:pl-13">{c.body}</p>
        <div className="mt-1 -ml-3 flex flex-wrap sm:pl-13">
          {canReply && (
            <Button variant="ghost" size="sm" aria-expanded={replying} aria-label={`Reply to ${c.author.name}`} onClick={() => setReplying(!replying)}>
              <Reply aria-hidden /> Reply
            </Button>
          )}
          {signedIn && !c.isMine && (
            <Button variant="ghost" size="sm" aria-label={`Report the comment by ${c.author.name}`} onClick={() => setDialog('report')}>
              <Flag aria-hidden /> Report
            </Button>
          )}
          {c.canDelete && (
            <Button variant="ghost" size="sm" aria-label={`Delete the comment by ${c.author.name}`} onClick={() => setDialog('delete')}>
              <Trash2 aria-hidden /> Delete
            </Button>
          )}
        </div>
      </article>
      {replying && (
        <div className="mt-3 sm:pl-13">
          <CommentForm postId={postId} parentId={parentId ?? c.id} label={`Reply to ${c.author.name}`} onDone={() => setReplying(false)} />
        </div>
      )}
      {c.replies.length > 0 && (
        <ul aria-label={`Replies to ${c.author.name}`} className="mt-5 space-y-5 border-l border-line pl-4 sm:ml-5 sm:pl-8">
          {c.replies.map((r) => (
            <li key={r.id}>
              <CommentView postId={postId} comment={r} canReply={canReply} parentId={c.id} />
            </li>
          ))}
        </ul>
      )}
      <ReportDialog subject="comment" id={c.id} open={dialog === 'report'} onOpenChange={(o) => setDialog(o ? 'report' : null)} />
      <Modal open={dialog === 'delete'} onOpenChange={(o) => setDialog(o ? 'delete' : null)} title="Delete this comment?" description={parentId ? 'It goes for good.' : 'It goes for good, with the replies to it.'}>
        <form
          className="mt-5 space-y-4"
          onSubmit={(e) => {
            e.preventDefault()
            remove.mutate(undefined, { onSuccess: () => setDialog(null) })
          }}
        >
          <ModalError error={remove.error} show />
          <ModalActions busy={remove.isPending} submitLabel="Delete" danger />
        </form>
      </Modal>
    </>
  )
}

function CommentForm({ postId, parentId, label, onDone }: { postId: string; parentId?: string; label: string; onDone?: () => void }) {
  const [body, setBody] = useState('')
  const send = useCommunityMutation(() => apiSend('POST', `${api}/posts/${postId}/comments`, { body: body.trim(), parentId: parentId ?? null }))
  return (
    <form
      onSubmit={(e) => {
        e.preventDefault()
        if (body.trim()) send.mutate(undefined, { onSuccess: () => (setBody(''), onDone?.()) })
      }}
    >
      <TextArea label={label} rows={2} maxLength={1000} className="[&_textarea]:min-h-18" value={body} onChange={(e) => setBody(e.target.value)} error={send.error ? (fieldErrors(send.error).body ?? send.error.message) : undefined} />
      <div className="mt-2 flex justify-end gap-2">
        {onDone && (
          <Button type="button" variant="ghost" size="sm" onClick={onDone}>
            Cancel
          </Button>
        )}
        <Button type="submit" size="sm" disabled={!body.trim() || send.isPending}>
          {send.isPending && <LoaderCircle className="animate-spin" aria-hidden />}
          {parentId ? 'Reply' : 'Comment'}
        </Button>
      </div>
    </form>
  )
}
