import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { api, unwrap, type Schemas } from '../api/client'
import { SendDialog } from '../components/email'
import { PageHeader } from '../components/help'
import { Button, Dialog, EmptyState, ErrorNote, Field, Loading, SuccessNote } from '../components/ui'
import { formatDate, formatDateTime, formatMoney, today } from '../format'
import { pageHelp } from '../help/pages'

type Choice = Schemas['StatementChoice']
type What = { kind: Schemas['StatementKind']; from?: string; to: string }

const firstOfLastMonth = () => { const d = new Date(); d.setMonth(d.getMonth() - 1, 1); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-01` }
const pdfLink = (ids: number[], w: What) => `/api/statements/pdf?${new URLSearchParams({ customers: ids.join(','), ...w })}`
const linkButton = 'inline-flex items-center rounded-md border border-slate-300 bg-white px-3 py-2 text-sm font-medium hover:bg-slate-100 dark:border-slate-700 dark:bg-slate-900 dark:hover:bg-slate-800'
const muted = 'text-slate-600 dark:text-slate-400'
const draftOf = (id: number, query: What) => unwrap(api.GET('/api/statements/{customerId}/email', { params: { path: { customerId: id }, query } }))
const sendTo = (id: number, query: What, body: Schemas['EmailRequest']) => unwrap(api.POST('/api/statements/{customerId}/email', { params: { path: { customerId: id }, query }, body }))

export function Statements() {
  const [kind, setKind] = useState<What['kind']>('Unpaid')
  const [from, setFrom] = useState(firstOfLastMonth)
  const [to, setTo] = useState(today)
  const [off, setOff] = useState<Set<number>>(new Set())
  const [open, setOpen] = useState<Choice | null>(null)
  const [emailing, setEmailing] = useState<Choice | null>(null)
  const [several, setSeveral] = useState(false)
  const [sentTo, setSentTo] = useState('')
  const what: What = kind === 'Activity' ? { kind, from, to } : { kind, to }
  const ready = to !== '' && (kind === 'Unpaid' || from !== '')
  const list = useQuery({ queryKey: ['statements', what], queryFn: () => unwrap(api.GET('/api/statements', { params: { query: what } })), enabled: ready })
  const chosen = (list.data ?? []).filter((c) => !off.has(c.customerId))
  const toggle = (id: number) => { const next = new Set(off); if (!next.delete(id)) next.add(id); setOff(next) }
  return (
    <>
      <PageHeader title="Statements" plain="A summary for a customer of what they owe." help={pageHelp.statements} />
      <section className="card grid gap-4 sm:grid-cols-3">
        <Field label="Show">{(id) => <select id={id} className="input" value={kind} onChange={(e) => setKind(e.target.value as What['kind'])}><option value="Unpaid">What's still unpaid</option><option value="Activity">All activity between two dates</option></select>}</Field>
        {kind === 'Activity' && <Field label="From">{(id) => <input id={id} className="input" type="date" required max={to} value={from} onChange={(e) => setFrom(e.target.value)} />}</Field>}
        <Field label={kind === 'Activity' ? 'To' : 'As of'}>{(id) => <input id={id} className="input" type="date" required value={to} onChange={(e) => setTo(e.target.value)} />}</Field>
      </section>
      <ErrorNote error={list.error} />
      {sentTo && <SuccessNote>Statement sent to {sentTo}.</SuccessNote>}
      {ready && list.isPending ? <Loading /> : list.data?.length === 0 ? <EmptyState title="Nothing to send">{kind === 'Unpaid' ? 'Nobody owes you anything on that date.' : 'Nothing happened between those dates, and nobody owes you anything.'}</EmptyState> : list.data && <>
        <div className="flex flex-wrap items-center gap-2">
          <p className={`mr-auto text-sm ${muted}`}>{chosen.length} of {list.data.length} ticked, {formatMoney(chosen.reduce((n, c) => n + Math.round(c.balance * 100), 0) / 100)} in all</p>
          {chosen.length > 0 && <a className={linkButton} href={pdfLink(chosen.map((c) => c.customerId), what)} download>{chosen.length === 1 ? 'Download PDF' : 'Download as one PDF'}</a>}
          <Button variant="primary" disabled={chosen.length === 0} onClick={() => { setSentTo(''); if (chosen.length === 1) setEmailing(chosen[0]); else setSeveral(true) }}>{chosen.length === 1 ? 'Email' : `Email these ${chosen.length}`}</Button>
        </div>
        <ul className="card divide-y divide-slate-100 p-0 dark:divide-slate-800">{list.data.map((c) => (
          <li key={c.customerId} className="flex flex-wrap items-center gap-x-4 gap-y-1 px-4 py-3">
            <label className="flex min-w-48 grow items-center gap-3"><input type="checkbox" checked={!off.has(c.customerId)} onChange={() => toggle(c.customerId)} />
              <span><span className="font-medium">{c.customerName}</span><span className={`block text-xs ${muted}`}>{c.email || 'No email address yet'}{c.lastSent && `.  Last sent ${formatDateTime(c.lastSent)}`}</span></span></label>
            <span className="text-right tabular-nums"><span className="font-semibold">{formatMoney(c.balance)}</span>{c.overdue > 0 && <span className="block text-xs text-amber-700 dark:text-amber-400">{formatMoney(c.overdue)} past due</span>}</span>
            <Button variant="ghost" aria-label={`Look at ${c.customerName}'s statement`} onClick={() => setOpen(c)}>Look</Button>
          </li>
        ))}</ul>
      </>}
      {open && <Look choice={open} what={what} onClose={() => setOpen(null)} onEmail={() => { setOpen(null); setSentTo(''); setEmailing(open) }} />}
      {emailing && <SendDialog title={`Email ${emailing.customerName}'s statement`} about={['statement', emailing.customerId, what]} onClose={() => setEmailing(null)} onSent={(address) => { setEmailing(null); setSentTo(address) }}
        load={async () => ({ email: await draftOf(emailing.customerId, what) })} send={(body) => sendTo(emailing.customerId, what, body)} />}
      {several && <SendSeveral choices={chosen} what={what} onClose={() => setSeveral(false)} />}
    </>
  )
}

function Look({ choice, what, onClose, onEmail }: { choice: Choice; what: What; onClose: () => void; onEmail: () => void }) {
  const statement = useQuery({ queryKey: ['statements', choice.customerId, what], queryFn: () => unwrap(api.GET('/api/statements/{customerId}', { params: { path: { customerId: choice.customerId }, query: what } })) })
  const s = statement.data
  const activity = what.kind === 'Activity'
  return (
    <Dialog title={choice.customerName} wide onClose={onClose}>
      <ErrorNote error={statement.error} />
      {statement.isPending && <Loading />}
      {s && <div className="space-y-4 text-sm">
        <div className="overflow-x-auto"><table className="w-full" aria-label="Statement">
          <thead className="border-b border-slate-200 text-left dark:border-slate-800"><tr><th className="py-2">Date</th><th>{activity ? 'What happened' : 'Unpaid'}</th><th>Due</th><th className="text-right">{activity ? 'Amount' : 'Original'}</th><th className="text-right">{activity ? 'Balance' : 'Still owed'}</th></tr></thead>
          <tbody>
            {activity && <tr className="border-b border-slate-100 dark:border-slate-800"><td className="py-2">{formatDate(what.from!)}</td><td colSpan={3}>Balance before this</td><td className="text-right tabular-nums">{formatMoney(s.opening)}</td></tr>}
            {s.lines.map((l) => <tr key={l.id} className="border-b border-slate-100 dark:border-slate-800"><td className="py-2 pr-3 whitespace-nowrap">{formatDate(l.date)}</td><td className="pr-3">{l.name}</td><td className="pr-3 whitespace-nowrap">{l.dueDate && formatDate(l.dueDate)}</td><td className="text-right tabular-nums">{formatMoney(l.amount)}</td><td className="pl-3 text-right tabular-nums">{formatMoney(l.balance)}</td></tr>)}
          </tbody>
          <tfoot><tr className="font-semibold"><td className="py-2" colSpan={4}>{s.balance < 0 ? 'Their credit' : 'They owe'}</td><td className="text-right tabular-nums">{formatMoney(Math.abs(s.balance))}</td></tr></tfoot>
        </table></div>
        <div className="flex flex-wrap justify-end gap-2"><Button onClick={onClose}>Close</Button><a className={linkButton} href={pdfLink([choice.customerId], what)} download>Download PDF</a><Button variant="primary" onClick={onEmail}>Email</Button></div>
      </div>}
    </Dialog>
  )
}

/** Sends one email to each, with your usual wording, and says how each one went. */
function SendSeveral({ choices, what, onClose }: { choices: Choice[]; what: What; onClose: () => void }) {
  const client = useQueryClient()
  const [people] = useState(choices)
  const [results, setResults] = useState<Record<number, string>>({})
  const sample = useQuery({ queryKey: ['email-draft', 'statements', what, people[0].customerId], gcTime: 0, staleTime: Infinity, queryFn: () => draftOf(people[0].customerId, what) })
  const able = people.filter((c) => c.email)
  const run = useMutation({
    mutationFn: async () => {
      for (const c of able) {
        // One at a time, and a problem with one doesn't stop the rest.
        let result = 'Sent'
        try { const d = await draftOf(c.customerId, what); await sendTo(c.customerId, what, { to: d.to, cc: '', subject: d.subject, body: d.body }) }
        catch (e) { result = e instanceof Error ? e.message : 'Not sent' }
        setResults((r) => ({ ...r, [c.customerId]: result }))
      }
    },
    onSettled: () => client.invalidateQueries({ predicate: (q) => q.queryKey[0] !== 'email-draft' }),
  })
  const started = run.isPending || run.isSuccess
  return (
    <Dialog title={`Email ${able.length} ${able.length === 1 ? 'statement' : 'statements'}`} wide onClose={onClose}>
      <div className="space-y-4 text-sm">
        <ErrorNote error={sample.error} />
        {sample.data && !sample.data.ready ? <p>Tell Smart Ledger how to send email first.  <Link to="/settings/email" className="font-semibold underline">Set up email</Link></p> : <>
          <ul className="divide-y divide-slate-100 dark:divide-slate-800">{people.map((c) => (
            <li key={c.customerId} className="flex flex-wrap gap-3 py-1.5"><span className="font-medium">{c.customerName}</span><span className={muted}>{c.email || 'No email address, so this one is left out'}</span>
              <span className={`ml-auto ${results[c.customerId] && results[c.customerId] !== 'Sent' ? 'text-red-700 dark:text-red-300' : ''}`} role="status">{results[c.customerId] ?? (started && c.email ? 'Waiting' : '')}</span></li>
          ))}</ul>
          {sample.data && !started && <div className="rounded-md bg-slate-50 p-3 dark:bg-slate-800/50"><p className={`mb-2 text-xs ${muted}`}>Each customer gets their own.  This is {people[0].customerName}'s:</p><p className="font-medium">{sample.data.subject}</p><p className="mt-1 whitespace-pre-line">{sample.data.body}</p></div>}
        </>}
        <div className="flex justify-end gap-2"><Button onClick={onClose} disabled={run.isPending}>{run.isSuccess ? 'Done' : 'Cancel'}</Button>
          {!run.isSuccess && sample.data?.ready && able.length > 0 && <Button variant="primary" disabled={run.isPending} onClick={() => run.mutate()}>{run.isPending ? 'Sending…' : `Send ${able.length}`}</Button>}</div>
      </div>
    </Dialog>
  )
}
