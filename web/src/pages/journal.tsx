import { useState } from 'react'
import { queryOptions, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate, useSearch } from '@tanstack/react-router'
import { Trash2 } from 'lucide-react'
import { api, unwrap, type Schemas } from '../api/client'
import { GlossaryTip, PageHeader } from '../components/help'
import { useClosedPeriod } from '../components/override'
import { EffectPreview } from '../components/preview'
import { TagName, TagSelect } from '../components/tags'
import { Button, Dialog, EmptyState, ErrorNote, Field, Loading } from '../components/ui'
import { formatDate, formatMoney, parseAmount, toCents, today } from '../format'
import { pageHelp } from '../help/pages'
import { accountsQuery } from '../queries'

type Entry = Schemas['JournalInfo']
const PAGE = 50

export function Journal() {
  const search = useSearch({ from: '/journal' })
  const navigate = useNavigate()
  const [skip, setSkip] = useState(0)
  const [editing, setEditing] = useState<Entry | null>(null)
  const [voiding, setVoiding] = useState<Entry | null>(null)
  const entries = useQuery({ queryKey: ['journal', skip], queryFn: () => unwrap(api.GET('/api/journal', { params: { query: { take: PAGE, skip } } })) })
  const newEntry = () => void navigate({ to: '/journal', search: { new: true } })
  const close = () => { setEditing(null); void navigate({ to: '/journal', search: {} }) }

  return (
    <>
      <PageHeader title="Journal entries" term="Journal entry" plain="Record money moving directly between accounts." help={pageHelp.journal}
        actions={<><Link to="/accountant"><Button>From your accountant's file</Button></Link><Button variant="primary" onClick={newEntry}>New entry</Button></>} />
      <ErrorNote error={entries.error} />
      {entries.isPending && <Loading />}
      {entries.data?.length === 0 && skip === 0 && (
        <EmptyState title="No journal entries yet" action={<Button variant="primary" onClick={newEntry}>Record your first entry</Button>}>
          Entries you record here show up in your trial balance.  A common first one is money you put into the business: debit Checking, credit Additional Paid-In Capital.
        </EmptyState>
      )}
      {entries.data?.map((entry) => (
        <article key={entry.id} className={`card ${entry.isVoid ? 'opacity-60' : ''}`}>
          <div className="mb-2 flex flex-wrap items-center gap-3">
            <h2 className="font-semibold">{formatDate(entry.date)}{entry.number && ` · #${entry.number}`}</h2>
            {entry.isAdjusting && <span className="rounded bg-sky-100 px-2 text-xs font-semibold text-sky-900 dark:bg-sky-950 dark:text-sky-200">ADJUSTING</span>}
            {entry.isVoid && <span className="rounded bg-slate-200 px-2 text-xs font-semibold dark:bg-slate-700">VOID</span>}
            <span className="text-sm text-slate-500 dark:text-slate-400">{entry.memo}</span>
            <span className="ml-auto tabular-nums">{formatMoney(entry.total)}</span>
            {!entry.isVoid && <>
              <Button variant="ghost" onClick={() => setEditing(entry)}>Edit</Button>
              <Button variant="ghost" onClick={() => setVoiding(entry)}>Void</Button>
            </>}
          </div>
          <table className={`w-full text-sm ${entry.isVoid ? 'line-through' : ''}`}>
            <thead className="sr-only"><tr><th>Account</th><th>Debit</th><th>Credit</th></tr></thead>
            <tbody>{entry.lines.map((l, i) => (
              <tr key={i}>
                <td>{l.accountName}{l.memo && <span className="text-slate-500 dark:text-slate-400"> · {l.memo}</span>} <TagName name={l.tagName} /></td>
                <td className="w-32 text-right tabular-nums">{l.debit ? formatMoney(l.debit) : ''}</td>
                <td className="w-32 text-right tabular-nums">{l.credit ? formatMoney(l.credit) : ''}</td>
              </tr>
            ))}</tbody>
          </table>
        </article>
      ))}
      {(skip > 0 || entries.data?.length === PAGE) && (
        <div className="flex justify-between">
          <Button disabled={skip === 0} onClick={() => setSkip(skip - PAGE)}>Newer</Button>
          <Button disabled={(entries.data?.length ?? 0) < PAGE} onClick={() => setSkip(skip + PAGE)}>Older</Button>
        </div>
      )}
      {(search.new || editing) && <EntryForm key={editing?.id ?? 'new'} entry={editing} onClose={close} />}
      {voiding && <VoidDialog entry={voiding} onClose={() => setVoiding(null)} />}
    </>
  )
}

interface Line { key: number; accountId: number; debit: string; credit: string; memo: string; tagId: number; /** The side a template expects an amount on. */ waiting?: 'debit' | 'credit' }
let lineKey = 0
const blank = (): Line => ({ key: ++lineKey, accountId: 0, debit: '', credit: '', memo: '', tagId: 0 })
const amountText = (n: number) => (n ? n.toFixed(2) : '')

const templatesQuery = queryOptions({ queryKey: ['templates'], queryFn: () => unwrap(api.GET('/api/journal-templates')) })

function EntryForm({ entry, onClose }: { entry: Entry | null; onClose: () => void }) {
  const client = useQueryClient()
  const search = useSearch({ from: '/journal' })
  const accounts = useQuery(accountsQuery)
  const [date, setDate] = useState(entry?.date ?? today())
  const [number, setNumber] = useState(entry?.number ?? '')
  const [memo, setMemo] = useState(entry?.memo ?? '')
  const [lines, setLines] = useState<Line[]>(() => entry
    ? entry.lines.map((l) => ({ key: ++lineKey, accountId: l.accountId, debit: amountText(l.debit), credit: amountText(l.credit), memo: l.memo, tagId: l.tagId ?? 0 }))
    : [blank(), blank()])
  const [isAdjusting, setAdjusting] = useState(entry?.isAdjusting ?? search.adjusting === true)
  const closed = useClosedPeriod()
  const templates = useQuery({ ...templatesQuery, enabled: !entry })
  const [templateId, setTemplateId] = useState(0)
  const [naming, setNaming] = useState(false)

  // Only income and costs are split by tag.
  const hasTag = (l: Line) => ['Income', 'OtherIncome', 'CostOfServices', 'Expense', 'OtherExpense'].includes(accounts.data?.find((a) => a.id === l.accountId)?.type ?? '')
  // Untouched rows are ignored.
  const used = lines.filter((l) => l.accountId || l.debit.trim() || l.credit.trim() || l.memo.trim())
  const parsed = used.map((l) => ({ accountId: l.accountId, debit: parseAmount(l.debit), credit: parseAmount(l.credit), memo: l.memo, tagId: hasTag(l) ? l.tagId || null : null }))
  const badAmount = parsed.some((l) => Number.isNaN(l.debit) || Number.isNaN(l.credit))
  const total = (side: 'debit' | 'credit') => parsed.reduce((sum, l) => sum + (toCents(l[side]) || 0), 0)
  const difference = total('debit') - total('credit')

  const body = (overrideReason: string | null): Schemas['JournalInput'] => ({ date, number, memo, lines: parsed, version: entry?.version ?? 0, overrideReason, isAdjusting })
  const checkAmounts = () => { if (badAmount) throw new Error("One of the amounts isn't a number.  Use digits with up to two decimal places, such as 1250.00.") }

  const preview = useMutation({ mutationFn: async () => { checkAmounts(); return unwrap(api.POST('/api/journal/preview', { body: body(null) })) } })
  const save = useMutation({
    mutationFn: async () => {
      checkAmounts()
      await closed.run(
        (reason) => entry
          ? unwrap(api.PUT('/api/journal/{id}', { params: { path: { id: entry.id } }, body: body(reason) }))
          : unwrap(api.POST('/api/journal', { body: body(reason) })),
        () => { void client.invalidateQueries(); onClose() },
      )
    },
  })

  const template = templates.data?.find((t) => t.id === templateId)
  const applyTemplate = (id: number) => {
    setTemplateId(id)
    const t = templates.data?.find((x) => x.id === id)
    if (!t) return
    preview.reset(); save.reset()
    if (!memo.trim()) setMemo(t.memo)
    setLines(t.lines.map((l) => ({ ...blank(), accountId: l.accountId, memo: l.memo, waiting: l.amount ? undefined : l.isCredit ? 'credit' : 'debit', [l.isCredit ? 'credit' : 'debit']: amountText(l.amount) })))
  }
  const remove = useMutation({ mutationFn: (id: number) => unwrap(api.DELETE('/api/journal-templates/{id}', { params: { path: { id } } })), onSuccess: (list) => { client.setQueryData(templatesQuery.queryKey, list); setTemplateId(0) } })

  // Any edit makes an earlier preview out of date.
  const change = <T,>(set: (value: T) => void) => (value: T) => { set(value); preview.reset(); save.reset() }
  const updateLine = (key: number, patch: Partial<Line>) => change(setLines)(lines.map((l) => (l.key === key ? { ...l, ...patch } : l)))
  const choices = (current: number) => (accounts.data ?? []).filter((a) => (a.isActive && a.type !== 'AccountsReceivable') || a.id === current)

  return (
    <Dialog title={entry ? 'Edit journal entry' : 'New journal entry'} wide onClose={onClose}>
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        {!!templates.data?.length && (
          <div className="flex flex-wrap items-end gap-2">
            <Field label="Start from a template">{(id) => <select id={id} className="input" value={templateId} onChange={(e) => applyTemplate(Number(e.target.value))}><option value={0}>None</option>{templates.data.map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}</select>}</Field>
            {template && <Button variant="ghost" disabled={remove.isPending} onClick={() => remove.mutate(template.id)}>Delete this template</Button>}
          </div>
        )}
        {template && lines.some((l) => l.waiting && !l[l.waiting].trim()) && <p className="text-sm text-slate-600 dark:text-slate-400">Fill in the amounts marked "Amount".  Remove any line you don't need.</p>}
        <div className="grid gap-3 sm:grid-cols-[10rem_8rem_1fr]">
          <Field label="Date">{(id) => <input id={id} className="input" type="date" required value={date} onChange={(e) => change(setDate)(e.target.value)} />}</Field>
          <Field label="Number">{(id) => <input id={id} className="input" value={number} onChange={(e) => change(setNumber)(e.target.value)} />}</Field>
          <Field label="What is this for?">{(id) => <input id={id} className="input" value={memo} onChange={(e) => change(setMemo)(e.target.value)} />}</Field>
        </div>
        <div className="space-y-2">
          <div className="hidden grid-cols-[1fr_7rem_7rem_1fr_2.5rem] gap-2 text-xs font-semibold uppercase sm:grid">
            <span>Account</span><span>Debit <GlossaryTip term="Debit and credit" /></span><span>Credit</span><span>Note</span><span />
          </div>
          {lines.map((l, i) => (
            <div key={l.key} className="grid gap-2 sm:grid-cols-[1fr_7rem_7rem_1fr_2.5rem]">
              <select className="input" aria-label={`Account, line ${i + 1}`} value={l.accountId} onChange={(e) => updateLine(l.key, { accountId: Number(e.target.value) })}>
                <option value={0}>Choose an account</option>
                {choices(l.accountId).map((a) => <option key={a.id} value={a.id}>{a.number} {a.name}</option>)}
              </select>
              <input className="input text-right" inputMode="decimal" aria-label={`Debit, line ${i + 1}`} placeholder={l.waiting === 'debit' ? 'Amount' : l.waiting ? '' : 'Debit'} value={l.debit} onChange={(e) => updateLine(l.key, { debit: e.target.value })} />
              <input className="input text-right" inputMode="decimal" aria-label={`Credit, line ${i + 1}`} placeholder={l.waiting === 'credit' ? 'Amount' : l.waiting ? '' : 'Credit'} value={l.credit} onChange={(e) => updateLine(l.key, { credit: e.target.value })} />
              <input className="input" aria-label={`Note, line ${i + 1}`} placeholder="Note" value={l.memo} onChange={(e) => updateLine(l.key, { memo: e.target.value })} />
              <Button variant="ghost" aria-label={`Remove line ${i + 1}`} disabled={lines.length <= 2} onClick={() => change(setLines)(lines.filter((x) => x.key !== l.key))}><Trash2 size={15} /></Button>
              {hasTag(l) && <TagSelect className="block text-xs font-medium sm:col-start-1" label={`Tag, line ${i + 1} (optional)`} value={l.tagId} onChange={(tagId) => updateLine(l.key, { tagId })} />}
            </div>
          ))}
          <Button onClick={() => setLines([...lines, blank()])}>Add line</Button>
        </div>
        <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={isAdjusting} onChange={(e) => setAdjusting(e.target.checked)} /> This is a year-end adjustment from my accountant <GlossaryTip term="Adjusting entry" /></label>
        <p className={`text-sm font-medium tabular-nums ${difference || badAmount ? 'text-amber-700 dark:text-amber-400' : 'text-emerald-700 dark:text-emerald-400'}`} aria-live="polite">
          Debits {formatMoney(total('debit') / 100)} · Credits {formatMoney(total('credit') / 100)}
          {badAmount ? " · An amount isn't a number" : difference ? ` · Out of balance by ${formatMoney(Math.abs(difference) / 100)}` : ' · Balanced'}
        </p>
        {preview.data && <EffectPreview lines={preview.data} />}
        <ErrorNote error={preview.error ?? save.error ?? remove.error ?? templates.error} />
        <div className="flex flex-wrap justify-end gap-2">
          <Button onClick={() => preview.mutate()} disabled={preview.isPending}>What will this do?</Button>
          <Button variant="ghost" className="mr-auto" onClick={() => setNaming(true)}>Save as a template</Button>
          <Button onClick={onClose}>Cancel</Button>
          <Button type="submit" variant="primary" disabled={save.isPending}>Save</Button>
        </div>
      </form>
      {closed.dialog}
      {naming && <TemplateDialog name={template?.name ?? memo} memo={memo} lines={used.map((l, i) => ({ accountId: l.accountId, memo: l.memo, isCredit: parsed[i].credit > 0 || (!parsed[i].debit && l.waiting === 'credit'), amount: parsed[i].credit || parsed[i].debit }))} onClose={() => setNaming(false)} />}
    </Dialog>
  )
}

function TemplateDialog({ name: start, memo, lines, onClose }: { name: string; memo: string; lines: Schemas['TemplateLine'][]; onClose: () => void }) {
  const client = useQueryClient()
  const [name, setName] = useState(start)
  const [keep, setKeep] = useState(true)
  const replaces = client.getQueryData(templatesQuery.queryKey)?.some((t) => t.name.toLowerCase() === name.trim().toLowerCase())
  const save = useMutation({
    mutationFn: () => {
      if (lines.some((l) => Number.isNaN(l.amount))) throw new Error("One of the amounts isn't a number.")
      return unwrap(api.POST('/api/journal-templates', { body: { name, memo, lines: keep ? lines : lines.map((l) => ({ ...l, amount: 0 })) } }))
    },
    onSuccess: (list) => { client.setQueryData(templatesQuery.queryKey, list); onClose() },
  })
  return (
    <Dialog title="Save as a template" onClose={onClose}>
      <form className="space-y-4 text-sm" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <p>Next time, choose it at the top of a new entry.  Saving a template doesn't record anything in your books.</p>
        <Field label="Template name">{(id) => <input id={id} className="input" value={name} onChange={(e) => { save.reset(); setName(e.target.value) }} />}</Field>
        <label className="flex items-center gap-2"><input type="checkbox" checked={keep} onChange={(e) => setKeep(e.target.checked)} /> Keep the amounts, because they're usually the same</label>
        {replaces && <p>This replaces the template that already has this name.</p>}
        <ErrorNote error={save.error} />
        <div className="flex justify-end gap-2"><Button onClick={onClose}>Cancel</Button><Button type="submit" variant="primary" disabled={save.isPending}>{replaces ? 'Replace template' : 'Save template'}</Button></div>
      </form>
    </Dialog>
  )
}

function VoidDialog({ entry, onClose }: { entry: Entry; onClose: () => void }) {
  const client = useQueryClient()
  const closed = useClosedPeriod()
  const voidIt = useMutation({
    mutationFn: () => closed.run(
      (overrideReason) => unwrap(api.POST('/api/journal/{id}/void', { params: { path: { id: entry.id } }, body: { version: entry.version, overrideReason } })),
      () => { void client.invalidateQueries(); onClose() },
    ),
  })
  return (
    <Dialog title="Void this entry?" onClose={onClose}>
      <div className="space-y-4 text-sm">
        <p>The {formatMoney(entry.total)} entry dated {formatDate(entry.date)} will stop counting in every balance and report.  It stays on file, marked VOID, and can't be brought back.  To correct a mistake instead, use Edit.</p>
        <ErrorNote error={voidIt.error} />
        <div className="flex justify-end gap-2">
          <Button onClick={onClose}>Keep it</Button>
          <Button variant="danger" disabled={voidIt.isPending} onClick={() => voidIt.mutate()}>Void entry</Button>
        </div>
      </div>
      {closed.dialog}
    </Dialog>
  )
}
