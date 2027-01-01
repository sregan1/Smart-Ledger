import { useState } from 'react'
import { queryOptions, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { Trash2 } from 'lucide-react'
import { api, unwrap, type Schemas } from '../api/client'
import { PageHeader, Tip } from '../components/help'
import { useClosedPeriod } from '../components/override'
import { Button, ErrorNote, Field, Loading, SuccessNote } from '../components/ui'
import { formatDate, formatMoney, parseNumber, toCents, today } from '../format'
import { pageHelp } from '../help/pages'
import { inWords, isUnusual, profitHelp, signHelp } from '../starting'
import { accountsQuery, customersQuery } from '../queries'
import { MoveLink } from './move'

type Info = Schemas['StartingInfo']
type Type = Schemas['AccountType']
type Fill = Schemas['StartingInput'] & { fileName: string }
/** Balances worked out from a QuickBooks file, waiting here to be checked and saved. */
export const startFillKey = ['start-fill']
export const startQuery = queryOptions({ queryKey: ['start'], queryFn: () => unwrap(api.GET('/api/starting-balances')) })

const groups: { title: string; types: Type[]; side: 'has' | 'owes' }[] = [
  { title: 'Bank accounts', types: ['Bank'], side: 'has' }, { title: 'Other current assets', types: ['OtherCurrentAsset'], side: 'has' }, { title: 'Fixed assets', types: ['FixedAsset'], side: 'has' },
  { title: 'Expenses so far this year', types: ['CostOfServices', 'Expense', 'OtherExpense'], side: 'has' },
  { title: 'Credit cards', types: ['CreditCard'], side: 'owes' }, { title: 'Unpaid bills', types: ['AccountsPayable'], side: 'owes' }, { title: 'Other liabilities and loans', types: ['CurrentLiability', 'LongTermLiability'], side: 'owes' },
  { title: 'Equity', types: ['Equity'], side: 'owes' }, { title: 'Income so far this year', types: ['Income', 'OtherIncome'], side: 'owes' },
]

export function Start() {
  // Kept here because saving gives the form below a fresh start.
  const [saved, setSaved] = useState(false)
  const client = useQueryClient()
  const [fill, setFill] = useState(() => client.getQueryData<Fill>(startFillKey))
  const info = useQuery({ ...startQuery, refetchOnWindowFocus: false, refetchOnReconnect: false })
  if (info.isPending) return <Loading />
  if (info.isError) return <ErrorNote error={info.error} />
  const d = info.data
  return (
    <>
      <PageHeader title="Starting balances" plain="Bring over where your old books left off, so the new ones begin with the right numbers." help={pageHelp.start} actions={<MoveLink />} />
      <BooksBegin info={d} />
      {fill && <p role="status" className="rounded-md border border-emerald-300 bg-emerald-50 p-3 text-sm dark:border-emerald-800 dark:bg-emerald-950"><b>Filled in from {fill.fileName}.</b>  Nothing is saved yet.  Check it against the QuickBooks balance sheet, then choose <b>Save balances</b>.</p>}
      <Balances key={`${d.asOf} ${d.version} ${d.items.map((i) => i.id).join()}`} info={d} fill={fill} saved={saved} setSaved={(now) => { setSaved(now); if (now) { client.removeQueries({ queryKey: startFillKey }); setFill(undefined) } }} />
      <Invoices info={d} />
      <Finish info={d} />
    </>
  )
}

function BooksBegin({ info }: { info: Info }) {
  const client = useQueryClient()
  const [date, setDate] = useState(info.booksBegin)
  const save = useMutation({ mutationFn: () => unwrap(api.PUT('/api/starting-balances/date', { body: { booksBegin: date } })), onSuccess: () => client.invalidateQueries() })
  return (
    <section className="card space-y-3 text-sm">
      <h2 className="font-semibold">1. Get the old balance sheet</h2>
      <p>Your books here begin <b>{formatDate(info.booksBegin)}</b>, so you need the balance sheet from your old software as of <b>{formatDate(info.asOf)}</b>.  In QuickBooks, choose Reports, Company & Financial, then Balance Sheet Standard.  Set the date, and choose <b>Cash</b> as the report basis.</p>
      {!info.isStarted && <form className="flex flex-wrap items-end gap-2" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <Field label="Wrong start date?  Change it here">{(id) => <input id={id} type="date" className="input" required value={date} onChange={(e) => setDate(e.target.value)} />}</Field>
        <Button type="submit" disabled={date === info.booksBegin || save.isPending}>Change date</Button>
      </form>}
      {info.midYear && <p>Because you're starting partway through a year, you'll also enter income and expenses so far, from the Profit & Loss report for the same date.</p>}
      <ErrorNote error={save.error} />
    </section>
  )
}

interface Item { key: number; id: number | null; accountId: number; kind: 'check' | 'deposit'; date: string; number: string; description: string; amount: string }
let nextKey = 0
const plain = (n: number) => (n === 0 ? '' : n.toFixed(2))
const read = (text: string) => (text.trim() === '' ? 0 : parseNumber(text))

function Balances({ info, fill, saved, setSaved }: { info: Info; fill: Fill | undefined; saved: boolean; setSaved: (saved: boolean) => void }) {
  const client = useQueryClient()
  const closed = useClosedPeriod()
  const [amounts, setAmounts] = useState<Record<number, string>>(() => Object.fromEntries(info.accounts.map((a) => [a.accountId, plain(fill ? (fill.balances.find((b) => b.accountId === a.accountId)?.amount ?? 0) : a.amount)])))
  const [profit, setProfit] = useState(plain(fill ? fill.profit : info.profit))
  const [items, setItems] = useState<Item[]>(() => (fill ?? info).items.map((i) => ({ key: ++nextKey, id: i.id, accountId: i.accountId, kind: i.amount < 0 ? 'check' : 'deposit', date: i.date, number: i.number, description: i.description, amount: Math.abs(i.amount).toFixed(2) })))
  const banks = info.accounts.filter((a) => a.type === 'Bank' || a.type === 'CreditCard')
  const total = (side: 'has' | 'owes') => groups.filter((g) => g.side === side).flatMap((g) => info.accounts.filter((a) => g.types.includes(a.type))).reduce((n, a) => n + toCents(read(amounts[a.accountId] ?? '')), side === 'owes' && !info.midYear ? toCents(read(profit)) : 0)
  const [has, owes] = [total('has'), total('owes')]
  const difference = has - owes
  const save = useMutation({
    mutationFn: async () => {
      if (Number.isNaN(difference)) throw new Error("An amount isn't a number.  Use digits, such as 1,234.56, with a minus sign if the report shows one.")
      if (items.some((i) => !i.accountId || !i.date || !(parseNumber(i.amount) > 0))) throw new Error('Fill in the account, date, and amount for each item that hadn\'t cleared, or remove it.')
      await closed.run((overrideReason) => unwrap(api.PUT('/api/starting-balances', { body: {
        balances: info.accounts.map((a) => ({ accountId: a.accountId, amount: read(amounts[a.accountId] ?? '') })).filter((b) => b.amount !== 0), profit: info.midYear ? 0 : read(profit), version: info.version, overrideReason,
        items: items.map((i) => ({ id: i.id, accountId: i.accountId, date: i.date, number: i.number, description: i.description, amount: (i.kind === 'check' ? -1 : 1) * parseNumber(i.amount) })),
      } })), () => { setSaved(true); void client.invalidateQueries() })
    },
  })
  const edit = () => { setSaved(false); save.reset() }
  const item = (key: number, patch: Partial<Item>) => { edit(); setItems(items.map((i) => (i.key === key ? { ...i, ...patch } : i))) }
  const field = (label: string, value: string, set: (v: string) => void, key: number | string, help: typeof profitHelp, unusual: (amount: number) => boolean = () => false) => {
    const amount = read(value)
    const words = Number.isNaN(amount) || amount === 0 ? '' : inWords(help, amount)
    const odd = words !== '' && unusual(amount)
    return (
      <div key={key}>
        <div className="flex items-center gap-3">
          <span className="flex-1"><label htmlFor={`start-${key}`}>{label}</label><Tip label={`Should ${label} be positive or negative?`}><b>{help.usual}</b>  {help.other}</Tip></span>
          <input id={`start-${key}`} className="input max-w-36 text-right" inputMode="decimal" value={value} aria-describedby={`words-${key}`} onChange={(e) => { edit(); set(e.target.value) }} />
        </div>
        <p id={`words-${key}`} className={`text-right text-xs ${odd ? 'text-amber-800 dark:text-amber-300' : 'text-slate-600 dark:text-slate-400'}`}>{words}{odd && '  Is that right?'}</p>
      </div>
    )
  }
  const side = (which: 'has' | 'owes') => groups.filter((g) => g.side === which).map((g) => {
    const rows = info.accounts.filter((a) => g.types.includes(a.type))
    return rows.length > 0 && <fieldset key={g.title} className="space-y-2"><legend className="mb-1 font-medium">{g.title}</legend>
      {g.title === 'Unpaid bills' && <p className="text-sm text-slate-600 dark:text-slate-400">Leave this blank, and <Link to="/bills/new" className="underline underline-offset-2">enter each unpaid bill</Link> with its own date.  Then you can pay them one by one.</p>}
      {rows.map((a) => field(a.name, amounts[a.accountId] ?? '', (v) => setAmounts({ ...amounts, [a.accountId]: v }), a.accountId, signHelp[a.kind], (n) => isUnusual(a.kind, a.usuallyNegative, n)))}
      {g.title === 'Equity' && !info.midYear && field('Net Income', profit, setProfit, 'profit', profitHelp)}
    </fieldset>
  })

  return (
    <form className="space-y-5" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
      <section className="card space-y-4 text-sm">
        <h2 className="font-semibold">2. Copy the balances</h2>
        <p>Type each amount as the report shows it, including any minus sign.  The {'?'} beside each one says which sign to expect; <b>a credit card you owe money on is positive</b>.  Leave the rest blank.  If an account is missing here, <Link to="/accounts" className="underline">add it</Link> first.</p>
        <ul className="list-disc space-y-1 pl-5 text-slate-600 dark:text-slate-400">
          <li><b>Undeposited Funds:</b> add it to the bank account's amount, and list each deposit in step 3.</li>
          <li><b>Accounts Receivable:</b> a cash-basis report rarely shows any.  If yours does, ask your accountant how to handle it.  Unpaid invoices go in step 4.</li>
        </ul>
        <div className="grid items-start gap-x-10 gap-y-5 md:grid-cols-2"><div className="space-y-5">{side('has')}</div><div className="space-y-5">{side('owes')}</div></div>
        <div className="grid gap-x-10 gap-y-1 border-t border-slate-200 pt-3 font-semibold md:grid-cols-2 dark:border-slate-700" aria-live="polite">
          <p className="flex justify-between"><span>{info.midYear ? 'Total' : 'Total assets'}</span><span className="tabular-nums">{Number.isNaN(has) ? '—' : formatMoney(has / 100)}</span></p>
          <p className="flex justify-between"><span>{info.midYear ? 'Total' : 'Total liabilities & equity'}</span><span className="tabular-nums">{Number.isNaN(owes) ? '—' : formatMoney(owes / 100)}</span></p>
        </div>
        {!Number.isNaN(difference) && (difference === 0 ? has !== 0 && <p className="text-emerald-700 dark:text-emerald-400">Both sides match.  Check that they equal your old report's totals.</p>
          : <p className="text-red-700 dark:text-red-400">The two sides differ by {formatMoney(Math.abs(difference) / 100)}, so something is missing or mistyped.  You can save and come back to it.</p>)}
      </section>
      <section className="card space-y-3 text-sm">
        <h2 className="font-semibold">3. Anything the bank hadn't seen yet <Tip label="Should these be positive or negative?"><b>Always type a positive amount, and choose Money out or Money in.</b>  Money out is a check you wrote, or something you charged to a card.  Money in is a deposit, or a payment or refund to a card.</Tip></h2>
        <p>List checks you'd written that weren't cashed, and deposits still on their way, as of {formatDate(info.asOf)}.  They're already part of the balance above.  Listing them lets each one be ticked off when it clears.  If your last QuickBooks reconciliation was for that date, they're its "uncleared transactions."</p>
        {items.map((i, n) => (
          <fieldset key={i.key} className="grid grid-cols-2 items-end gap-2 lg:grid-cols-[8rem_9rem_9.5rem_6rem_1fr_7rem_2.5rem]">
            <legend className="sr-only">Item {n + 1}</legend>
            <label className="text-xs font-medium">What<select className="input mt-1 font-normal" value={i.kind} onChange={(e) => item(i.key, { kind: e.target.value as Item['kind'] })}><option value="check">Money out</option><option value="deposit">Money in</option></select></label>
            <label className="text-xs font-medium">Account<select className="input mt-1 font-normal" value={i.accountId} onChange={(e) => item(i.key, { accountId: Number(e.target.value) })}>{banks.map((a) => <option key={a.accountId} value={a.accountId}>{a.name}</option>)}</select></label>
            <label className="text-xs font-medium">Date<input type="date" max={info.asOf} className="input mt-1 font-normal" value={i.date} onChange={(e) => item(i.key, { date: e.target.value })} /></label>
            <label className="text-xs font-medium">Check no.<input className="input mt-1 font-normal" value={i.number} onChange={(e) => item(i.key, { number: e.target.value })} /></label>
            <label className="text-xs font-medium">Who or what<input className="input mt-1 font-normal" value={i.description} onChange={(e) => item(i.key, { description: e.target.value })} /></label>
            <label className="text-xs font-medium">Amount<input className="input mt-1 text-right font-normal" inputMode="decimal" value={i.amount} onChange={(e) => item(i.key, { amount: e.target.value })} /></label>
            <Button variant="ghost" aria-label={`Remove item ${n + 1}`} onClick={() => { edit(); setItems(items.filter((x) => x.key !== i.key)) }}><Trash2 size={15} /></Button>
          </fieldset>
        ))}
        <Button onClick={() => { edit(); setItems([...items, { key: ++nextKey, id: null, accountId: banks[0]?.accountId ?? 0, kind: 'check', date: info.asOf, number: '', description: '', amount: '' }]) }}>Add an item</Button>
      </section>
      <ErrorNote error={save.error} />
      {saved && <SuccessNote>Your starting balances are saved.</SuccessNote>}
      <div className="flex justify-end"><Button type="submit" variant="primary" disabled={save.isPending}>Save balances</Button></div>
      {closed.dialog}
    </form>
  )
}

function Invoices({ info }: { info: Info }) {
  const client = useQueryClient()
  const customers = useQuery(customersQuery)
  const accounts = useQuery(accountsQuery)
  const closed = useClosedPeriod()
  const blank = { customerId: 0, number: '', date: '', dueDate: '', amount: '', accountId: 0 }
  const [form, setForm] = useState(blank)
  const income = (accounts.data ?? []).filter((a) => a.type === 'Income' && a.isActive)
  const accountId = form.accountId || income[0]?.id || 0
  const add = useMutation({
    mutationFn: async () => {
      const amount = parseNumber(form.amount)
      if (Number.isNaN(amount)) throw new Error('Enter what the customer still owes, such as 1,500.00.')
      await closed.run((overrideReason) => unwrap(api.POST('/api/starting-balances/invoices', { body: { ...form, amount, accountId, overrideReason } })), () => { setForm({ ...blank, accountId }); void client.invalidateQueries() })
    },
  })
  const change = (patch: Partial<typeof form>) => { add.reset(); setForm({ ...form, ...patch }) }
  return (
    <section className="card space-y-3 text-sm">
      <h2 className="font-semibold">4. Invoices customers hadn't paid</h2>
      <p>Add each invoice from {formatDate(info.asOf)} or earlier that was still unpaid.  In QuickBooks, see Reports, Customers & Receivables, then Open Invoices.  If part was paid, enter only what's left.  When it's paid, the income will count in your new books on the cash basis.</p>
      <p>To bring in every older invoice at once, with its payments, <Link to="/quickbooks" className="underline">import your QuickBooks history</Link> instead of typing them here.{info.importedInvoices > 0 && `  You've imported ${info.importedInvoices.toLocaleString()}, so don't add those again.`}</p>
      {info.invoices.length > 0 && <>
        <ul className="divide-y divide-slate-100 dark:divide-slate-800">{info.invoices.map((i) => <li key={i.id} className="flex flex-wrap gap-3 py-1.5"><Link to="/invoices/$id" params={{ id: String(i.id) }} className="underline underline-offset-2">{i.number}</Link><span>{i.customerName}</span><span className="text-slate-600 dark:text-slate-400">{formatDate(i.date)}</span><span className="ml-auto tabular-nums">{formatMoney(i.amount)}</span></li>)}</ul>
        <p className="flex justify-between font-semibold"><span>Total</span><span className="tabular-nums">{formatMoney(info.invoices.reduce((n, i) => n + toCents(i.amount), 0) / 100)}</span></p>
      </>}
      {customers.data?.length === 0 ? <p><Link to="/customers" className="font-semibold underline">Add or import your customers</Link> first.</p> : (
        <form className="grid items-end gap-3 sm:grid-cols-3" onSubmit={(e) => { e.preventDefault(); add.mutate() }}>
          <Field label="Customer">{(id) => <select id={id} className="input" required value={form.customerId || ''} onChange={(e) => change({ customerId: Number(e.target.value) })}><option value="">Choose a customer</option>{customers.data?.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}</select>}</Field>
          <Field label="Invoice number">{(id) => <input id={id} className="input" required value={form.number} onChange={(e) => change({ number: e.target.value })} />}</Field>
          <Field label="Still owed">{(id) => <input id={id} className="input text-right" inputMode="decimal" required value={form.amount} onChange={(e) => change({ amount: e.target.value })} />}</Field>
          <Field label="Invoice date">{(id) => <input id={id} type="date" max={info.asOf} className="input" required value={form.date} onChange={(e) => change({ date: e.target.value })} />}</Field>
          <Field label="Due date">{(id) => <input id={id} type="date" className="input" required value={form.dueDate} onChange={(e) => change({ dueDate: e.target.value })} />}</Field>
          <Field label="Counts as">{(id) => <select id={id} className="input" value={accountId} onChange={(e) => change({ accountId: Number(e.target.value) })}>{income.map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}</select>}</Field>
          <div className="space-y-3 sm:col-span-3"><ErrorNote error={customers.error ?? accounts.error ?? add.error} /><Button type="submit" disabled={add.isPending}>Add invoice</Button></div>
        </form>
      )}
      {closed.dialog}
    </section>
  )
}

function Finish({ info }: { info: Info }) {
  const client = useQueryClient()
  const isOver = info.asOf <= today()
  const lock = useMutation({ mutationFn: () => unwrap(api.PUT('/api/company/closing-date', { body: { closingDate: info.asOf } })), onSuccess: () => client.invalidateQueries() })
  return (
    <section className="card space-y-3 text-sm">
      <h2 className="font-semibold">5. Check and lock</h2>
      {info.isLocked ? <p>Locked through {formatDate(info.asOf)} or later.  You can still correct a starting balance by giving a reason.</p> : <>
        <p>Compare the <Link to="/reports/$kind" params={{ kind: 'BalanceSheet' }} className="underline">Balance Sheet</Link> here as of {formatDate(info.asOf)}, on the cash basis, with your old one.  Retained Earnings here already includes the old Net Income, so compare it with those two lines added together.  When your accountant has finished with the old year, lock it.</p>
        <Button disabled={!isOver || !info.isStarted || info.difference !== 0 || lock.isPending} onClick={() => lock.mutate()}>Lock through {formatDate(info.asOf)}</Button>
        {!isOver && <p>You can lock it once {formatDate(info.asOf)} arrives.  Until then, these balances are only a draft.</p>}
        {info.isStarted && info.difference !== 0 && <p className="text-red-700 dark:text-red-400">The balances are off by {formatMoney(Math.abs(info.difference))}.  Fix that first.</p>}
      </>}
      <ErrorNote error={lock.error} />
    </section>
  )
}
