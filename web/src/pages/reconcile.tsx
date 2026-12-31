import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate } from '@tanstack/react-router'
import type { ColumnDef } from '@tanstack/react-table'
import { api, unwrap, type Schemas } from '../api/client'
import { bankAccountsQuery, reconciliationQuery, reconciliationsQuery, typeText } from '../bank'
import { PageHeader } from '../components/help'
import { DataTable } from '../components/table'
import { Button, Dialog, EmptyState, ErrorNote, Field, Loading, SuccessNote } from '../components/ui'
import { formatDate, formatDateTime, formatMoney, parseNumber, toCents } from '../format'
import { pageHelp } from '../help/pages'

type Info = Schemas['ReconciliationInfo']
type Item = Schemas['ReconcileItem']

const columns: ColumnDef<Schemas['ReconciliationSummary']>[] = [
  { accessorKey: 'accountName', header: 'Account' },
  { accessorKey: 'statementDate', header: 'Statement date', cell: ({ row: { original: r } }) => <Link to="/reconcile/$id" params={{ id: String(r.id) }} className="font-medium text-emerald-800 underline underline-offset-2 dark:text-emerald-300">{formatDate(r.statementDate)}</Link> },
  { accessorKey: 'ending', header: 'Ending balance', meta: { right: true }, cell: ({ row: { original: r } }) => formatMoney(r.ending) },
  { id: 'state', header: '', accessorFn: (r) => (r.completedAt ? `Finished ${formatDateTime(r.completedAt)}` : 'In progress') },
]

export function Reconcile() {
  const list = useQuery(reconciliationsQuery)
  const [starting, setStarting] = useState(false)
  const start = <Button variant="primary" onClick={() => setStarting(true)}>Start reconciling</Button>
  return (
    <>
      <PageHeader title="Reconcile" term="Reconcile" plain="Check your books against your bank statement." help={pageHelp.reconcile} actions={start} />
      <ErrorNote error={list.error} />
      {list.isPending ? <Loading /> : list.data?.length === 0
        ? <EmptyState title="Nothing reconciled yet" action={start}>Have your statement ready.  You'll enter its ending balance and tick off what's on it.  Do this each month for every bank account and credit card.</EmptyState>
        : list.data && <DataTable data={list.data} columns={columns} label="Reconciliations" />}
      {starting && <Start onClose={() => setStarting(false)} />}
    </>
  )
}

const readBalance = (text: string) => {
  const balance = parseNumber(text)
  if (Number.isNaN(balance)) throw new Error('Enter the ending balance from your statement, such as 1,234.56.')
  return balance
}

function Start({ onClose }: { onClose: () => void }) {
  const client = useQueryClient()
  const navigate = useNavigate()
  const accounts = useQuery(bankAccountsQuery)
  const list = useQuery(reconciliationsQuery)
  const [accountId, setAccountId] = useState(0)
  const [date, setDate] = useState('')
  const [ending, setEnding] = useState('')
  const account = accounts.data?.find((a) => a.id === accountId)
  const last = list.data?.find((r) => r.accountId === accountId && r.completedAt)
  const open = list.data?.find((r) => r.accountId === accountId && !r.completedAt)
  const start = useMutation({
    mutationFn: () => unwrap(api.POST('/api/reconciliations', { body: { accountId, statementDate: date, endingBalance: readBalance(ending) } })),
    onSuccess: (r) => { void client.invalidateQueries(); void navigate({ to: '/reconcile/$id', params: { id: String(r.id) } }) },
  })
  return (
    <Dialog title="Start reconciling" onClose={onClose}>
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); start.mutate() }}>
        <Field label="Account" hint={last && `Last reconciled through ${formatDate(last.statementDate)}, at ${formatMoney(last.ending)}.  Your next statement should begin with that balance.`}>{(id) => (
          <select id={id} className="input" required value={accountId || ''} onChange={(e) => setAccountId(Number(e.target.value))}>
            <option value="">Choose an account</option>
            {accounts.data?.map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}
          </select>
        )}</Field>
        {open ? <p className="text-sm">You've already started one for {formatDate(open.statementDate)}.  <Link to="/reconcile/$id" params={{ id: String(open.id) }} className="font-semibold underline">Continue it</Link></p> : <>
          <Field label="Statement ending date">{(id) => <input id={id} className="input" type="date" required value={date} onChange={(e) => setDate(e.target.value)} />}</Field>
          <Field label={account?.isCard ? 'New balance on the statement' : 'Ending balance on the statement'} hint={account?.isCard ? 'What you owe, as a positive number.' : 'Copy it exactly.  Use a minus sign if the account was overdrawn.'}>{(id) => <input id={id} className="input text-right" inputMode="decimal" required value={ending} onChange={(e) => setEnding(e.target.value)} />}</Field>
          {account && account.toReview > 0 && <p className="text-sm">This account has {account.toReview} bank {account.toReview === 1 ? 'line' : 'lines'} still to review.  It's easier to <Link to="/bank" className="font-semibold underline">finish those</Link> first.</p>}
        </>}
        <ErrorNote error={start.error} />
        <div className="flex justify-end gap-2"><Button onClick={onClose}>Cancel</Button><Button type="submit" variant="primary" disabled={start.isPending || !!open}>Start</Button></div>
      </form>
    </Dialog>
  )
}

export function ReconcileWork({ id }: { id: number }) {
  const info = useQuery({ ...reconciliationQuery(id), refetchOnWindowFocus: false, refetchOnReconnect: false })
  if (info.isPending) return <Loading />
  if (info.isError) return <><ErrorNote error={info.error} /><Link to="/reconcile" className="underline">Back to the list</Link></>
  return info.data.completedAt ? <Report info={info.data} /> : <Work key={`${info.data.id} ${info.dataUpdatedAt}`} info={info.data} />
}

/** What the reader would see on a paper statement: spending and payments in their own lists, both positive. */
const lists = (isCard: boolean) => [
  { out: true, title: isCard ? 'Purchases' : 'Money out' },
  { out: false, title: isCard ? 'Payments and refunds' : 'Money in' },
]

const describe = (i: Item) => `${typeText[i.type]}${i.number && ` ${i.number}`}${i.description && `: ${i.description}`}`

/** Common causes of a difference, worked out from the amounts themselves. */
function hint(items: Item[], ticked: Set<number>, sign: number, difference: number) {
  const target = sign * difference
  const missing = items.find((i) => !ticked.has(i.transactionId) && toCents(i.amount) === target)
  if (missing) return `That's the exact amount of something you haven't ticked: ${describe(missing)} on ${formatDate(missing.date)}.`
  const extra = items.find((i) => ticked.has(i.transactionId) && toCents(i.amount) === -target)
  if (extra) return `That's the exact amount of something you ticked: ${describe(extra)} on ${formatDate(extra.date)}.  Is it really on the statement?`
  const backwards = items.find((i) => ticked.has(i.transactionId) && 2 * toCents(i.amount) === -target)
  if (backwards) return `That's exactly twice ${describe(backwards)}.  It may have been recorded in the wrong direction.`
  return target % 9 === 0 ? 'Differences that divide evenly by 9 are often two digits swapped, such as 54 typed as 45.  Otherwise, look for something on the statement that isn\'t here.' : 'Look for something on the statement that isn\'t in this list, or an amount that doesn\'t match.'
}

function Work({ info }: { info: Info }) {
  const client = useQueryClient()
  const navigate = useNavigate()
  const [date, setDate] = useState(info.statementDate)
  const [ending, setEnding] = useState(info.ending.toFixed(2))
  const [ticked, setTicked] = useState(() => new Set(info.items.filter((i) => i.cleared).map((i) => i.transactionId)))
  const sign = info.isCard ? -1 : 1
  const cleared = sign * info.items.filter((i) => ticked.has(i.transactionId)).reduce((n, i) => n + toCents(i.amount), 0)
  const target = toCents(parseNumber(ending))
  const difference = target - toCents(info.beginning) - cleared
  const body = () => ({ params: { path: { id: info.id } }, body: { statementDate: date, endingBalance: readBalance(ending), transactionIds: [...ticked] } })
  const refresh = () => client.invalidateQueries()
  const save = useMutation({ mutationFn: async () => unwrap(api.PUT('/api/reconciliations/{id}', body())), onSuccess: (r) => { client.setQueryData(reconciliationQuery(info.id).queryKey, r); void navigate({ to: '/reconcile' }); void refresh() } })
  const move = useMutation({ mutationFn: async () => unwrap(api.PUT('/api/reconciliations/{id}', body())), onSuccess: refresh })
  const finish = useMutation({ mutationFn: async () => unwrap(api.POST('/api/reconciliations/{id}/finish', body())), onSuccess: refresh })
  const cancel = useMutation({ mutationFn: () => unwrap(api.DELETE('/api/reconciliations/{id}', { params: { path: { id: info.id } } })), onSuccess: () => { void navigate({ to: '/reconcile' }); void client.invalidateQueries({ queryKey: ['reconciliations'] }) } })
  const toggle = (ids: number[], on: boolean) => { finish.reset(); setTicked((old) => { const next = new Set(old); for (const i of ids) if (on) next.add(i); else next.delete(i); return next }) }

  return (
    <>
      <PageHeader title={`Reconcile ${info.accountName}`} term="Reconcile" plain="Tick everything that appears on the statement." help={pageHelp.reconcile} />
      <section className="card grid gap-4 sm:grid-cols-2" aria-label="Statement">
        <Field label="Statement ending date">{(id) => <input id={id} className="input" type="date" value={date} onChange={(e) => setDate(e.target.value)} />}</Field>
        <Field label={info.isCard ? 'New balance on the statement' : 'Ending balance on the statement'}>{(id) => <input id={id} className="input text-right" inputMode="decimal" value={ending} onChange={(e) => { finish.reset(); setEnding(e.target.value) }} />}</Field>
        {date !== info.statementDate && <div className="sm:col-span-2"><Button disabled={move.isPending || !date} onClick={() => move.mutate()}>Update the list for this date</Button></div>}
      </section>
      <section className="card sticky top-0 z-10 space-y-2 text-sm" aria-label="Progress" aria-live="polite">
        <div className="flex flex-wrap justify-between gap-x-6 gap-y-2">
          <Figure label="Beginning balance" value={info.beginning} /><Figure label="Ticked" value={cleared / 100} />
          <Figure label="Statement balance" value={target / 100} /><Figure label="Difference" value={difference / 100} strong={difference === 0 ? 'good' : 'bad'} />
        </div>
        {info.beginning === 0 && info.items.some((i) => i.type === 'OpeningBalance') && <p className="text-slate-600 dark:text-slate-400">This is your first time reconciling this account, so the beginning balance on your statement is the "Starting balances" item in the list.</p>}
        {difference === 0 ? <p>Everything agrees.  Choose Finish.</p> : !Number.isNaN(difference) && ticked.size > 0 && <p className="text-slate-600 dark:text-slate-400">{hint(info.items, ticked, sign, difference)}</p>}
      </section>
      <div className="grid items-start gap-5 lg:grid-cols-2">
        {lists(info.isCard).map((l) => {
          const items = info.items.filter((i) => i.amount < 0 === l.out)
          const all = items.length > 0 && items.every((i) => ticked.has(i.transactionId))
          return (
            <section key={l.title} className="card p-0 text-sm">
              <h2 className="flex items-center justify-between border-b border-slate-200 px-4 py-2 font-semibold dark:border-slate-800">{l.title}
                {items.length > 0 && <Button variant="ghost" onClick={() => toggle(items.map((i) => i.transactionId), !all)}>{all ? 'Untick all' : 'Tick all'}</Button>}</h2>
              {items.length === 0 && <p className="px-4 py-3 text-slate-600 dark:text-slate-400">Nothing here.</p>}
              <ul className="divide-y divide-slate-100 dark:divide-slate-800">{items.map((i) => (
                <li key={i.transactionId}><label className="flex cursor-pointer items-center gap-3 px-4 py-2 hover:bg-slate-50 dark:hover:bg-slate-800/50">
                  <input type="checkbox" checked={ticked.has(i.transactionId)} onChange={(e) => toggle([i.transactionId], e.target.checked)} />
                  <span className="w-22 shrink-0 text-slate-600 dark:text-slate-400">{formatDate(i.date)}</span><span className="flex-1 wrap-anywhere">{describe(i)}</span>
                  <span className="tabular-nums">{formatMoney(Math.abs(i.amount))}</span>
                </label></li>
              ))}</ul>
            </section>
          )
        })}
      </div>
      <ErrorNote error={save.error ?? move.error ?? finish.error ?? cancel.error} />
      <div className="flex flex-wrap justify-end gap-2">
        <Button className="mr-auto" disabled={cancel.isPending} onClick={() => { if (window.confirm('Cancel this reconciliation?  Your books won\'t change, but the ticks will be lost.')) cancel.mutate() }}>Cancel reconciliation</Button>
        <Button disabled={save.isPending} onClick={() => save.mutate()}>Save for later</Button>
        <Button variant="primary" disabled={finish.isPending || difference !== 0} onClick={() => finish.mutate()}>Finish</Button>
      </div>
    </>
  )
}

function Figure({ label, value, strong }: { label: string; value: number; strong?: 'good' | 'bad' }) {
  return <div><p className="text-xs text-slate-500 dark:text-slate-400">{label}</p>
    <p className={`text-lg font-semibold tabular-nums ${strong === 'good' ? 'text-emerald-700 dark:text-emerald-400' : strong === 'bad' ? 'text-red-700 dark:text-red-400' : ''}`}>{Number.isNaN(value) ? '—' : formatMoney(value)}</p></div>
}

function Report({ info }: { info: Info }) {
  const client = useQueryClient()
  const reopen = useMutation({ mutationFn: () => unwrap(api.POST('/api/reconciliations/{id}/reopen', { params: { path: { id: info.id } } })), onSuccess: () => client.invalidateQueries() })
  const sign = info.isCard ? -1 : 1
  const waiting = info.items.filter((i) => !i.cleared)
  const groups = useMemo(() => [
    ...lists(info.isCard).map((l) => ({ title: `${l.title} on the statement`, items: info.items.filter((i) => i.cleared && i.amount < 0 === l.out) })), { title: 'Not on the statement yet', items: info.items.filter((i) => !i.cleared) },
  ].filter((g) => g.items.length > 0), [info])
  const sum = (items: Item[]) => items.reduce((n, i) => n + toCents(i.amount), 0) / 100
  return (
    <>
      <Link to="/reconcile" className="text-sm underline underline-offset-2 print:hidden">All reconciliations</Link>
      <header className="flex flex-wrap items-center gap-3">
        <h1 className="text-2xl font-semibold">{info.accountName}, {formatDate(info.statementDate)}</h1>
        <div className="ml-auto flex gap-2 print:hidden"><Button onClick={() => window.print()}>Print</Button>
          {info.canReopen && <Button disabled={reopen.isPending} onClick={() => { if (window.confirm('Reopen this reconciliation?  Its entries can then be changed until you finish it again.')) reopen.mutate() }}>Reopen</Button>}</div>
      </header>
      <SuccessNote>Your books and the statement agree.  Finished {formatDateTime(info.completedAt!)} by {info.user}.</SuccessNote>
      <ErrorNote error={reopen.error} />
      <section className="card flex flex-wrap justify-between gap-4"><Figure label="Beginning balance" value={info.beginning} /><Figure label="Ending balance" value={info.ending} /><Figure label="In your books that day" value={info.bookBalance} /></section>
      {waiting.length > 0 && <p className="text-sm">Your books differ from the statement by {formatMoney(Math.abs(info.bookBalance - info.ending))}, because {waiting.length === 1 ? 'one item hadn\'t' : `${waiting.length} items hadn't`} reached the bank.</p>}
      {groups.map((g) => (
        <section key={g.title} className="card p-0 text-sm">
          <h2 className="flex justify-between border-b border-slate-200 px-4 py-2 font-semibold dark:border-slate-800">{g.title}<span className="tabular-nums">{formatMoney(sign * sum(g.items))}</span></h2>
          <ul className="divide-y divide-slate-100 dark:divide-slate-800">{g.items.map((i) => (
            <li key={i.transactionId} className="flex gap-3 px-4 py-2"><span className="w-22 shrink-0 text-slate-600 dark:text-slate-400">{formatDate(i.date)}</span><span className="flex-1 wrap-anywhere">{describe(i)}</span><span className="tabular-nums">{formatMoney(sign * i.amount)}</span></li>
          ))}</ul>
        </section>
      ))}
    </>
  )
}
