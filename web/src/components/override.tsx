import { useState } from 'react'
import { ApiError } from '../api/client'
import { Button, Dialog, ErrorNote, Field } from './ui'

/**
 * Runs a save.  If it falls in a closed period, asks for a reason and tries again with it.
 */
export function useClosedPeriod() {
  const [pending, setPending] = useState<{ message: string; retry: (reason: string) => Promise<void> } | null>(null)

  async function run(save: (reason: string | null) => Promise<unknown>, done: () => void) {
    try {
      await save(null)
      done()
    } catch (e) {
      if (!(e instanceof ApiError && e.code === 'closed-period')) throw e
      setPending({ message: e.message, retry: async (reason) => { await save(reason); setPending(null); done() } })
    }
  }

  const dialog = pending && <OverrideDialog {...pending} onClose={() => setPending(null)} />
  return { run, dialog }
}

function OverrideDialog({ message, retry, onClose }: { message: string; retry: (reason: string) => Promise<void>; onClose: () => void }) {
  const [reason, setReason] = useState('')
  const [error, setError] = useState<unknown>()
  const [busy, setBusy] = useState(false)
  return (
    <Dialog title="This period is closed" onClose={onClose}>
      <form className="space-y-4" onSubmit={async (e) => {
        e.preventDefault(); setBusy(true); setError(undefined)
        try { await retry(reason) } catch (x) { setError(x) } finally { setBusy(false) }
      }}>
        <p className="text-sm">{message}</p>
        <Field label="Reason for the change" hint="For example: adjustment from our accountant.">
          {(id) => <input id={id} className="input" required autoFocus value={reason} onChange={(e) => setReason(e.target.value)} />}
        </Field>
        <ErrorNote error={error} />
        <div className="flex justify-end gap-2">
          <Button onClick={onClose}>Cancel</Button>
          <Button type="submit" variant="danger" disabled={busy || !reason.trim()}>Change anyway</Button>
        </div>
      </form>
    </Dialog>
  )
}
