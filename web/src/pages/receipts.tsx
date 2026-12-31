import { useState } from 'react'
import { queryOptions, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { FileText, Upload } from 'lucide-react'
import { api, sendFile, unwrap, type Schemas } from '../api/client'
import { PageHeader, Tip } from '../components/help'
import { Button, Dialog, ErrorNote, Loading, SuccessNote } from '../components/ui'
import { formatDate, formatMoney, parseNumber, today } from '../format'
import { pageHelp } from '../help/pages'
import { companyQuery } from '../queries'
import { presets } from '../reports'
import { expensesQuery } from '../spending'

type Info = Schemas['ReceiptInfo']
type Match = Schemas['ReceiptMatch']
export const receiptsQuery = queryOptions({ queryKey: ['receipts'], queryFn: () => unwrap(api.GET('/api/receipts')) })
const muted = 'text-slate-600 dark:text-slate-400'

export function Receipts() {
  const client = useQueryClient()
  const receipts = useQuery(receiptsQuery)
  const [over, setOver] = useState(false)
  const [added, setAdded] = useState<{ good: number; done: number; of: number; problems: string[] } | null>(null)
  const refresh = () => client.invalidateQueries({ predicate: (q) => ['receipts', 'missing-receipts', 'expenses', 'files', 'overview', 'month-end'].includes(String(q.queryKey[0])) })
  const add = useMutation({
    mutationFn: async (files: File[]) => {
      const problems: string[] = []
      let good = 0
      for (const [i, f] of files.entries()) {
        setAdded({ good, done: i, of: files.length, problems: [...problems] })
        // One bad file shouldn't stop the rest.
        try { await sendFile('POST', `/api/receipts?name=${encodeURIComponent(f.name)}`, f); good++; void client.invalidateQueries({ queryKey: receiptsQuery.queryKey }) } catch (e) { problems.push(`${f.name}: ${e instanceof Error ? e.message : 'It couldn\'t be added.'}`) }
      }
      setAdded({ good, done: files.length, of: files.length, problems })
    },
    onSettled: refresh,
  })
  const attach = useMutation({ mutationFn: ({ id, expenseId }: { id: number; expenseId: number }) => unwrap(api.POST('/api/receipts/{id}/attach', { params: { path: { id } }, body: { expenseId } })), onSettled: refresh })
  const attachAll = useMutation({ mutationFn: async (list: { id: number; expenseId: number }[]) => { for (const x of list) await unwrap(api.POST('/api/receipts/{id}/attach', { params: { path: { id: x.id } }, body: { expenseId: x.expenseId } })) }, onSettled: refresh })
  const remove = useMutation({ mutationFn: (id: number) => unwrap(api.DELETE('/api/receipts/{id}', { params: { path: { id } } })), onSettled: refresh })
  const likely = (receipts.data ?? []).flatMap((r) => { const m = r.matches.find((x) => x.isLikely); return m ? [{ id: r.id, expenseId: m.expenseId }] : [] })
  // Two receipts for the same charge need a person to choose.
  const sure = likely.filter((l) => likely.filter((x) => x.expenseId === l.expenseId).length === 1)
  return (
    <>
      <PageHeader title="Receipts" plain="Drop them in, and put each one with its charge." help={pageHelp.receipts} />
      <label onDragOver={(e) => { e.preventDefault(); setOver(true) }} onDragLeave={() => setOver(false)} onDrop={(e) => { e.preventDefault(); setOver(false); const files = [...e.dataTransfer.files]; if (files.length && !add.isPending) add.mutate(files) }}
        className={`card flex cursor-pointer flex-col items-center gap-2 border-2 border-dashed py-8 text-center text-sm focus-within:border-emerald-600 ${over ? 'border-emerald-600 bg-emerald-50 dark:bg-emerald-950/40' : ''}`}>
        <Upload size={24} className="text-slate-500" />
        <span className="font-medium">Drop PDFs or photos here, or choose files</span><span className={muted}>PDF, JPEG, or PNG, up to 10 MB each</span>
        <input type="file" multiple accept="application/pdf,image/png,image/jpeg" className="sr-only" disabled={add.isPending} onChange={(e) => { const files = [...(e.target.files ?? [])]; e.target.value = ''; if (files.length) add.mutate(files) }} />
      </label>
      {add.isPending && added && <p role="status" className="text-sm">Reading {added.done + 1} of {added.of}…</p>}
      {!add.isPending && added && added.good > 0 && <SuccessNote>{added.good === 1 ? 'One receipt was added.' : `${added.good} receipts were added.`}</SuccessNote>}
      {added?.problems.map((p) => <ErrorNote key={p} error={new Error(p)} />)}
      <ErrorNote error={receipts.error ?? attach.error ?? attachAll.error ?? remove.error} />
      {receipts.isPending ? <Loading /> : receipts.data && receipts.data.length > 0 && (
        <section className="space-y-3">
          <div className="flex flex-wrap items-center justify-between gap-2"><h2 className="font-semibold">Waiting for a charge ({receipts.data.length})</h2>
            {sure.length > 1 && <Button variant="primary" disabled={attachAll.isPending} onClick={() => attachAll.mutate(sure)}>Attach all {sure.length} suggestions</Button>}</div>
          <ul className="space-y-3">{receipts.data.map((r) => <Waiting key={r.id} receipt={r} busy={attach.isPending || attachAll.isPending} onAttach={(expenseId) => attach.mutate({ id: r.id, expenseId })} onRemove={() => { if (window.confirm(`Delete ${r.name}?  This can't be undone.`)) remove.mutate(r.id) }} />)}</ul>
        </section>
      )}
      <Missing onChange={refresh} />
    </>
  )
}

const describe = (m: Match) => `${m.name || 'No vendor'}, ${formatMoney(m.isRefund ? -m.amount : m.amount)}, ${formatDate(m.date)}, ${m.accountName}`

function Waiting({ receipt: r, busy, onAttach, onRemove }: { receipt: Info; busy: boolean; onAttach: (expenseId: number) => void; onRemove: () => void }) {
  const [choosing, setChoosing] = useState(false)
  const file = `/api/receipts/${r.id}/file`
  const best = r.matches.find((m) => m.isLikely)
  const others = r.matches.filter((m) => m !== best)
  return (
    <li className="card flex flex-wrap gap-4 p-4 text-sm">
      <a href={file} target="_blank" rel="noreferrer" aria-label={`Open ${r.name}`} className="shrink-0">{r.contentType.startsWith('image/') ? <img src={file} alt="" className="h-24 w-20 rounded border border-slate-200 object-cover dark:border-slate-700" /> : <span className="flex h-24 w-20 items-center justify-center rounded border border-slate-200 text-slate-500 dark:border-slate-700"><FileText size={30} /></span>}</a>
      <div className="min-w-0 flex-1 space-y-2">
        <p><span className="font-medium break-all">{r.name}</span><span className={`block ${muted}`}>{!r.wasRead ? 'The words couldn\'t be read, so choose its charge yourself.' : r.total === null ? 'No amount was found on it.' : `Looks like ${formatMoney(r.total)}${r.date ? ` on ${formatDate(r.date)}` : ', with no clear date'}`}</span></p>
        {best && <p className="rounded-md bg-emerald-50 px-3 py-2 dark:bg-emerald-950/40"><b>Suggested:</b> {describe(best)}</p>}
        {!best && others.length > 0 && <div><p>{others.length === 1 ? 'One charge has the same amount, but not enough else matches to be sure:' : 'These have the same amount.  Which one is it?'}</p>
          <ul className="mt-1 space-y-1">{others.map((m) => <li key={m.expenseId} className="flex flex-wrap items-center gap-2"><span>{describe(m)}{m.hasReceipt && ' (has a receipt)'}</span><Button disabled={busy} aria-label={`Attach to ${describe(m)}`} onClick={() => onAttach(m.expenseId)}>This one</Button></li>)}</ul></div>}
        {r.wasRead && r.matches.length === 0 && r.total !== null && <p className={muted}>No charge has that amount yet.  It's checked again as you add more.  If you left a tip, choose the charge yourself.</p>}
        <div className="flex flex-wrap gap-2">
          {best && <Button variant="primary" disabled={busy} onClick={() => onAttach(best.expenseId)}>Attach</Button>}
          <Button onClick={() => setChoosing(true)}>Choose a charge</Button>
          <a href={`/expenses/new?receipt=${r.id}`}><Button>New expense from this</Button></a>
          <Button variant="ghost" onClick={onRemove}>Delete</Button>
        </div>
      </div>
      {choosing && <Choose receipt={r} onClose={() => setChoosing(false)} onPick={(id) => { setChoosing(false); onAttach(id) }} />}
    </li>
  )
}

function Choose({ receipt, onClose, onPick }: { receipt: Info; onClose: () => void; onPick: (expenseId: number) => void }) {
  const expenses = useQuery(expensesQuery)
  const [text, setText] = useState('')
  const q = text.trim().toLowerCase()
  const found = (expenses.data ?? []).filter((e) => !e.isVoid && `${e.vendorName} ${e.memo} ${e.category} ${e.accountName} ${e.total.toFixed(2)} ${formatDate(e.date)}`.toLowerCase().includes(q))
  return (
    <Dialog title={`Which charge is ${receipt.name} for?`} onClose={onClose} wide>
      <div className="space-y-3 text-sm">
        <input className="input" type="search" autoFocus aria-label="Find a charge" placeholder="Vendor, amount, or date" value={text} onChange={(e) => setText(e.target.value)} />
        <ErrorNote error={expenses.error} />
        {expenses.data && found.length === 0 && <p className={muted}>Nothing matches.</p>}
        <ul className="max-h-96 divide-y divide-slate-100 overflow-auto dark:divide-slate-800">{found.slice(0, 50).map((e) => (
          <li key={e.id}><button type="button" className="flex w-full gap-3 px-2 py-2 text-left hover:bg-slate-50 dark:hover:bg-slate-800" onClick={() => onPick(e.id)}>
            <span className="w-28 shrink-0">{formatDate(e.date)}</span><span className="min-w-0 flex-1 truncate">{e.vendorName || e.memo || e.category}<span className={muted}>, {e.accountName}{e.files > 0 && ', has a receipt'}</span></span><span className="tabular-nums">{formatMoney(e.isRefund ? -e.total : e.total)}</span></button></li>
        ))}</ul>
        {found.length > 50 && <p className={muted}>Showing the newest 50.  Type more to narrow it down.</p>}
      </div>
    </Dialog>
  )
}

function Missing({ onChange }: { onChange: () => Promise<void> }) {
  const client = useQueryClient()
  const company = useQuery(companyQuery)
  const least = useQuery({ queryKey: ['receipts-least'], queryFn: () => unwrap(api.GET('/api/receipts/least')) })
  const ranges = presets(today(), company.data?.fiscalYearStartMonth ?? 1)
  const [label, setLabel] = useState('This year to date')
  const range = ranges.find((r) => r.label === label)!
  const missing = useQuery({ queryKey: ['missing-receipts', range.from, range.to, least.data?.amount], queryFn: () => unwrap(api.GET('/api/receipts/missing', { params: { query: { from: range.from, to: range.to } } })), enabled: !!company.data && !!least.data })
  const setLeast = useMutation({ mutationFn: (amount: number) => unwrap(api.PUT('/api/receipts/least', { body: { amount } })), onSuccess: async () => { await client.invalidateQueries({ queryKey: ['receipts-least'] }); await onChange() } })
  const skip = useMutation({ mutationFn: (expenseId: number) => unwrap(api.PUT('/api/receipts/needed/{expenseId}', { params: { path: { expenseId } }, body: { needed: false } })), onSuccess: onChange })
  if (!company.data || !least.data) return <ErrorNote error={company.error ?? least.error} />
  return (
    <section className="card space-y-3 text-sm">
      <h2 className="text-base font-semibold">Charges without a receipt <Tip>A bank or card statement shows that you paid.  A receipt shows what you bought.  Ask your accountant which ones you need; many people keep them for $75 and up.</Tip></h2>
      <div className="flex flex-wrap items-end gap-4">
        <label className="space-y-1"><span className="block font-medium">Dates</span><select className="input" value={label} onChange={(e) => setLabel(e.target.value)}>{ranges.map((r) => <option key={r.label}>{r.label}</option>)}</select></label>
        <label className="space-y-1"><span className="block font-medium">Only this much or more</span><input key={least.data.amount} className="input max-w-32 text-right" inputMode="decimal" defaultValue={least.data.amount.toFixed(2)} onBlur={(e) => { const n = parseNumber(e.target.value); if (!Number.isNaN(n) && n !== least.data.amount) setLeast.mutate(n) }} onKeyDown={(e) => { if (e.key === 'Enter') e.currentTarget.blur() }} /></label>
        <Link to="/reports/$kind" params={{ kind: 'MissingReceipts' }} className="py-2 underline underline-offset-2">Print or export</Link>
      </div>
      <ErrorNote error={missing.error ?? setLeast.error ?? skip.error} />
      {missing.data?.length === 0 && <p className="text-emerald-700 dark:text-emerald-400">Nothing's missing.</p>}
      {missing.data && missing.data.length > 0 && <ul className="divide-y divide-slate-100 dark:divide-slate-800">{missing.data.slice(0, 100).map((m) => (
        <li key={m.expenseId} className="flex flex-wrap items-center gap-x-3 gap-y-1 py-2">
          <Link to="/expenses/$id" params={{ id: String(m.expenseId) }} className="w-28 shrink-0 font-medium text-emerald-800 underline underline-offset-2 dark:text-emerald-300">{formatDate(m.date)}</Link>
          <span className="min-w-0 flex-1">{m.name || m.category}<span className={muted}>, {m.accountName}</span></span><span className="tabular-nums">{formatMoney(m.amount)}</span>
          <Button variant="ghost" aria-label={`${m.name || m.category} on ${formatDate(m.date)} doesn't need a receipt`} disabled={skip.isPending} onClick={() => skip.mutate(m.expenseId)}>Doesn't need one</Button>
        </li>
      ))}</ul>}
      {missing.data && missing.data.length > 100 && <p className={muted}>Showing the newest 100 of {missing.data.length}.</p>}
    </section>
  )
}
