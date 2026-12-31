import { useRef, useState } from 'react'
import { queryOptions, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useBlocker, useNavigate, useParams } from '@tanstack/react-router'
import type { ColumnDef } from '@tanstack/react-table'
import { api, unwrap, type Schemas } from '../api/client'
import { typeText } from '../bank'
import { PageHeader } from '../components/help'
import { useClosedPeriod } from '../components/override'
import { DataTable } from '../components/table'
import { Button, Dialog, EmptyState, ErrorNote, Field, Loading } from '../components/ui'
import { formatDate, formatMoney, parseNumber, toCents, today } from '../format'
import { pageHelp } from '../help/pages'
import { accountsQuery } from '../queries'

type Item = Schemas['EquipmentSummary']
type Accounts = Schemas['AccountInfo'][]
const muted = 'text-slate-600 dark:text-slate-400'
const equipmentQuery = queryOptions({ queryKey: ['equipment'], queryFn: () => unwrap(api.GET('/api/equipment')) })
const itemQuery = (id: number) => queryOptions({ queryKey: ['equipment', id], queryFn: () => unwrap(api.GET('/api/equipment/{id}', { params: { path: { id } } })) })
const yearQuery = (year: number) => queryOptions({ queryKey: ['write-offs', year], queryFn: () => unwrap(api.GET('/api/write-offs/{year}', { params: { path: { year } } })) })
const costTypes = ['Expense', 'CostOfServices', 'OtherExpense']
const isWriteOff = (a: Accounts[0]) => a.type === 'FixedAsset' && a.name.toLowerCase().includes('accumulated')

const columns: ColumnDef<Item>[] = [
  { accessorKey: 'name', header: 'Name', cell: ({ row: { original: r } }) => <Link to="/equipment/$id" params={{ id: String(r.id) }} className="font-medium text-emerald-800 underline underline-offset-2 dark:text-emerald-300">{r.name}</Link> },
  { accessorKey: 'boughtOn', header: 'Bought', cell: ({ row: { original: r } }) => formatDate(r.boughtOn) },
  { accessorKey: 'cost', header: 'Cost', meta: { right: true }, cell: ({ row: { original: r } }) => formatMoney(r.cost) },
  { accessorKey: 'writtenOff', header: 'Written off', meta: { right: true }, cell: ({ row: { original: r } }) => formatMoney(r.writtenOff) },
  { accessorKey: 'left', header: 'Left', meta: { right: true }, cell: ({ row: { original: r } }) => (r.goneOn ? '' : formatMoney(r.left)) },
  { id: 'state', header: '', accessorFn: (r) => (r.goneOn ? `Gone ${formatDate(r.goneOn)}` : r.left === 0 ? 'Fully written off' : '') },
]

export function EquipmentList() {
  const page = useQuery(equipmentQuery)
  if (page.isPending) return <Loading />
  if (page.isError) return <ErrorNote error={page.error} />
  const { items, unlisted, totals, years } = page.data
  const row = (label: string, list: number, books: number) => <tr className={list === books ? '' : 'font-semibold text-amber-800 dark:text-amber-300'}><th scope="row" className="py-1 pr-6 text-left font-medium">{label}</th><td className="py-1 pr-6 text-right tabular-nums">{formatMoney(list)}</td><td className="py-1 text-right tabular-nums">{formatMoney(books)}</td></tr>
  return (
    <>
      <PageHeader title="Equipment" plain="Things you own that last more than a year, and how much of their cost has been written off." help={pageHelp.equipment} />
      {unlisted.length > 0 && (
        <section className="card space-y-3 text-sm" aria-label="In your books, but not on this list">
          <h2 className="text-base font-semibold">In your books, but not on this list</h2>
          <ul className="divide-y divide-slate-100 dark:divide-slate-800">{unlisted.map((u) => (
            <li key={`${u.sourceId} ${u.assetAccountId}`} className="flex flex-wrap items-center gap-3 py-2">
              <span className={`w-24 ${muted}`}>{formatDate(u.date)}</span><span className="min-w-40 flex-1">{u.name || typeText[u.type]}</span><span className="tabular-nums">{formatMoney(u.amount)}</span>
              <Link to="/equipment/add/$source/$account" params={{ source: String(u.sourceId), account: String(u.assetAccountId) }}><Button variant="primary">Add</Button></Link>
            </li>
          ))}</ul>
          <p className={muted}>If one amount was for several things, add them one at a time.</p>
        </section>
      )}
      {items.length === 0
        ? <EmptyState title="Nothing on the list yet">{unlisted.length > 0 ? 'Add the ones above.' : 'When you buy a computer, desk, or anything else that lasts, record the expense with Furniture and Equipment as its category.  It will show up here to add.'}  Small purchases can usually be ordinary expenses.  Ask your accountant where to draw the line.</EmptyState>
        : <>
          <DataTable data={items} columns={columns} label="Equipment" />
          {years.length > 0 && (
            <section className="card space-y-3 text-sm" aria-label="Yearly depreciation">
              <h2 className="text-base font-semibold">Yearly depreciation</h2>
              <ul className="divide-y divide-slate-100 dark:divide-slate-800">{years.map((y) => (
                <li key={y.year} className="flex flex-wrap items-center gap-3 py-2"><span className="flex-1">Year ended {formatDate(y.end)}</span>{y.recorded !== null && <span className="tabular-nums">{formatMoney(y.recorded)}</span>}
                  <Link to="/equipment/year/$year" params={{ year: String(y.year) }}><Button variant={y.recorded === null ? 'primary' : 'secondary'}>{y.recorded === null ? 'Record it' : 'Open'}</Button></Link></li>
              ))}</ul>
            </section>
          )}
          <section className="card space-y-2 text-sm" aria-label="Does this list agree with the Balance Sheet?">
            <h2 className="text-base font-semibold">{totals.agrees ? 'This list agrees with the Balance Sheet' : "This list doesn't agree with the Balance Sheet"}</h2>
            <table><thead><tr className={`text-right ${muted}`}><td /><th className="pr-6 font-normal">This list</th><th className="font-normal">Balance Sheet</th></tr></thead><tbody>{row('Cost', totals.listCost, totals.booksCost)}{row('Written off', totals.listWrittenOff, totals.booksWrittenOff)}</tbody></table>
            {!totals.agrees && <p className={muted}>{totals.listCost !== totals.booksCost ? 'Add what\'s missing above, or correct a cost.' : 'If depreciation was recorded some other way, such as with a journal entry, open the item, choose Edit, and count it under "Already written off."'}</p>}
          </section>
        </>}
    </>
  )
}

export function EquipmentAdd() {
  const { source, account } = useParams({ strict: false }) as { source: string; account: string }
  const page = useQuery(equipmentQuery)
  const accounts = useQuery(accountsQuery)
  if (page.error ?? accounts.error) return <ErrorNote error={page.error ?? accounts.error} />
  if (!page.data || !accounts.data) return <Loading />
  const from = page.data.unlisted.find((u) => u.sourceId === Number(source) && u.assetAccountId === Number(account))
  if (!from) return <p>That's already on your list.  <Link to="/equipment" className="underline">See your equipment</Link></p>
  const old = from.type === 'OpeningBalance'
  return <Form accounts={accounts.data} from={from} input={{ name: old ? '' : from.name, boughtOn: from.date, cost: from.amount, sourceId: from.sourceId, assetAccountId: from.assetAccountId, writeOffAccountId: page.data.writeOffAccountId ?? 0, costAccountId: page.data.costAccountId ?? 0, lifeYears: 5, endValue: 0, earlier: Math.min(from.earlier, from.amount), notes: '', version: 0 }} />
}

export function EquipmentEdit({ id }: { id: number }) {
  const item = useQuery(itemQuery(id))
  const accounts = useQuery(accountsQuery)
  if (item.error ?? accounts.error) return <ErrorNote error={item.error ?? accounts.error} />
  if (!item.data || !accounts.data) return <Loading />
  return <Form key={item.data.input.version} id={id} accounts={accounts.data} input={item.data.input} />
}

function Form({ id, input, accounts, from }: { id?: number; input: Schemas['EquipmentInput']; accounts: Accounts; from?: Schemas['UnlistedEquipment'] }) {
  const client = useQueryClient()
  const navigate = useNavigate()
  const old = from?.type === 'OpeningBalance'
  const [form, setForm] = useState({ ...input, cost: input.cost.toFixed(2), endValue: input.endValue ? input.endValue.toFixed(2) : '', earlier: input.earlier ? input.earlier.toFixed(2) : '', life: input.lifeYears ? String(input.lifeYears) : '5' })
  const [spread, setSpread] = useState(input.lifeYears !== null)
  const dirty = useRef(false)
  useBlocker({ shouldBlockFn: () => dirty.current && !window.confirm('Leave without saving this item?'), enableBeforeUnload: () => dirty.current })
  const number = (text: string) => (text.trim() ? parseNumber(text) : 0)
  const save = useMutation({
    mutationFn: () => {
      const amounts = { cost: number(form.cost), endValue: number(form.endValue), earlier: number(form.earlier) }
      if (Object.values(amounts).some(Number.isNaN)) throw new Error("An amount isn't a number.  Use digits, such as 1200.00.")
      const { life, ...rest } = form
      const body = { ...rest, ...amounts, lifeYears: spread ? Number(life) : null }
      return unwrap(id !== undefined ? api.PUT('/api/equipment/{id}', { params: { path: { id } }, body }) : api.POST('/api/equipment', { body }))
    },
    onSuccess: async (r) => { dirty.current = false; await navigate({ to: '/equipment/$id', params: { id: String(r.summary.id) } }); void client.invalidateQueries() },
  })
  const change = (patch: Partial<typeof form>) => { dirty.current = true; save.reset(); setForm({ ...form, ...patch }) }
  const left = toCents(number(form.cost)) - toCents(number(form.endValue)) - toCents(number(form.earlier))
  const pick = (key: 'assetAccountId' | 'writeOffAccountId' | 'costAccountId', label: string, which: (a: Accounts[0]) => boolean, disabled = false) => (
    <Field label={label}>{(f) => <select id={f} className="input" required disabled={disabled} value={form[key] || ''} onChange={(e) => change({ [key]: Number(e.target.value) })}><option value="">Choose an account</option>{accounts.filter((a) => which(a) && (a.isActive || a.id === form[key])).map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}</select>}</Field>
  )
  return (
    <>
      <PageHeader title={id === undefined ? 'Add equipment' : 'Edit equipment'} plain="Adding it to the list doesn't change your books.  They already have the purchase." help={pageHelp.equipment} />
      {from && <p className="card p-4 text-sm">{old ? <>Your starting balances have <b>{formatMoney(from.amount)}</b> of equipment that isn't on this list, with <b>{formatMoney(from.earlier)}</b> already written off.  Your accountant's depreciation schedule has the details of each item.</> : <>From the {typeText[from.type].toLowerCase()} on {formatDate(from.date)} for <b>{formatMoney(from.amount)}</b>.</>}</p>}
      <form className="space-y-5" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <section className="card grid gap-4 sm:grid-cols-2" aria-label="Details">
          <Field label="Name" hint="Such as Laptop, or Standing desk.">{(f) => <input id={f} className="input" required maxLength={100} value={form.name} onChange={(e) => change({ name: e.target.value })} />}</Field>
          <Field label="Date bought">{(f) => <input id={f} className="input" type="date" required value={form.boughtOn} onChange={(e) => change({ boughtOn: e.target.value })} />}</Field>
          <Field label="Cost">{(f) => <input id={f} className="input text-right" inputMode="decimal" required value={form.cost} onChange={(e) => change({ cost: e.target.value })} />}</Field>
          <Field label="Already written off (optional)" hint="Before you added it to this list.">{(f) => <input id={f} className="input text-right" inputMode="decimal" placeholder="0.00" value={form.earlier} onChange={(e) => change({ earlier: e.target.value })} />}</Field>
        </section>
        <fieldset className="card space-y-3 text-sm">
          <legend className="sr-only">Writing off the rest</legend>
          <h2 className="text-base font-semibold">Writing off the rest</h2>
          <label className="flex items-start gap-2"><input className="mt-1" type="radio" name="spread" checked={spread} onChange={() => { dirty.current = true; setSpread(true) }} /><span><b>Spread it evenly.</b>  An amount is suggested each year, and you can always change it.</span></label>
          {spread && <div className="ml-6 grid gap-4 sm:grid-cols-2">
            <Field label="Years it will last" hint="Five is common for computers, and seven for furniture.">{(f) => <input id={f} className="input" type="number" min={1} max={50} required value={form.life} onChange={(e) => change({ life: e.target.value })} />}</Field>
            <Field label="Worth at the end (optional)" hint="Usually nothing.">{(f) => <input id={f} className="input text-right" inputMode="decimal" placeholder="0.00" value={form.endValue} onChange={(e) => change({ endValue: e.target.value })} />}</Field>
            {left > 0 && Number(form.life) > 0 && number(form.earlier) === 0 && <p className={`sm:col-span-2 ${muted}`}>About {formatMoney(Math.round(left / Number(form.life)) / 100)} for a full year.</p>}
          </div>}
          <label className="flex items-start gap-2"><input className="mt-1" type="radio" name="spread" checked={!spread} onChange={() => { dirty.current = true; setSpread(false) }} /><span><b>My accountant gives me the amounts.</b>  Tax rules often let you write off the whole cost in the first year.</span></label>
        </fieldset>
        <details className="card" open={!form.writeOffAccountId || !form.costAccountId ? true : undefined}>
          <summary className="cursor-pointer font-semibold">Accounts used, and notes</summary>
          <div className="mt-4 grid gap-4 sm:grid-cols-2">
            {pick('assetAccountId', 'Its cost is in', (a) => a.type === 'FixedAsset' && !isWriteOff(a), id === undefined)}
            {pick('writeOffAccountId', 'The part written off is in', isWriteOff)}
            {pick('costAccountId', "Each year's write-off goes to", (a) => costTypes.includes(a.type))}
            <Field label="Notes (optional)" hint="Such as a serial number.">{(f) => <textarea id={f} className="input" rows={2} value={form.notes} onChange={(e) => change({ notes: e.target.value })} />}</Field>
          </div>
        </details>
        <ErrorNote error={save.error} />
        <div className="flex justify-end gap-2">
          <Button onClick={() => void navigate(id === undefined ? { to: '/equipment' } : { to: '/equipment/$id', params: { id: String(id) } })}>Cancel</Button>
          <Button type="submit" variant="primary" disabled={save.isPending}>Save</Button>
        </div>
      </form>
    </>
  )
}

export function EquipmentView({ id }: { id: number }) {
  const item = useQuery(itemQuery(id))
  const client = useQueryClient()
  const navigate = useNavigate()
  const closed = useClosedPeriod()
  const [selling, setSelling] = useState(false)
  const remove = useMutation({ mutationFn: () => unwrap(api.DELETE('/api/equipment/{id}', { params: { path: { id } } })), onSuccess: async () => { await navigate({ to: '/equipment' }); void client.invalidateQueries({ queryKey: ['equipment'], exact: true }) } })
  const undo = useMutation({ mutationFn: () => closed.run((overrideReason) => unwrap(api.POST('/api/equipment/{id}/undo', { params: { path: { id } }, body: { version: item.data!.input.version, overrideReason } })), () => client.invalidateQueries()) })
  if (item.isPending) return <Loading />
  if (item.isError) return <><ErrorNote error={item.error} /><Link to="/equipment" className="underline">All equipment</Link></>
  const { summary: s, input: r, writeOffs, sourceType, sourceDate, received, gain } = item.data
  return (
    <>
      <Link to="/equipment" className="text-sm underline underline-offset-2">All equipment</Link>
      <header className="flex flex-wrap items-center gap-3">
        <h1 className="text-2xl font-semibold wrap-anywhere">{s.name}</h1>
        <div className="ml-auto flex flex-wrap gap-2">
          {!s.goneOn && writeOffs.length === 0 && <Button disabled={remove.isPending} onClick={() => { if (window.confirm(`Take ${s.name} off this list?  Your books don't change.`)) remove.mutate() }}>Delete</Button>}
          {s.goneOn ? <Button disabled={undo.isPending} onClick={() => { if (window.confirm(`Put ${s.name} back?  The entry for ${received ? 'selling' : 'removing'} it is voided.`)) undo.mutate() }}>I still have it</Button> : <Button onClick={() => setSelling(true)}>Sold or gone</Button>}
          <Link to="/equipment/$id/edit" params={{ id: String(id) }}><Button variant="primary">Edit</Button></Link>
        </div>
      </header>
      <ErrorNote error={remove.error ?? undo.error} />
      {s.goneOn && <p className="card text-sm">{received ? `Sold ${formatDate(s.goneOn)} for ${formatMoney(received)}` : `Removed ${formatDate(s.goneOn)}`}, {gain === 0 ? 'with no gain or loss' : `a ${gain! > 0 ? 'gain' : 'loss'} of ${formatMoney(Math.abs(gain!))}`}.</p>}
      <section className="card max-w-xl space-y-4 text-sm">
        <dl className="grid grid-cols-[1fr_auto] gap-y-1">
          <dt>Cost</dt><dd className="text-right tabular-nums">{formatMoney(s.cost)}</dd>
          {r.earlier > 0 && <><dt>Written off earlier</dt><dd className="text-right tabular-nums">{formatMoney(-r.earlier)}</dd></>}
          {[...writeOffs].reverse().map((w) => <div key={w.year} className="contents"><dt><Link className="underline underline-offset-2" to="/equipment/year/$year" params={{ year: String(w.year) }}>Year ended {formatDate(w.end)}</Link></dt><dd className="text-right tabular-nums">{formatMoney(-w.amount)}</dd></div>)}
          {!s.goneOn && <><dt className="border-t border-slate-200 pt-1 font-semibold dark:border-slate-800">Left on your books</dt><dd className="border-t border-slate-200 pt-1 text-right font-semibold tabular-nums dark:border-slate-800">{formatMoney(s.left)}</dd></>}
        </dl>
        <p className={muted}>Bought {formatDate(s.boughtOn)}.  {r.lifeYears ? `Spread over ${r.lifeYears} ${r.lifeYears === 1 ? 'year' : 'years'}${r.endValue ? `, down to ${formatMoney(r.endValue)}` : ''}.` : 'Written off by your accountant\'s amounts.'}  {sourceType === 'Expense' ? <Link className="underline underline-offset-2" to="/expenses/$id" params={{ id: String(r.sourceId) }}>See the purchase</Link> : `It's in your ${sourceType === 'OpeningBalance' ? 'starting balances' : typeText[sourceType].toLowerCase() + ' of ' + formatDate(sourceDate)}.`}</p>
        {r.notes && <p className="whitespace-pre-line">{r.notes}</p>}
      </section>
      {selling && <GoneDialog item={s} version={r.version ?? 0} onClose={() => setSelling(false)} />}
      {closed.dialog}
    </>
  )
}

function GoneDialog({ item, version, onClose }: { item: Item; version: number; onClose: () => void }) {
  const client = useQueryClient()
  const closed = useClosedPeriod()
  const accounts = useQuery(accountsQuery)
  const banks = (accounts.data ?? []).filter((a) => a.type === 'Bank' && a.isActive)
  const [form, setForm] = useState({ date: today(), received: '', bank: 0 })
  const amount = form.received.trim() ? parseNumber(form.received) : 0
  const body = (overrideReason: string | null) => ({ date: form.date, received: amount, bankAccountId: amount > 0 ? form.bank || banks[0]?.id : null, gainAccountId: null, version, overrideReason })
  const ready = !Number.isNaN(amount) && form.date !== '' && !!accounts.data
  const preview = useQuery({ queryKey: ['equipment', item.id, 'gone', form.date, amount, form.bank], queryFn: () => unwrap(api.POST('/api/equipment/{id}/dispose/preview', { params: { path: { id: item.id } }, body: body(null) })), enabled: ready, retry: false })
  const save = useMutation({ mutationFn: () => { if (Number.isNaN(amount)) throw new Error("The amount isn't a number.  Use digits, such as 250.00."); return closed.run((reason) => unwrap(api.POST('/api/equipment/{id}/dispose', { params: { path: { id: item.id } }, body: body(reason) })), () => { void client.invalidateQueries(); onClose() }) } })
  return (
    <Dialog title={`${item.name}: sold or gone`} onClose={onClose}>
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <Field label="Date">{(f) => <input id={f} className="input" type="date" required value={form.date} onChange={(e) => { save.reset(); setForm({ ...form, date: e.target.value }) }} />}</Field>
        <Field label="What you got for it" hint="Leave blank if you threw it out or gave it away.">{(f) => <input id={f} className="input text-right" inputMode="decimal" placeholder="0.00" value={form.received} onChange={(e) => { save.reset(); setForm({ ...form, received: e.target.value }) }} />}</Field>
        {amount > 0 && <Field label="Where the money went">{(f) => <select id={f} className="input" value={form.bank || banks[0]?.id} onChange={(e) => setForm({ ...form, bank: Number(e.target.value) })}>{banks.map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}</select>}</Field>}
        {preview.data && !preview.error && <p role="status" className="rounded-md bg-slate-100 px-3 py-2 text-sm dark:bg-slate-800">It was still worth {formatMoney(preview.data.left)} on your books, and you got {formatMoney(amount)}.  {preview.data.gain === 0 ? 'There\'s no gain or loss.' : `That's a ${preview.data.gain > 0 ? 'gain' : 'loss'} of ${formatMoney(Math.abs(preview.data.gain))}, which ${preview.data.gain > 0 ? 'adds to' : 'lowers'} this year's profit.`}</p>}
        <p className={`text-sm ${muted}`}>If your accountant wants part of this year's depreciation too, tell them the date.  The tax return works out the gain its own way.</p>
        <ErrorNote error={save.error ?? preview.error} />
        <div className="flex justify-end gap-2"><Button onClick={onClose}>Cancel</Button><Button type="submit" variant="primary" disabled={save.isPending}>{amount > 0 ? 'Record the sale' : 'Take it off my books'}</Button></div>
      </form>
      {closed.dialog}
    </Dialog>
  )
}

export function WriteOffPage() {
  const year = Number(useParams({ strict: false }).year)
  const sheet = useQuery(yearQuery(year))
  if (sheet.isPending) return <Loading />
  if (sheet.isError) return <><ErrorNote error={sheet.error} /><Link to="/equipment" className="underline">All equipment</Link></>
  return <YearForm key={`${year} ${sheet.data.version} ${sheet.data.transactionId}`} sheet={sheet.data} />
}

function YearForm({ sheet }: { sheet: Schemas['WriteOffYear'] }) {
  const client = useQueryClient()
  const navigate = useNavigate()
  const closed = useClosedPeriod()
  const [typed, setTyped] = useState<Record<number, string>>(() => Object.fromEntries(sheet.rows.map((r) => [r.equipmentId, r.amount || r.suggested !== null || sheet.transactionId ? r.amount.toFixed(2) : ''])))
  const done = () => { void client.invalidateQueries(); void navigate({ to: '/equipment' }) }
  const cents = sheet.rows.map((r) => (typed[r.equipmentId]?.trim() ? toCents(parseNumber(typed[r.equipmentId])) : 0))
  const total = cents.reduce((n, c) => n + c, 0)
  const save = useMutation({
    mutationFn: () => {
      if (Number.isNaN(total)) throw new Error("An amount isn't a number.  Use digits, such as 480.00.")
      return closed.run((overrideReason) => unwrap(api.PUT('/api/write-offs/{year}', { params: { path: { year: sheet.year } }, body: { amounts: sheet.rows.map((r, i) => ({ equipmentId: r.equipmentId, amount: cents[i] / 100 })), version: sheet.version, overrideReason } })), done)
    },
  })
  const remove = useMutation({ mutationFn: () => closed.run((overrideReason) => unwrap(api.POST('/api/write-offs/{year}/void', { params: { path: { year: sheet.year } }, body: { version: sheet.version, overrideReason } })), done) })
  return (
    <>
      <Link to="/equipment" className="text-sm underline underline-offset-2">All equipment</Link>
      <PageHeader title={`Depreciation for the year ended ${formatDate(sheet.end)}`} term="Depreciation" plain="How much of each thing's cost counts against this year's profit." help={pageHelp.equipment} />
      {!sheet.isOver && <p className="card text-sm">This year isn't over yet, so these are only estimates.</p>}
      {sheet.rows.length === 0 ? <p className="card text-sm">Everything you had that year is already fully written off.</p> : (
        <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
          <p className="text-sm">{sheet.transactionId ? 'This is recorded.  Change an amount if your accountant sends a different one.' : 'If your accountant gave you amounts, use those.  Otherwise, start from the suggested ones.  Nothing is recorded until you save.'}</p>
          <ul className="card divide-y divide-slate-100 p-0 text-sm dark:divide-slate-800">{sheet.rows.map((r) => (
            <li key={r.equipmentId} className="flex flex-wrap items-center gap-3 px-4 py-3">
              <div className="min-w-48 flex-1"><p className="font-medium">{r.name}</p><p className={muted}>Bought {formatDate(r.boughtOn)} for {formatMoney(r.cost)}, {formatMoney(r.left)} left{r.isLocked ? '.  Sold or gone since, so this can\'t change' : r.suggested !== null ? `.  Suggested: ${formatMoney(r.suggested)}` : ''}</p></div>
              {!r.isLocked && <Button variant="ghost" onClick={() => { save.reset(); setTyped({ ...typed, [r.equipmentId]: r.left.toFixed(2) }) }}>All of it</Button>}
              <input className="input max-w-32 text-right" inputMode="decimal" placeholder="0.00" disabled={r.isLocked} aria-label={`Amount for ${r.name}`} value={typed[r.equipmentId] ?? ''} onChange={(e) => { save.reset(); setTyped({ ...typed, [r.equipmentId]: e.target.value }) }} />
            </li>
          ))}</ul>
          <p className="text-right font-semibold" aria-live="polite">Total <span className="ml-3 tabular-nums">{Number.isNaN(total) ? '—' : formatMoney(total / 100)}</span></p>
          {total > 0 && <p className={`text-sm ${muted}`}>This lowers the year's profit by {formatMoney(total / 100)}.  It doesn't touch your bank account, because the money was spent when you bought these.</p>}
          <ErrorNote error={save.error ?? remove.error} />
          <div className="flex flex-wrap justify-end gap-2">
            {sheet.transactionId && <Button className="mr-auto" disabled={remove.isPending} onClick={() => { if (window.confirm('Void this year\'s depreciation?  It stays on file but no longer counts.')) remove.mutate() }}>Void</Button>}
            <Button onClick={() => void navigate({ to: '/equipment' })}>Cancel</Button>
            <Button type="submit" variant="primary" disabled={save.isPending || !sheet.isOver}>{sheet.transactionId ? 'Save changes' : 'Record depreciation'}</Button>
          </div>
        </form>
      )}
      {closed.dialog}
    </>
  )
}
