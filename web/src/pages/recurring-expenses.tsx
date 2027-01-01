import { useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useBlocker, useNavigate } from '@tanstack/react-router'
import type { ColumnDef } from '@tanstack/react-table'
import { Trash2 } from 'lucide-react'
import { api, unwrap, type Schemas } from '../api/client'
import { bankAccountsQuery } from '../bank'
import { PageHeader } from '../components/help'
import { CategorySelect, tagFor } from '../components/pickers'
import { Pill } from '../components/status'
import { DataTable } from '../components/table'
import { TagSelect } from '../components/tags'
import { Button, EmptyState, ErrorNote, Field, Loading } from '../components/ui'
import { formatDate, formatMoney, parseNumber, toCents, today } from '../format'
import { pageHelp } from '../help/pages'
import { projectsQuery, type Project } from '../projects'
import { accountsQuery } from '../queries'
import { everyText } from '../sales'
import { expenseQuery, isPaidFrom, recurringExpenseQuery, recurringExpensesQuery, vendorsQuery } from '../spending'
import { VendorForm } from './vendors'

type Row = Schemas['RecurringExpenseSummary']
type Input = Schemas['RecurringExpenseInput']
const muted = 'text-slate-600 dark:text-slate-400'
const State = ({ r }: { r: Row }) => r.problem ? <Pill tone="alert">Needs a look</Pill> : r.isLate ? <Pill tone="alert">Hasn't shown up</Pill> : !r.isActive ? <Pill tone="neutral">Paused</Pill> : r.newAmount !== null ? <Pill tone="info">New amount</Pill> : r.next ? <Pill tone="good">On</Pill> : <Pill tone="neutral">Finished</Pill>

const columns: ColumnDef<Row>[] = [
  { accessorKey: 'name', header: 'Name', cell: ({ row: { original: r } }) => <Link to="/recurring-expenses/$id" params={{ id: String(r.id) }} className="font-medium text-emerald-800 underline underline-offset-2 dark:text-emerald-300">{r.name}</Link> },
  { accessorKey: 'accountName', header: 'Paid from' },
  { id: 'every', header: 'Repeats', accessorFn: (r) => everyText[r.every] },
  { accessorKey: 'next', header: 'Next', cell: ({ row: { original: r } }) => (r.next ? formatDate(r.next) : '') },
  { accessorKey: 'total', header: 'Each', meta: { right: true }, cell: ({ row: { original: r } }) => formatMoney(r.total) },
  { id: 'state', header: 'Status', accessorFn: (r) => (r.problem ? 0 : r.isLate ? 1 : r.newAmount !== null ? 2 : r.isActive ? 3 : 4), cell: ({ row: { original: r } }) => <State r={r} /> },
]

const perYear: Record<Schemas['Every'], number> = { Week: 52, Month: 12, Quarter: 4, Year: 1 }

export function RecurringExpenses() {
  const list = useQuery(recurringExpensesQuery)
  const create = <Link to="/recurring-expenses/new"><Button variant="primary">New recurring expense</Button></Link>
  const on = (list.data ?? []).filter((r) => r.isActive && r.next)
  const year = on.reduce((n, r) => n + toCents(r.total) * perYear[r.every], 0)
  return (
    <>
      <PageHeader title="Recurring expenses" plain="Costs that repeat, such as rent and subscriptions." help={pageHelp.recurringExpenses} actions={create} />
      <ErrorNote error={list.error} />
      {list.isPending ? <Loading /> : list.data?.length === 0
        ? <EmptyState title="No recurring expenses yet" action={create}>Set up rent, software, and other regular costs once.  Smart Ledger sorts each charge for you, and tells you if one is missing or its price changes.</EmptyState>
        : list.data && <><DataTable data={list.data} columns={columns} label="Recurring expenses" />{year > 0 && <p className={`text-sm ${muted}`}>The ones that are on come to about {formatMoney(year / 100)} a year.</p>}</>}
    </>
  )
}

export function RecurringExpenseEditor({ id }: { id?: number }) {
  const [from] = useState(() => (id === undefined ? Number(new URLSearchParams(window.location.search).get('expense')) : 0))
  const one = useQuery({ ...recurringExpenseQuery(id ?? 0), enabled: id !== undefined })
  const start = useQuery({ ...expenseQuery(from), enabled: from > 0 })
  const accounts = useQuery(accountsQuery)
  const banks = useQuery(bankAccountsQuery)
  const vendors = useQuery(vendorsQuery)
  const projects = useQuery(projectsQuery)
  const error = one.error ?? start.error ?? accounts.error ?? banks.error ?? vendors.error ?? projects.error
  if (error) return <ErrorNote error={error} />
  if (!accounts.data || !banks.data || !vendors.data || !projects.data || (id !== undefined && !one.data) || (from > 0 && !start.data)) return <Loading />
  return <Form key={one.data?.input.version} id={id} input={one.data?.input} start={start.data} accounts={accounts.data} imported={banks.data.filter((b) => b.lastImport).map((b) => b.id)} vendors={vendors.data} projects={projects.data} />
}

interface Line { key: number; accountId: number; description: string; amount: string; projectId: number; tagId: number }
let nextKey = 0

function Form({ id, input, start, accounts, imported, vendors, projects }: { id?: number; input?: Input; start?: Schemas['ExpenseInfo']; accounts: Schemas['AccountInfo'][]; imported: number[]; vendors: Schemas['VendorInfo'][]; projects: Project[] }) {
  const client = useQueryClient()
  const navigate = useNavigate()
  const places = accounts.filter((a) => isPaidFrom(a) && (a.isActive || a.id === input?.accountId))
  const firstAccount = input?.accountId ?? start?.accountId ?? places[0]?.id ?? 0
  const [form, setForm] = useState({
    name: input?.name ?? start?.vendorName ?? '', vendorId: input?.vendorId ?? start?.vendorId ?? 0, accountId: firstAccount, memo: input?.memo ?? start?.memo ?? '',
    every: input?.every ?? ('Month' as Schemas['Every']), firstDate: input?.firstDate ?? start?.date ?? today(), lastDate: input?.lastDate ?? '',
  })
  // Follows the account until you choose for yourself.
  const [chosen, setChosen] = useState<boolean | null>(input ? input.waitForBank : null)
  const waitForBank = chosen ?? imported.includes(form.accountId)
  const [lines, setLines] = useState<Line[]>(() => (input?.lines ?? start?.lines ?? []).map((l) => ({ key: ++nextKey, accountId: l.accountId, description: l.description, amount: l.amount.toFixed(2), projectId: l.projectId ?? 0, tagId: l.tagId ?? 0 })).concat(input || start ? [] : [{ key: ++nextKey, accountId: 0, description: '', amount: '', projectId: 0, tagId: 0 }]))
  const [adding, setAdding] = useState(false)
  const dirty = useRef(false)
  useBlocker({ shouldBlockFn: () => dirty.current && !window.confirm('Leave without saving this recurring expense?'), enableBeforeUnload: () => dirty.current })
  const used = lines.filter((l) => l.accountId || l.description.trim() || l.amount.trim())
  const total = used.reduce((n, l) => n + toCents(parseNumber(l.amount)), 0)
  const save = useMutation({
    mutationFn: () => {
      if (used.length === 0) throw new Error('Enter what the money is for, and how much.')
      if (used.some((l) => !l.accountId)) throw new Error('Choose a category for every line.')
      if (Number.isNaN(total)) throw new Error("An amount is blank or isn't a number.  Use digits, such as 42.50.")
      const body: Input = { ...form, vendorId: form.vendorId || null, lastDate: form.lastDate || null, waitForBank, isActive: input?.isActive ?? true, lines: used.map((l) => ({ accountId: l.accountId, description: l.description, amount: parseNumber(l.amount), projectId: l.projectId || null, tagId: l.tagId || null })), version: input?.version ?? 0 }
      return unwrap(id !== undefined ? api.PUT('/api/recurring-expenses/{id}', { params: { path: { id } }, body }) : api.POST('/api/recurring-expenses', { body }))
    },
    onSuccess: (r) => { dirty.current = false; void client.invalidateQueries(); void navigate({ to: '/recurring-expenses/$id', params: { id: String(r.summary.id) } }) },
  })
  const touched = () => { dirty.current = true; save.reset() }
  const change = (patch: Partial<typeof form>) => { touched(); setForm((f) => ({ ...f, ...patch })) }
  const line = (key: number, patch: Partial<Line>) => { touched(); setLines(lines.map((l) => (l.key === key ? { ...l, ...patch } : l))) }
  const pickVendor = (vendorId: number, name = vendors.find((v) => v.id === vendorId)?.name, usual = vendors.find((v) => v.id === vendorId)?.accountId) => {
    change({ vendorId, ...(form.name.trim() || !name ? {} : { name }) })
    if (usual && lines.length === 1 && !lines[0].accountId) setLines([{ ...lines[0], accountId: usual }])
  }
  const place = accounts.find((a) => a.id === form.accountId)?.name
  return (
    <>
      <PageHeader title={id === undefined ? 'New recurring expense' : 'Edit recurring expense'} plain="A cost that repeats, such as rent or a subscription." help={pageHelp.recurringExpenses} />
      <form className="space-y-5" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <section className="card grid gap-4 sm:grid-cols-2" aria-label="Details">
          <div className="flex items-end gap-2">
            <div className="grow"><Field label="Paid to">{(f) => (
              <select id={f} className="input" value={form.vendorId} onChange={(e) => pickVendor(Number(e.target.value))}>
                <option value={0}>No vendor</option>
                {vendors.filter((v) => v.isActive || v.id === form.vendorId).map((v) => <option key={v.id} value={v.id}>{v.name}</option>)}
              </select>
            )}</Field></div>
            <Button onClick={() => setAdding(true)}>Add</Button>
          </div>
          <Field label="Name" hint="What you call it, such as Office rent.">{(f) => <input id={f} className="input" required maxLength={100} value={form.name} onChange={(e) => change({ name: e.target.value })} />}</Field>
          <Field label="Repeats">{(f) => <select id={f} className="input" value={form.every} onChange={(e) => change({ every: e.target.value as Schemas['Every'] })}>{Object.entries(everyText).map(([key, text]) => <option key={key} value={key}>{text}</option>)}</select>}</Field>
          <Field label="Paid from">{(f) => <select id={f} className="input" required value={form.accountId} onChange={(e) => change({ accountId: Number(e.target.value) })}>{places.map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}</select>}</Field>
          <Field label="First date">{(f) => <input id={f} className="input" type="date" required value={form.firstDate} onChange={(e) => change({ firstDate: e.target.value })} />}</Field>
          <Field label="Last date (optional)">{(f) => <input id={f} className="input" type="date" min={form.firstDate} value={form.lastDate} onChange={(e) => change({ lastDate: e.target.value })} />}</Field>
        </section>
        <section className="card space-y-3" aria-label="Lines">
          <h2 className="font-semibold">What is it for?</h2>
          {lines.map((l, i) => (
            <fieldset key={l.key} className="grid gap-2 sm:grid-cols-[1fr_1fr_8rem_2.5rem] sm:items-end">
              <legend className="sr-only">Line {i + 1}</legend>
              <label className="text-xs font-medium">Category<CategorySelect className="input mt-1" accounts={accounts} value={l.accountId} onChange={(accountId) => line(l.key, { accountId })} /></label>
              <label className="text-xs font-medium">Description (optional)<input className="input mt-1" value={l.description} onChange={(e) => line(l.key, { description: e.target.value })} /></label>
              <label className="text-xs font-medium">Usual amount<input className="input mt-1 text-right" inputMode="decimal" value={l.amount} onChange={(e) => line(l.key, { amount: e.target.value })} /></label>
              <Button variant="ghost" aria-label={`Remove line ${i + 1}`} disabled={lines.length === 1} onClick={() => { touched(); setLines(lines.filter((x) => x.key !== l.key)) }}><Trash2 size={15} /></Button>
              {projects.length > 0 && <label className="text-xs font-medium">Project (optional)<select className="input mt-1" value={l.projectId} onChange={(e) => line(l.key, { projectId: Number(e.target.value), tagId: tagFor(projects, Number(e.target.value), l.tagId) })}><option value={0}>None</option>{projects.filter((p) => p.isActive || p.id === l.projectId).map((p) => <option key={p.id} value={p.id}>{p.customerName}: {p.name}</option>)}</select></label>}
              <TagSelect value={l.tagId} onChange={(tagId) => line(l.key, { tagId })} />
            </fieldset>
          ))}
          <div className="flex flex-wrap items-center justify-between gap-3">
            <Button onClick={() => { touched(); setLines([...lines, { key: ++nextKey, accountId: 0, description: '', amount: '', projectId: 0, tagId: 0 }]) }}>Split into another category</Button>
            <p className="text-base font-semibold" aria-live="polite">Total <span className="ml-3 tabular-nums">{Number.isNaN(total) || used.length === 0 ? '—' : formatMoney(total / 100)}</span></p>
          </div>
          <Field label="Note (optional)" hint="{Month} and {Year} are filled in each time.">{(f) => <input id={f} className="input" value={form.memo} onChange={(e) => change({ memo: e.target.value })} />}</Field>
        </section>
        <fieldset className="card space-y-3 text-sm">
          <legend className="sr-only">On each date</legend>
          <h2 className="text-base font-semibold">On each date</h2>
          <label className="flex items-start gap-2"><input className="mt-1" type="radio" name="how" checked={waitForBank} onChange={() => { touched(); setChosen(true) }} /><span><b>Wait for the real charge.</b>  Best if you import {place ?? 'this account'}.  When the charge shows up in Bank activity, it's recognized and sorted for you.  If it doesn't, Home tells you.</span></label>
          <label className="flex items-start gap-2"><input className="mt-1" type="radio" name="how" checked={!waitForBank} onChange={() => { touched(); setChosen(false) }} /><span><b>Record it for me.</b>  Best if you don't import {place ?? 'this account'}.  The expense is added on its date without asking.</span></label>
          {!waitForBank && imported.includes(form.accountId) && <p role="status" className="rounded-md border border-amber-300 bg-amber-50 px-3 py-2 text-amber-900 dark:border-amber-900 dark:bg-amber-950 dark:text-amber-200">You import {place}, so the real charge will show up there too.  If its amount is ever different, you'd have to correct this one by hand.  Waiting for the real charge is easier.</p>}
          {!waitForBank && form.firstDate < today() && <p className={muted}>Dates that have passed are recorded when you save, except for any already in your books.</p>}
        </fieldset>
        <ErrorNote error={save.error} />
        <div className="flex justify-end gap-2">
          <Button onClick={() => void navigate(id === undefined ? { to: '/recurring-expenses' } : { to: '/recurring-expenses/$id', params: { id: String(id) } })}>Cancel</Button>
          <Button type="submit" variant="primary" disabled={save.isPending}>Save</Button>
        </div>
      </form>
      {adding && <VendorForm vendor={null} onClose={() => setAdding(false)} onSaved={(v) => pickVendor(v.id, v.name, v.accountId)} />}
    </>
  )
}

export function RecurringExpenseView({ id }: { id: number }) {
  const one = useQuery(recurringExpenseQuery(id))
  const client = useQueryClient()
  const navigate = useNavigate()
  const path = { params: { path: { id } } }
  const refresh = () => client.invalidateQueries()
  const pause = useMutation({ mutationFn: (isActive: boolean) => unwrap(api.PUT('/api/recurring-expenses/{id}', { ...path, body: { ...one.data!.input, isActive } })), onSuccess: refresh })
  const skip = useMutation({ mutationFn: (date: string) => unwrap(api.POST('/api/recurring-expenses/{id}/skip', { ...path, body: { date } })), onSuccess: refresh })
  const amount = useMutation({ mutationFn: (fromNowOn: boolean) => unwrap(api.POST('/api/recurring-expenses/{id}/amount', { ...path, body: { fromNowOn } })), onSuccess: refresh })
  const remove = useMutation({ mutationFn: () => unwrap(api.DELETE('/api/recurring-expenses/{id}', path)), onSuccess: async () => { await navigate({ to: '/recurring-expenses' }); void client.invalidateQueries({ queryKey: ['recurring-expenses'], exact: true }) } })
  if (one.isPending) return <Loading />
  if (one.isError) return <><ErrorNote error={one.error} /><Link to="/recurring-expenses" className="underline">All recurring expenses</Link></>
  const { summary: s, input: r, made, categories } = one.data
  const skipNext = () => { if (s.next && window.confirm(`Skip ${formatDate(s.next)}?  Nothing is expected or recorded for that date.`)) skip.mutate(s.next) }
  return (
    <>
      <Link to="/recurring-expenses" className="text-sm underline underline-offset-2">All recurring expenses</Link>
      <header className="flex flex-wrap items-center gap-3">
        <h1 className="text-2xl font-semibold wrap-anywhere">{s.name}</h1><State r={s} />
        <div className="ml-auto flex flex-wrap gap-2">
          <Button disabled={remove.isPending} onClick={() => { if (window.confirm(`Delete ${s.name}?  Expenses already in your books are kept.`)) remove.mutate() }}>Delete</Button>
          {(s.next || !s.isActive) && <Button disabled={pause.isPending} onClick={() => pause.mutate(!s.isActive)}>{s.isActive ? 'Pause' : 'Turn back on'}</Button>}
          <Link to="/recurring-expenses/$id/edit" params={{ id: String(id) }}><Button variant="primary">Edit</Button></Link>
        </div>
      </header>
      <ErrorNote error={pause.error ?? skip.error ?? amount.error ?? remove.error} />
      {s.problem && s.next && <div role="alert" className="card space-y-2 border-amber-300 text-sm dark:border-amber-900"><p><b>The one for {formatDate(s.next)} couldn't be recorded.</b>  {s.problem}</p><p className={muted}>Fix that and it's recorded by itself, or skip this date.</p></div>}
      {s.isLate && s.next && <div role="alert" className="card space-y-3 border-amber-300 text-sm dark:border-amber-900"><p><b>The charge for {formatDate(s.next)} hasn't shown up.</b>  Import your latest activity for {s.accountName}.  If it was charged under another name or a very different amount, add it yourself in Bank activity, then skip this date.</p><div className="flex gap-2"><Link to="/bank"><Button>Go to Bank activity</Button></Link><Button disabled={skip.isPending} onClick={skipNext}>Skip this date</Button></div></div>}
      {s.newAmount !== null && <div role="status" className="card space-y-3 text-sm"><p><b>The last one was {formatMoney(s.newAmount)}, not {formatMoney(s.total)}.</b>  Your books have the real amount.  What should be expected from now on?</p><div className="flex flex-wrap gap-2">{r.lines.length === 1 ? <Button variant="primary" disabled={amount.isPending} onClick={() => amount.mutate(true)}>Expect {formatMoney(s.newAmount)}</Button> : <Link to="/recurring-expenses/$id/edit" params={{ id: String(id) }}><Button variant="primary">Change how it's split</Button></Link>}<Button disabled={amount.isPending} onClick={() => amount.mutate(false)}>It was just that once</Button></div></div>}
      {!s.isActive && <p className="card text-sm">This is paused, so nothing is expected or recorded.  When you turn it back on, it starts from that day and doesn't fill in the gap.</p>}
      <section className="card space-y-4 text-sm">
        <dl className="grid grid-cols-[auto_1fr] gap-x-6 gap-y-1">
          {s.vendorName && <><dt className={muted}>Paid to</dt><dd>{s.vendorName}</dd></>}
          <dt className={muted}>Paid from</dt><dd>{s.accountName}</dd>
          <dt className={muted}>Repeats</dt><dd>{everyText[s.every]}, starting {formatDate(r.firstDate)}{r.lastDate && ` and ending ${formatDate(r.lastDate)}`}</dd>
          {s.next && <><dt className={muted}>Next</dt><dd>{formatDate(s.next)} {!s.isLate && <button type="button" className="ml-2 underline underline-offset-2" disabled={skip.isPending} onClick={skipNext}>Skip this date</button>}</dd></>}
          <dt className={muted}>On its date</dt><dd>{s.waitForBank ? 'Waits for the real charge in Bank activity' : 'Recorded for you'}</dd>
          <dt className={muted}>Usual amount</dt><dd className="font-semibold">{formatMoney(s.total)}</dd>
          {r.memo && <><dt className={muted}>Note</dt><dd>{r.memo}</dd></>}
        </dl>
        <ul className="divide-y divide-slate-100 border-t border-slate-200 dark:divide-slate-800 dark:border-slate-800">{r.lines.map((l, i) => <li key={i} className="flex flex-wrap gap-3 py-2"><span>{categories[i]}</span><span className={muted}>{l.description}</span><span className="ml-auto tabular-nums">{formatMoney(l.amount)}</span></li>)}</ul>
      </section>
      <section className="card">
        <h2 className="mb-2 font-semibold">So far</h2>
        {made.length === 0 ? <p className={`text-sm ${muted}`}>None yet.</p> : (
          <ul className="divide-y divide-slate-100 text-sm dark:divide-slate-800">{made.map((m) => (
            <li key={m.date} className="flex flex-wrap gap-3 py-1"><span>Due {formatDate(m.date)}</span>{m.expenseId ? <Link className="underline underline-offset-2" to="/expenses/$id" params={{ id: String(m.expenseId) }}>Paid {formatDate(m.paidOn!)}</Link> : <span className={muted}>Skipped</span>}
              {m.isVoid && <span>Void</span>}{m.expenseId && <span className="ml-auto tabular-nums">{formatMoney(m.amount)}</span>}</li>
          ))}</ul>)}
      </section>
    </>
  )
}
