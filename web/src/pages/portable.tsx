import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useNavigate } from '@tanstack/react-router'
import { api, unwrap, type Schemas } from '../api/client'
import { Tip } from '../components/help'
import { Button, ErrorNote, SuccessNote } from '../components/ui'
import { formatDate, formatMoney } from '../format'
import { accountsQuery } from '../queries'
import { startFillKey, startQuery } from './start'

type Info = Schemas['PortableInfo']
type Kind = Schemas['ImportKind']
type Choice = Schemas['PortableBalanceChoice']

const count = (n: number, one: string, many = `${one}s`) => `${n.toLocaleString()} ${n === 1 ? one : many}`
const kinds: Record<Kind, { title: string; one: string; about: string }> = {
  Customers: { title: 'Customers', one: 'customer', about: 'With their address, email, phone, and payment terms.  Jobs stay with their customer.' },
  Vendors: { title: 'Vendors', one: 'vendor', about: 'With their address, and whether they get a 1099.  Tax IDs and bank numbers aren\'t read.' },
  Services: { title: 'Services', one: 'service', about: 'What you sell, with its rate and income account.' },
}

/** Everything a portable file offers before its history: likely mistakes, lists, and starting balances. */
export function Portable({ info, onChange }: { info: Info; onChange: (info: Info) => void }) {
  return <>
    <Mistakes info={info} />
    <Lists info={info} onChange={onChange} />
    <Balances info={info} />
  </>
}

function Mistakes({ info }: { info: Info }) {
  const online = info.checks.length > 0
  return (
    <section className="card space-y-3 text-sm">
      <h2 className="font-semibold">2. Look for mistakes in the old books</h2>
      <SuccessNote>{info.transactions.toLocaleString()} transactions were read, from {formatDate(info.from)} to {formatDate(info.to)}.  {online ? info.checks.join('  ') : `All ${info.accounts} accounts add up to the balances QuickBooks has.`}</SuccessNote>
      {info.later > 0 && <p>{count(info.later, 'transaction is', 'transactions are')} dated after {formatDate(info.asOf)}, when these books take over, so {info.later === 1 ? 'it stays' : 'they stay'} in QuickBooks.  Enter {info.later === 1 ? 'it' : 'them'} here, or bring {info.later === 1 ? 'it' : 'them'} in from your bank.</p>}
      {info.concerns.length === 0 ? <p>None of the usual mistakes were found.</p> : <>
        <p>{info.concerns.length === 1 ? 'One thing is' : `${info.concerns.length} things are`} worth a look.  It's best to fix them in QuickBooks, {online ? 'export again, and choose the new file' : 'make a new portable file, and choose that one'}.  You can also go on without fixing them.</p>
        <ul className="divide-y divide-slate-100 dark:divide-slate-800">{info.concerns.map((c) => (
          <li key={c.title} className="py-2"><details><summary className="cursor-pointer"><span className="font-medium">{c.title}</span> ({c.count.toLocaleString()}, {formatMoney(Math.abs(c.amount))})</summary>
            <div className="mt-2 space-y-2 pl-4">
              <p>{c.why}</p><p><b>What to do:</b> {c.fix}</p>
              <div className="max-h-72 overflow-auto rounded border border-slate-200 dark:border-slate-800"><table className="w-full" aria-label={c.title}><tbody>{c.lines.map((l, i) => (
                <tr key={i} className="border-t border-slate-100 first:border-0 dark:border-slate-800"><td className="px-2 py-1 whitespace-nowrap">{l.date && formatDate(l.date)}</td><td className="px-2 py-1">{l.type} {l.number}</td><td className="px-2 py-1">{l.name}</td><td className="px-2 py-1 text-right tabular-nums">{formatMoney(l.amount)}</td></tr>
              ))}</tbody></table></div>
              {c.count > c.lines.length && <p>The newest {c.lines.length} are shown.</p>}
            </div>
          </details></li>
        ))}</ul>
      </>}
    </section>
  )
}

function Lists({ info, onChange }: { info: Info; onChange: (info: Info) => void }) {
  const client = useQueryClient()
  const [off, setOff] = useState<Kind[]>([])
  const picked = info.lists.filter((l) => l.new.length > 0 && !off.includes(l.kind))
  const add = useMutation({
    mutationFn: () => unwrap(api.POST('/api/quickbooks/file/{id}/lists', { params: { path: { id: info.id } }, body: { kinds: picked.map((l) => l.kind) } })),
    onSuccess: (now) => { onChange(now); void client.invalidateQueries() },
  })
  const isDone = info.lists.every((l) => l.new.length === 0)
  return (
    <section className="card space-y-3 text-sm">
      <h2 className="font-semibold">3. Bring in your lists</h2>
      <div className="space-y-3">{info.lists.map((l) => (
        <label key={l.kind} className="flex items-start gap-3">
          <input type="checkbox" className="mt-1" disabled={l.new.length === 0 || add.isPending} checked={l.new.length > 0 && !off.includes(l.kind)} onChange={(e) => setOff(e.target.checked ? off.filter((k) => k !== l.kind) : [...off, l.kind])} />
          <span className="flex-1"><span className="font-medium">{kinds[l.kind].title}</span>: {l.new.length === 0 ? 'nothing new' : `${l.new.length.toLocaleString()} new`}{l.same > 0 && `, ${l.same.toLocaleString()} already here`}{l.inactive > 0 && `, ${l.inactive.toLocaleString()} inactive and left out`}
            <span className="block text-slate-600 dark:text-slate-400">{kinds[l.kind].about}</span>
            {l.new.length > 0 && <span className="block text-slate-600 dark:text-slate-400">{l.new.slice(0, 8).join('; ')}{l.new.length > 8 && `; and ${l.new.length - 8} more`}</span>}
          </span>
        </label>
      ))}</div>
      <ErrorNote error={add.error} />
      {add.isSuccess && isDone && <SuccessNote>Your lists are in.</SuccessNote>}
      {!isDone && <Button variant="primary" disabled={picked.length === 0 || add.isPending} onClick={() => add.mutate()}>{picked.length === 0 ? 'Add nothing' : `Add ${picked.map((l) => count(l.new.length, kinds[l.kind].one)).join(', ')}`}</Button>}
    </section>
  )
}

const typeNames: Partial<Record<Schemas['AccountType'], string>> = { Bank: 'bank account', CreditCard: 'credit card', OtherCurrentAsset: 'other current asset', FixedAsset: 'fixed asset', CurrentLiability: 'other liability', LongTermLiability: 'long-term loan', Equity: 'equity account' }

function Balances({ info }: { info: Info }) {
  const client = useQueryClient()
  const navigate = useNavigate()
  const accounts = useQuery(accountsQuery)
  const [choices, setChoices] = useState<Choice[]>([])
  const params = { path: { id: info.id } }
  // Kept while a change is worked out, so the table doesn't vanish.
  const [d, setD] = useState<Schemas['PortableBalances'] | null>(null)
  const look = useMutation({ onSuccess: setD, mutationFn: (next: Choice[]) => { setChoices(next); return unwrap(api.POST('/api/quickbooks/file/{id}/balances', { params, body: { choices: next, apply: false } })) } })
  const fill = useMutation({
    mutationFn: async () => {
      const made = await unwrap(api.POST('/api/quickbooks/file/{id}/balances', { params, body: { choices, apply: true } }))
      client.setQueryData(startFillKey, { ...made.fill!, fileName: info.fileName })
      // The page needs any accounts just added before it can show their amounts.
      await client.invalidateQueries({ queryKey: accountsQuery.queryKey })
      await client.fetchQuery({ ...startQuery, staleTime: 0 })
      await navigate({ to: '/start' })
    },
  })
  const usable = (accounts.data ?? []).filter((a) => a.isActive && typeNames[a.type] && !['UndepositedFunds', 'OpeningBalanceEquity', 'RetainedEarnings'].includes(a.role))
  const change = (name: string, value: string) => look.mutate([...choices.filter((c) => c.name !== name), { name, leave: value === 'leave', newType: value === 'new' ? d!.accounts.find((a) => a.name === name)!.type : null, accountId: /^\d+$/.test(value) ? Number(value) : null }])
  return (
    <section className="card space-y-3 text-sm">
      <h2 className="font-semibold">4. Work out your starting balances</h2>
      <p>Smart Ledger adds up every account through {formatDate(info.asOf)}, on the cash basis, and fills in the Starting balances page.  You check it there before anything is saved.</p>
      <ErrorNote error={look.error ?? fill.error ?? accounts.error} />
      {!d ? <Button variant="primary" disabled={look.isPending} onClick={() => look.mutate([])}>Work out the balances</Button> : <>
        <table className="w-full" aria-label="Balances from QuickBooks"><thead className="text-left"><tr><th className="py-1">In QuickBooks</th><th className="py-1 text-right">Balance</th><th className="py-1 pl-4">Goes to</th></tr></thead>
          <tbody>{d.accounts.map((a) => (
            <tr key={a.name} className="border-t border-slate-100 dark:border-slate-800">
              <td className="py-1.5">{a.name}</td><td className="py-1.5 text-right tabular-nums">{formatMoney(a.amount)}</td>
              <td className="py-1.5 pl-4"><select className="input max-w-64" aria-label={`Where ${a.name} goes`} disabled={look.isPending || fill.isPending} value={a.choice.leave ? 'leave' : a.choice.newType ? 'new' : String(a.choice.accountId)} onChange={(e) => change(a.name, e.target.value)}>
                <option value="new">Add it as a new {typeNames[a.type]}</option><option value="leave">Leave it out</option>
                <optgroup label="Your accounts">{usable.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}</optgroup>
              </select></td>
            </tr>
          ))}
          <tr className="border-t border-slate-200 font-medium dark:border-slate-700"><td className="py-1.5">Retained Earnings <Tip>What earlier years left in the business, including the last year's profit.  It's whatever makes both sides of the balance sheet match, so compare it with Retained Earnings plus Net Income in QuickBooks.</Tip></td><td className="py-1.5 text-right tabular-nums">{formatMoney(d.retainedEarnings)}</td><td /></tr></tbody>
        </table>
        {d.notes.length > 0 && <ul className="list-disc space-y-1 pl-5 text-slate-600 dark:text-slate-400">{d.notes.map((n) => <li key={n}>{n}</li>)}</ul>}
        <Button variant="primary" disabled={look.isPending || fill.isPending} onClick={() => fill.mutate()}>Fill in Starting balances</Button>
      </>}
    </section>
  )
}

/** Each year's profit in both programs, and which accounts explain a difference. */
export function Compared({ years }: { years: Schemas['HistoryCompare'][] }) {
  const same = years.filter((y) => y.differences.length === 0).length
  return <>
    <h2 className="font-semibold">Each year compared with QuickBooks</h2>
    <p>{same === years.length ? <b className="text-emerald-700 dark:text-emerald-400">Every account matches QuickBooks to the cent, in every year.</b> : `${same} of ${count(years.length, 'year')} ${same === 1 ? 'matches' : 'match'} to the cent.  Open the others to see which accounts differ.  The usual reasons are something you left out, or a bill, which counts here on the day it was paid.`}</p>
    <p className="text-slate-600 dark:text-slate-400">This is profit on the accrual basis, which counts invoices when they're dated, so it can be compared line by line.  Your reports here can show either basis.</p>
    <table className="w-full max-w-2xl" aria-label="Each year compared"><thead className="text-left"><tr><th className="py-1">Year</th><th className="py-1 text-right">In QuickBooks</th><th className="py-1 text-right">Here</th><th className="py-1 pl-4">Same?</th></tr></thead>
      <tbody>{years.map((y) => (
        <tr key={y.from} className="border-t border-slate-100 align-top dark:border-slate-800">
          <td className="py-1">{formatDate(y.from)} to {formatDate(y.to)}
            {y.differences.length > 0 && <details className="mt-1"><summary className="cursor-pointer">{count(y.differences.length, 'account')} {y.differences.length === 1 ? 'differs' : 'differ'}</summary>
              <ul className="mt-1 space-y-1">{y.differences.map((x) => <li key={x.account}><span className="font-medium">{x.account}</span>: {formatMoney(x.quickBooks)} in QuickBooks, {formatMoney(x.here)} here</li>)}</ul></details>}</td>
          <td className="py-1 text-right tabular-nums">{formatMoney(y.quickBooks)}</td><td className="py-1 text-right tabular-nums">{formatMoney(y.here)}</td>
          <td className="py-1 pl-4">{y.differences.length === 0 ? <span className="text-emerald-700 dark:text-emerald-400">Same</span> : 'Differs'}</td>
        </tr>
      ))}</tbody>
    </table>
  </>
}
