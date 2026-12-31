import { useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useBlocker, useNavigate } from '@tanstack/react-router'
import type { ColumnDef } from '@tanstack/react-table'
import { Trash2 } from 'lucide-react'
import { api, unwrap, type Schemas } from '../api/client'
import { PageHeader } from '../components/help'
import { useClosedPeriod } from '../components/override'
import { EffectPreview } from '../components/preview'
import { DataTable } from '../components/table'
import { Button, EmptyState, ErrorNote, Field, Loading } from '../components/ui'
import { VoidDialog } from '../components/void'
import { formatDate, formatMoney, parseNumber, toCents, today } from '../format'
import { pageHelp } from '../help/pages'
import { availableQuery, depositQuery, depositsQuery, describePayment } from '../payments'
import { accountsQuery } from '../queries'

type Row = Schemas['DepositSummary']
const columns: ColumnDef<Row>[] = [
  { accessorKey: 'date', header: 'Date', cell: ({ row: { original: r } }) => <Link to="/deposits/$id" params={{ id: String(r.id) }} className="font-medium text-emerald-800 underline underline-offset-2 dark:text-emerald-300">{formatDate(r.date)}</Link> },
  { accessorKey: 'accountName', header: 'Bank account' },
  { accessorKey: 'paymentCount', header: 'Payments', meta: { right: true } },
  { accessorKey: 'memo', header: 'Note' },
  { accessorKey: 'total', header: 'Total', meta: { right: true }, cell: ({ row: { original: r } }) => <span className={r.isVoid ? 'line-through' : ''}>{formatMoney(r.total)}</span> },
  { id: 'status', accessorFn: (r) => (r.isVoid ? 'Void' : ''), header: '' },
]

export function Deposits() {
  const deposits = useQuery(depositsQuery)
  const create = <Link to="/deposits/new"><Button variant="primary">New deposit</Button></Link>
  return (
    <>
      <PageHeader title="Deposits" term="Undeposited Funds" plain="Checks you've taken to the bank." help={pageHelp.deposits} actions={create} />
      <ErrorNote error={deposits.error} />
      {deposits.isPending ? <Loading /> : deposits.data?.length === 0
        ? <EmptyState title="No deposits yet" action={create}>When you take checks to the bank, choose them here.  They become one deposit, matching the single amount on your bank statement.</EmptyState>
        : deposits.data && <DataTable data={deposits.data} columns={columns} label="Deposits" />}
    </>
  )
}

export function DepositEditor({ id }: { id?: number }) {
  const deposit = useQuery({ ...depositQuery(id ?? 0), enabled: id !== undefined })
  const available = useQuery(availableQuery(id))
  const accounts = useQuery(accountsQuery)
  const error = deposit.error ?? available.error ?? accounts.error
  if (error) return <ErrorNote error={error} />
  if (!available.data || !accounts.data || (id !== undefined && !deposit.data)) return <Loading />
  return <Form deposit={deposit.data} available={available.data} accounts={accounts.data} />
}

interface Other { key: number; accountId: number; description: string; amount: string }
let nextKey = 0

function Form({ deposit, available, accounts }: { deposit?: Schemas['DepositInfo']; available: Schemas['PaymentSummary'][]; accounts: Schemas['AccountInfo'][] }) {
  const client = useQueryClient()
  const navigate = useNavigate()
  const closed = useClosedPeriod()
  const banks = accounts.filter((a) => a.type === 'Bank' && (a.isActive || a.id === deposit?.accountId))
  const [form, setForm] = useState({ date: deposit?.date ?? today(), accountId: deposit?.accountId ?? banks[0]?.id ?? 0, memo: deposit?.memo ?? '' })
  const [chosen, setChosen] = useState(() => new Set((deposit?.payments ?? available).map((p) => p.id)))
  const [other, setOther] = useState<Other[]>(() => (deposit?.other ?? []).map((o) => ({ key: ++nextKey, accountId: o.accountId, description: o.description, amount: o.amount.toFixed(2) })))
  const dirty = useRef(false)
  useBlocker({ shouldBlockFn: () => dirty.current && !window.confirm('Leave without saving this deposit?'), enableBeforeUnload: () => dirty.current })

  const categories = accounts.filter((a) => a.type !== 'AccountsReceivable' && a.role !== 'UndepositedFunds' && a.id !== form.accountId && (a.isActive || other.some((o) => o.accountId === a.id)))
  const picked = available.filter((p) => chosen.has(p.id))
  const total = picked.reduce((n, p) => n + toCents(p.amount), 0) + other.reduce((n, o) => n + toCents(parseNumber(o.amount)), 0)
  const body = (overrideReason: string | null): Schemas['DepositInput'] => ({
    ...form, paymentIds: picked.map((p) => p.id), other: other.map((o) => ({ accountId: o.accountId, description: o.description, amount: parseNumber(o.amount) })), version: deposit?.version ?? 0, overrideReason,
  })
  const check = () => {
    if (Number.isNaN(total)) throw new Error("An amount is blank or isn't a number.  Use digits, such as 2.50 or -2.50.")
    if (other.some((o) => !o.accountId)) throw new Error('Choose an account for each extra line.')
  }
  const preview = useMutation({ mutationFn: async () => { check(); return unwrap(api.POST('/api/deposits/preview', { params: { query: { id: deposit?.id } }, body: body(null) })) } })
  const save = useMutation({
    mutationFn: async () => {
      check()
      let saved: Schemas['DepositInfo']
      await closed.run(async (reason) => {
        saved = await unwrap(deposit ? api.PUT('/api/deposits/{id}', { params: { path: { id: deposit.id } }, body: body(reason) }) : api.POST('/api/deposits', { body: body(reason) }))
      }, () => { dirty.current = false; void client.invalidateQueries(); void navigate({ to: '/deposits/$id', params: { id: String(saved.id) } }) })
    },
  })
  const touched = () => { dirty.current = true; preview.reset(); save.reset() }
  const toggle = (id: number) => { touched(); const next = new Set(chosen); if (!next.delete(id)) next.add(id); setChosen(next) }
  const line = (key: number, patch: Partial<Other>) => { touched(); setOther(other.map((o) => (o.key === key ? { ...o, ...patch } : o))) }

  return (
    <>
      <PageHeader title={deposit ? 'Edit deposit' : 'New deposit'} plain="Tick the checks you're taking to the bank." help={pageHelp.deposits} />
      <form className="space-y-5" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <section className="card grid gap-4 sm:grid-cols-3" aria-label="Details">
          <Field label="Deposit to">{(id) => <select id={id} className="input" required value={form.accountId} onChange={(e) => { touched(); setForm({ ...form, accountId: Number(e.target.value) }) }}>{banks.map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}</select>}</Field>
          <Field label="Deposit date">{(id) => <input id={id} className="input" type="date" required value={form.date} onChange={(e) => { touched(); setForm({ ...form, date: e.target.value }) }} />}</Field>
          <Field label="Note (optional)">{(id) => <input id={id} className="input" value={form.memo} onChange={(e) => { touched(); setForm({ ...form, memo: e.target.value }) }} />}</Field>
        </section>
        <section className="card space-y-3" aria-label="Payments">
          <h2 className="font-semibold">Payments you're holding</h2>
          {available.length === 0 ? <p className="text-sm">None are waiting.  Customer checks appear here after you <Link className="font-medium underline" to="/payments/new">record them</Link>.</p> : (
            <ul className="divide-y divide-slate-100 text-sm dark:divide-slate-800">{available.map((p) => (
              <li key={p.id}><label className="flex items-center gap-3 py-2">
                <input type="checkbox" checked={chosen.has(p.id)} onChange={() => toggle(p.id)} />
                <span>{formatDate(p.date)}</span><span>{p.customerName}</span><span className="text-slate-600 dark:text-slate-400">{describePayment(p)}</span><span className="ml-auto tabular-nums">{formatMoney(p.amount)}</span>
              </label></li>
            ))}</ul>
          )}
          {other.map((o, i) => (
            <fieldset key={o.key} className="grid gap-2 sm:grid-cols-[1fr_1fr_8rem_2.5rem] sm:items-end">
              <legend className="sr-only">Extra line {i + 1}</legend>
              <label className="text-xs font-medium">Account<select className="input mt-1" value={o.accountId || ''} onChange={(e) => line(o.key, { accountId: Number(e.target.value) })}><option value="">Choose an account</option>{categories.map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}</select></label>
              <label className="text-xs font-medium">Description<input className="input mt-1" value={o.description} onChange={(e) => line(o.key, { description: e.target.value })} /></label>
              <label className="text-xs font-medium">Amount<input className="input mt-1 text-right" inputMode="decimal" value={o.amount} onChange={(e) => line(o.key, { amount: e.target.value })} /></label>
              <Button variant="ghost" aria-label={`Remove extra line ${i + 1}`} onClick={() => { touched(); setOther(other.filter((x) => x.key !== o.key)) }}><Trash2 size={15} /></Button>
            </fieldset>
          ))}
          <div className="flex flex-wrap items-center justify-between gap-3">
            <div><Button onClick={() => { touched(); setOther([...other, { key: ++nextKey, accountId: 0, description: '', amount: '' }]) }}>Add something else</Button>
              <p className="mt-1 text-xs text-slate-500 dark:text-slate-400">For money that isn't from a customer, or a bank fee as a negative amount.</p></div>
            <p className="text-base font-semibold" aria-live="polite">Total <span className="ml-3 tabular-nums">{Number.isNaN(total) ? '—' : formatMoney(total / 100)}</span></p>
          </div>
        </section>
        {preview.data && <EffectPreview lines={preview.data} />}
        <ErrorNote error={preview.error ?? save.error} />
        <div className="flex flex-wrap justify-end gap-2">
          <Button className="mr-auto" disabled={preview.isPending} onClick={() => preview.mutate()}>What will this do?</Button>
          <Button onClick={() => void navigate(deposit ? { to: '/deposits/$id', params: { id: String(deposit.id) } } : { to: '/deposits' })}>Cancel</Button>
          <Button type="submit" variant="primary" disabled={save.isPending}>Save deposit</Button>
        </div>
      </form>
      {closed.dialog}
    </>
  )
}

export function DepositView({ id }: { id: number }) {
  const deposit = useQuery(depositQuery(id))
  const [voiding, setVoiding] = useState(false)
  if (deposit.isPending) return <Loading />
  if (deposit.isError) return <><ErrorNote error={deposit.error} /><Link to="/deposits" className="underline">Back to the list</Link></>
  const d = deposit.data
  return (
    <>
      <Link to="/deposits" className="text-sm underline underline-offset-2">All deposits</Link>
      <header className="flex flex-wrap items-center gap-3">
        <h1 className="text-2xl font-semibold">Deposit to {d.accountName}</h1>
        {!d.isVoid && <div className="ml-auto flex gap-2"><Button onClick={() => setVoiding(true)}>Void</Button><Link to="/deposits/$id/edit" params={{ id: String(id) }}><Button>Edit</Button></Link></div>}
      </header>
      {d.isVoid && <p className="card text-sm">This deposit is void.  Its payments went back to waiting for the bank.</p>}
      <section className={`card space-y-3 text-sm ${d.isVoid ? 'opacity-60' : ''}`}>
        <p className="text-3xl font-semibold tabular-nums">{formatMoney(d.total)}</p>
        <p>{formatDate(d.date)}{d.memo && `: ${d.memo}`}</p>
        <ul className="divide-y divide-slate-100 dark:divide-slate-800">
          {d.payments.map((p) => <li key={p.id} className="flex flex-wrap gap-3 py-1"><Link className="underline underline-offset-2" to="/payments/$id" params={{ id: String(p.id) }}>{p.customerName}</Link><span>{describePayment(p)}</span><span className="ml-auto tabular-nums">{formatMoney(p.amount)}</span></li>)}
          {d.other.map((o, i) => <li key={`o${i}`} className="flex flex-wrap gap-3 py-1"><span>{o.accountName}</span><span>{o.description}</span><span className="ml-auto tabular-nums">{formatMoney(o.amount)}</span></li>)}
        </ul>
      </section>
      {voiding && <VoidDialog what="deposit" onClose={() => setVoiding(false)} run={(overrideReason) => unwrap(api.POST('/api/deposits/{id}/void', { params: { path: { id } }, body: { version: d.version, overrideReason } }))}>
        {d.payments.length > 0 && <p className="font-medium">Its payments are kept, and go back to waiting to be deposited.</p>}
      </VoidDialog>}
    </>
  )
}
