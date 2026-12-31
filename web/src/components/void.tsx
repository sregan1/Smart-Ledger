import type { ReactNode } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useClosedPeriod } from './override'
import { Button, Dialog, ErrorNote } from './ui'

/** Asks before voiding, and explains what will happen. */
export function VoidDialog({ what, run, children, onClose, fix = 'To fix a mistake instead, use Edit.' }: { what: string; fix?: string; run: (reason: string | null) => Promise<unknown>; children?: ReactNode; onClose: () => void }) {
  const client = useQueryClient()
  const closed = useClosedPeriod()
  const go = useMutation({ mutationFn: () => closed.run(run, () => { void client.invalidateQueries(); onClose() }) })
  return (
    <Dialog title={`Void this ${what}?`} onClose={onClose}>
      <div className="space-y-4 text-sm">
        <p>It will stop counting in every balance and report.  It stays on file, marked Void, and can't be brought back.  {fix}</p>
        {children}
        <ErrorNote error={go.error} />
        <div className="flex justify-end gap-2"><Button onClick={onClose}>Keep it</Button><Button variant="danger" disabled={go.isPending} onClick={() => go.mutate()}>Void {what}</Button></div>
      </div>
      {closed.dialog}
    </Dialog>
  )
}
