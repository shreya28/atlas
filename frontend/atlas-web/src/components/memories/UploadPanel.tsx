import { ImagePlus, LoaderCircle } from 'lucide-react'
import { useId, useRef, useState } from 'react'
import { FormMessage, SelectField } from '@/components/forms/fields'
import { buttonVariants } from '@/components/ui/button-variants'
import { acceptedMedia, useTripChoices, useUploads, type MediaItem, type UploadState } from '@/lib/memories'
import { cn } from '@/lib/utils'

/** A file button that looks like the others. The real input stays in the page, so it works with a keyboard and a screen reader. */
export function ChooseFiles({ label, busy, onFiles, primary = true }: { label: string; busy: boolean; onFiles: (files: File[]) => void; primary?: boolean }) {
  const id = useId()
  const input = useRef<HTMLInputElement>(null)
  return (
    <span className="inline-flex">
      <input
        ref={input}
        id={id}
        type="file"
        multiple
        accept={acceptedMedia}
        disabled={busy}
        className="peer sr-only"
        onChange={(e) => {
          const files = [...(e.target.files ?? [])]
          e.target.value = ''
          if (files.length > 0) onFiles(files)
        }}
      />
      <label
        htmlFor={id}
        className={cn(
          buttonVariants({ variant: primary ? 'primary' : 'secondary' }),
          'cursor-pointer peer-focus-visible:outline-2 peer-focus-visible:outline-offset-2 peer-focus-visible:outline-forest peer-disabled:cursor-default peer-disabled:opacity-50',
        )}
      >
        {busy ? <LoaderCircle className="animate-spin" aria-hidden /> : <ImagePlus aria-hidden />}
        {label}
      </label>
    </span>
  )
}

export function UploadProgress({ state }: { state: UploadState }) {
  return (
    <>
      <p role="status" className={cn('text-sm text-ink-muted', state.total > 0 && 'mt-3')}>
        {state.busy ? `Adding ${Math.min(state.done + 1, state.total)} of ${state.total}…` : state.done > 0 ? `${state.done === 1 ? '1 added' : `${state.done} added`}.` : ''}
      </p>
      {state.problems.length > 0 && (
        <div className="mt-3">
          <FormMessage tone="error">
            <ul className="space-y-1">
              {state.problems.map((p) => (
                <li key={p} className="[overflow-wrap:anywhere]">
                  {p}
                </li>
              ))}
            </ul>
          </FormMessage>
        </div>
      )}
    </>
  )
}

/** Adds photos and videos, with the two choices that matter: which trip, and whether to keep the place. */
export function UploadPanel({ onAdded }: { onAdded?: (items: MediaItem[]) => void }) {
  const trips = useTripChoices()
  const uploads = useUploads()
  const [tripId, setTripId] = useState('')
  const [keepLocation, setKeepLocation] = useState(false)

  return (
    <section aria-label="Add photos and videos" className="rounded-lg border border-line bg-raised p-5">
      <div className="flex flex-wrap items-end gap-4">
        {trips.length > 0 && (
          <SelectField label="Trip" value={tripId} onChange={(e) => setTripId(e.target.value)} className="w-full sm:w-64">
            <option value="">No trip</option>
            {trips.map((t) => (
              <option key={t.id} value={t.id}>
                {t.title}
              </option>
            ))}
          </SelectField>
        )}
        <ChooseFiles
          label="Add photos and videos"
          busy={uploads.busy}
          onFiles={async (files) => {
            const added = await uploads.start(files, { tripId, keepLocation })
            onAdded?.(added)
          }}
        />
      </div>
      <label className="mt-4 flex items-start gap-2.5 text-sm text-ink">
        <input type="checkbox" checked={keepLocation} onChange={(e) => setKeepLocation(e.target.checked)} className="mt-0.5 size-4 accent-forest" />
        <span>
          Keep the place where each photo was taken
          <span className="block text-ink-muted">Only you can see it. Otherwise it’s removed with the other hidden details. Videos never keep it.</span>
        </span>
      </label>
      <p className="mt-3 text-sm text-ink-muted">JPEG, PNG or WebP up to 25 MB, MP4 or MOV up to 100 MB. Photos are saved at up to 2560 pixels, so keep your originals.</p>
      <UploadProgress state={uploads} />
    </section>
  )
}
