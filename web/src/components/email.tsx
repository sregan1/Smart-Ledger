import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { api, unwrap, type Schemas } from '../api/client'
import { formatDateTime } from '../format'
import { emailsQuery, saleKinds, type SaleKind } from '../sales'
import { Button, Dialog, ErrorNote, Field, Loading } from './ui'

const path = (id: number) => ({ params: { path: { id } } })

/** Shows the message before it goes, so nothing is ever sent unseen. */
export function EmailDialog({ kind, id, onClose, onSent }: { kind: SaleKind; id: number; onClose: () => void; onSent: (to: string) => void }) {
  const draft = useQuery({
    queryKey: ['email-draft', kind, id], gcTime: 0, staleTime: Infinity,
    queryFn: () => unwrap(kind === 'Invoice' ? api.GET('/api/invoices/{id}/email', path(id)) : api.GET('/api/credit-memos/{id}/email', path(id))),
  })
  return (
    <Dialog title={`Email ${saleKinds[kind].name}`} wide onClose={onClose}>
      <ErrorNote error={draft.error} />
      {draft.isPending && <Loading />}
      {draft.data && (draft.data.ready
        ? <Compose kind={kind} id={id} draft={draft.data} onClose={onClose} onSent={onSent} />
        : <div className="space-y-4 text-sm">
            <p>Tell Smart Ledger how to send email first.  It takes a few minutes, and you only do it once.</p>
            <p>Until then, you can download the PDF and send it yourself.</p>
            <div className="flex justify-end gap-2"><Button onClick={onClose}>Not now</Button><Link to="/settings/email"><Button variant="primary">Set up email</Button></Link></div>
          </div>)}
    </Dialog>
  )
}

function Compose({ kind, id, draft, onClose, onSent }: { kind: SaleKind; id: number; draft: Schemas['EmailDraft']; onClose: () => void; onSent: (to: string) => void }) {
  const client = useQueryClient()
  const [form, setForm] = useState({ to: draft.to, cc: '', subject: draft.subject, body: draft.body })
  const send = useMutation({
    mutationFn: () => unwrap(kind === 'Invoice' ? api.POST('/api/invoices/{id}/email', { ...path(id), body: form }) : api.POST('/api/credit-memos/{id}/email', { ...path(id), body: form })),
    onSuccess: () => onSent(form.to),
    // A failed try is recorded too, so refresh either way.
    onSettled: () => client.invalidateQueries({ predicate: (q) => q.queryKey[0] !== 'email-draft' }),
  })
  const text = (key: 'to' | 'cc' | 'subject', label: string, hint?: string) => (
    <Field label={label} hint={hint}>{(fieldId) => <input id={fieldId} className="input" required={key !== 'cc'} value={form[key]} onChange={(e) => setForm({ ...form, [key]: e.target.value })} />}</Field>
  )
  return (
    <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); send.mutate() }}>
      <p className="text-sm text-slate-600 dark:text-slate-400">From {draft.from}</p>
      <div className="grid gap-3 sm:grid-cols-2">{text('to', 'To', 'Separate several addresses with commas.')}{text('cc', 'Cc (optional)')}</div>
      {text('subject', 'Subject')}
      <Field label="Message">{(fieldId) => <textarea id={fieldId} className="input" rows={9} required value={form.body} onChange={(e) => setForm({ ...form, body: e.target.value })} />}</Field>
      <p className="text-sm">Attached: <b>{draft.attachmentName}</b></p>
      <ErrorNote error={send.error} />
      <div className="flex justify-end gap-2"><Button onClick={onClose}>Cancel</Button><Button type="submit" variant="primary" disabled={send.isPending}>{send.isPending ? 'Sending…' : 'Send'}</Button></div>
    </form>
  )
}

const outcome: Record<Schemas['EmailStatus'], string> = { Sending: 'Sending', Sent: 'Sent', Failed: 'Not sent', Unclear: 'May not have been sent' }

export function EmailHistory({ kind, id }: { kind: SaleKind; id: number }) {
  const emails = useQuery(emailsQuery(kind, id))
  if (!emails.data?.length) return <ErrorNote error={emails.error} />
  return (
    <section className="card">
      <h2 className="mb-2 font-semibold">Emails</h2>
      <ul className="divide-y divide-slate-100 text-sm dark:divide-slate-800">
        {emails.data.map((e) => (
          <li key={e.id} className="py-1">
            <details>
              <summary className="cursor-pointer">{formatDateTime(e.at)}: {outcome[e.status]} to {e.to}{e.cc && `, ${e.cc}`}
                {e.outdated && e.status === 'Sent' && <span className="ml-2 text-amber-700 dark:text-amber-400">Changed since then</span>}</summary>
              <div className="space-y-2 py-2 pl-5">
                {e.error && <p className="text-red-700 dark:text-red-300">{e.error}</p>}
                <p className="font-medium">{e.subject}</p><p className="whitespace-pre-line">{e.body}</p>
              </div>
            </details>
          </li>
        ))}
      </ul>
    </section>
  )
}
