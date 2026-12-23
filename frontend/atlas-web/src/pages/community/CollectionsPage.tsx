import { Library, Plus } from 'lucide-react'
import { useState } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { JoinNotice, LinkTabs } from '@/components/community/Bits'
import { ListDialog } from '@/components/community/Dialogs'
import { ListCards } from '@/components/community/ListCards'
import { EmptyState } from '@/components/destinations/States'
import { Button } from '@/components/ui/button'
import { useSession } from '@/lib/session'

const tabs = [
  { key: 'everyone', label: 'Everyone’s', to: '/collections' },
  { key: 'mine', label: 'Yours', to: '/collections?show=mine' },
]

export function CollectionsPage() {
  const [params] = useSearchParams()
  const show = params.get('show') === 'mine' ? 'mine' : 'everyone'
  const { data, isPending } = useSession()
  const me = data?.user
  const navigate = useNavigate()
  const [adding, setAdding] = useState(false)
  return (
    <div className="mx-auto max-w-5xl px-5 py-8 sm:px-8 lg:py-12">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 className="font-display text-display-md text-ink">Collections</h1>
          <p className="mt-2 max-w-xl text-lg text-ink-muted">
            Places, guides and posts that belong together, in lists to share. Your{' '}
            <Link to="/bucket-list" className="text-forest underline underline-offset-4">
              bucket list
            </Link>{' '}
            stays private.
          </p>
        </div>
        {me && (
          <Button onClick={() => setAdding(true)}>
            <Plus aria-hidden /> New collection
          </Button>
        )}
      </div>
      <ListDialog open={adding} onOpenChange={setAdding} onSaved={(id) => navigate(`/collections/${id}`)} />
      <div className="mt-6">
        <LinkTabs label="Collections" tabs={tabs} current={show} />
      </div>
      <div className="mt-6">
        {show === 'everyone' ? (
          <ListCards key="all" path="/collections" label="Collections" empty={<EmptyState icon={<Library className="size-6 text-forest" aria-hidden />} title="No shared collections yet">Three places with a reason to go are a good start.</EmptyState>} />
        ) : !me && !isPending ? (
          <JoinNotice need="guest" to="make collections" />
        ) : (
          <ListCards key="mine" path={`/people/${me?.id}/collections`} enabled={!!me} label="Your collections" empty={<EmptyState title="You have no collections yet">Make one here, or share a collection from your bucket list.</EmptyState>} />
        )}
      </div>
    </div>
  )
}
