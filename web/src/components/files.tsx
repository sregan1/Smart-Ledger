import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Paperclip } from 'lucide-react'
import { api, sendFile, unwrap } from '../api/client'
import { filesQuery } from '../spending'
import { Button, ErrorNote } from './ui'

/** Receipts and other files kept with a transaction. */
export function Files({ id, locked }: { id: number; locked?: boolean }) {
  const client = useQueryClient()
  const files = useQuery(filesQuery(id))
  const refresh = () => { void client.invalidateQueries(filesQuery(id)); void client.invalidateQueries({ queryKey: ['expenses'] }) }
  const add = useMutation({
    mutationFn: async (chosen: File[]) => { for (const f of chosen) await sendFile('POST', `/api/transactions/${id}/files?name=${encodeURIComponent(f.name)}`, f) },
    onSettled: refresh,
  })
  const remove = useMutation({ mutationFn: (file: number) => unwrap(api.DELETE('/api/files/{id}', { params: { path: { id: file } } })), onSuccess: refresh })
  return (
    <section className="card space-y-3 text-sm">
      <h2 className="font-semibold">Receipts</h2>
      {files.data?.length === 0 && <p className="text-slate-600 dark:text-slate-400">Nothing attached.  Keep a receipt here in case you're ever asked for it.</p>}
      <ul className="space-y-2">{files.data?.map((f) => (
        <li key={f.id} className="flex flex-wrap items-center gap-3">
          {f.contentType.startsWith('image/') ? <img src={`/api/files/${f.id}`} alt="" className="h-14 w-14 rounded border border-slate-200 object-cover dark:border-slate-700" /> : <Paperclip size={18} />}
          <a className="underline underline-offset-2" href={`/api/files/${f.id}`} download={f.name}>{f.name}</a>
          <Button variant="ghost" className="ml-auto" aria-label={`Remove ${f.name}`} disabled={remove.isPending} onClick={() => { if (window.confirm(`Remove ${f.name}?  This can't be undone.`)) remove.mutate(f.id) }}>Remove</Button>
        </li>
      ))}</ul>
      <ErrorNote error={files.error ?? add.error ?? remove.error} />
      {!locked && <label className="inline-block text-sm font-medium">Add a PDF or photo
        <input type="file" multiple accept="application/pdf,image/png,image/jpeg" disabled={add.isPending} className="mt-1 block text-sm font-normal" onChange={(e) => { const chosen = [...(e.target.files ?? [])]; e.target.value = ''; if (chosen.length) add.mutate(chosen) }} />
      </label>}
    </section>
  )
}
