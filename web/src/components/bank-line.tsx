import { useRef, useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { api, unwrap, type Schemas } from '../api/client'
import { nameFrom, ruleText, typeText, type BankAccount, type BankLine } from '../bank'
import { formatDate, formatMoney, parseAmount, parseNumber, toCents } from '../format'
import { availableQuery, openInvoices, spreadOldestFirst } from '../payments'
import { loansQuery, splitQuery } from '../loans'
import { projectsQuery } from '../projects'
import { customersQuery } from '../queries'
import { salesQuery } from '../sales'
import { isPaidFrom, vendorsQuery } from '../spending'
import { useClosedPeriod } from './override'
import { billsQuery } from '../pages/bills'
import { VendorForm } from '../pages/vendors'
import { billInput, CategorySelect, CostFields, type BillChoice } from './pickers'
import { TagSelect } from './tags'
import { Button, ErrorNote, Field, Loading } from './ui'

type Choice = 'match' | 'payment' | 'bill' | 'loan' | 'category' | 'transfer' | 'exclude'
type Accounts = Schemas['AccountInfo'][]
/** What to do with other lines like this one. */
type Others = 'none' | 'suggest' | 'automatic'
/** @param waiting Every line to review, to show what a rule would catch. */
interface FormProps { line: BankLine; account: BankAccount; accounts: Accounts; waiting: BankLine[]; onDone: (others?: number) => void }

/** Everything a bank line could be.  Only the choices that make sense are offered. */
export function LineChoices(props: FormProps) {
  const { line, account } = props
  const moneyIn = line.amount > 0
  const bills = useQuery({ ...billsQuery, enabled: !moneyIn })
  const owing = !!line.bills?.length || !!bills.data?.some((b) => !b.isCredit && b.left > 0)
  const loans = useQuery({ ...loansQuery, enabled: !moneyIn })
  const borrowed = !!line.loan || !!loans.data?.loans.some((l) => l.owed > 0)
  const choices: { key: Choice; label: string }[] = [
    ...(line.matches.length ? [{ key: 'match' as const, label: 'Already in my books' }] : []),
    ...(moneyIn && !account.isCard ? [{ key: 'payment' as const, label: 'A customer paid me' }] : []),
    ...(!moneyIn && owing ? [{ key: 'bill' as const, label: 'I paid a bill' }] : []),
    ...(!moneyIn && borrowed ? [{ key: 'loan' as const, label: 'A loan payment' }] : []),
    { key: 'category', label: moneyIn ? 'A refund or other money in' : 'Something I paid for' },
    { key: 'transfer', label: account.isCard ? (moneyIn ? 'I paid the card' : 'A cash advance') : 'Between my own accounts' },
    { key: 'exclude', label: 'Leave it out' },
  ]
  const [choice, setChoice] = useState<Choice>(line.suggestion === 'Match' ? 'match' : line.suggestion === 'Payment' ? 'payment' : line.suggestion === 'Bill' ? 'bill' : line.suggestion === 'Loan' ? 'loan' : account.isCard && moneyIn ? 'transfer' : 'category')
  const Form = { match: Match, payment: Payment, bill: PayBills, loan: PayLoan, category: Category, transfer: Transfer, exclude: Exclude }[choice]
  return (
    <div className="space-y-4 rounded-lg bg-slate-50 p-4 dark:bg-slate-950">
      <fieldset className="flex flex-wrap gap-x-5 gap-y-2">
        <legend className="mb-2 font-medium">What was this?</legend>
        {choices.map((c) => <label key={c.key} className="flex items-center gap-2"><input type="radio" name={`choice-${line.id}`} checked={choice === c.key} onChange={() => setChoice(c.key)} /> {c.label}</label>)}
      </fieldset>
      <Form {...props} />
    </div>
  )
}

/** Saves, asking for a reason if the date is in a closed period. */
function useSave(save: (overrideReason: string | null) => Promise<unknown>, onDone: () => void) {
  const closed = useClosedPeriod()
  const run = useMutation({ mutationFn: () => closed.run(save, onDone) })
  return { run, dialog: closed.dialog }
}

const Warning = ({ children }: { children: React.ReactNode }) => <p className="rounded-md border border-amber-300 bg-amber-50 px-3 py-2 text-amber-900 dark:border-amber-900 dark:bg-amber-950 dark:text-amber-200">{children}</p>

function Match({ line, onDone }: FormProps) {
  const [pick, setPick] = useState(line.matches[0].transactionId)
  const save = useMutation({ mutationFn: () => unwrap(api.POST('/api/bank/lines/{id}/match', { params: { path: { id: line.id } }, body: { transactionId: pick } })), onSuccess: () => onDone() })
  return (
    <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
      {line.matches.map((m) => (
        <label key={m.transactionId} className="flex items-center gap-2"><input type="radio" name={`match-${line.id}`} checked={pick === m.transactionId} onChange={() => setPick(m.transactionId)} />
          {typeText[m.type]} {m.number} on {formatDate(m.date)}{m.description && `: ${m.description}`}</label>
      ))}
      <p className="text-slate-600 dark:text-slate-400">Matching links the two.  Your books don't change.</p>
      <ErrorNote error={save.error} />
      <Button type="submit" variant="primary" disabled={save.isPending}>Match</Button>
    </form>
  )
}

function Payment({ line, onDone }: FormProps) {
  const customers = useQuery(customersQuery)
  const invoices = useQuery(salesQuery('Invoice'))
  const waiting = useQuery(availableQuery())
  const total = toCents(line.amount)
  const [customerId, setCustomerId] = useState(line.invoices[0]?.customerId ?? 0)
  const [typed, setTyped] = useState<Record<number, string> | null>(line.invoices.length ? { [line.invoices[0].invoiceId]: line.amount.toFixed(2) } : null)
  const open = openInvoices(invoices.data ?? [], customerId)
  const applied = typed ?? spreadOldestFirst(open, total)
  const shares = open.map((i) => ({ invoiceId: i.id, cents: toCents(parseAmount(applied[i.id] ?? '')) }))
  const left = total - shares.reduce((n, s) => n + s.cents, 0)
  const { run, dialog } = useSave((overrideReason) => {
    if (!customerId) throw new Error('Choose the customer who paid.')
    if (Number.isNaN(left)) throw new Error("An amount isn't a number.  Use digits, such as 250.00.")
    return unwrap(api.POST('/api/bank/lines/{id}/payment', { params: { path: { id: line.id } }, body: { customerId, applied: shares.filter((s) => s.cents !== 0).map((s) => ({ invoiceId: s.invoiceId, amount: s.cents / 100 })), overrideReason } }))
  }, () => onDone())
  if (!customers.data || !invoices.data) return <Loading />
  return (
    <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); run.mutate() }}>
      {!!waiting.data?.length && <Warning>You have {waiting.data.length === 1 ? 'a payment' : `${waiting.data.length} payments`} waiting to be deposited.  If this is that deposit, <Link to="/deposits/new" className="font-semibold underline">record the deposit</Link> instead, then come back and match it.</Warning>}
      <Field label="Who paid?">{(id) => (
        <select id={id} className="input max-w-sm" value={customerId} onChange={(e) => { setCustomerId(Number(e.target.value)); setTyped(null) }}>
          <option value={0}>Choose a customer</option>
          {customers.data.filter((c) => c.isActive || c.id === customerId).map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
        </select>
      )}</Field>
      {open.map((i) => (
        <label key={i.id} className="flex flex-wrap items-center gap-3"><span className="min-w-48 flex-1">Invoice {i.number}, {formatDate(i.date)}, owes {formatMoney(i.owed / 100)}</span>
          <input className="input max-w-32 text-right" inputMode="decimal" value={applied[i.id] ?? ''} onChange={(e) => setTyped({ ...applied, [i.id]: e.target.value })} /></label>
      ))}
      {customerId > 0 && left > 0 && <p>{formatMoney(left / 100)} isn't for an invoice.  It will be kept as credit for this customer.</p>}
      {left < 0 && <p className="text-red-700 dark:text-red-400">That's {formatMoney(-left / 100)} more than was received.</p>}
      <ErrorNote error={customers.error ?? invoices.error ?? run.error} />
      <Button type="submit" variant="primary" disabled={run.isPending}>Record payment</Button>
      {dialog}
    </form>
  )
}

function PayBills({ line, onDone }: FormProps) {
  const bills = useQuery(billsQuery)
  const total = toCents(-line.amount)
  const open = (bills.data ?? []).filter((b) => !b.isCredit && b.left > 0 && b.date <= line.date)
  const vendors = [...new Map(open.map((b) => [b.vendorId, b.vendorName]))].sort((a, b) => a[1].localeCompare(b[1]))
  const [chosen, setVendorId] = useState(line.bills?.[0]?.vendorId ?? line.vendorId ?? 0)
  const vendorId = vendors.some(([id]) => id === chosen) ? chosen : 0
  const [typed, setTyped] = useState<Record<number, string>>(() => Object.fromEntries((line.bills ?? []).map((b) => [b.billId, b.left.toFixed(2)])))
  const mine = open.filter((b) => b.vendorId === vendorId)
  const shares = mine.map((b) => ({ billId: b.id, cents: typed[b.id]?.trim() ? toCents(parseNumber(typed[b.id])) : 0 }))
  const left = total - shares.reduce((n, s) => n + s.cents, 0)
  const { run, dialog } = useSave((overrideReason) => {
    if (!vendorId) throw new Error('Choose the vendor.')
    if (Number.isNaN(left)) throw new Error("An amount isn't a number.  Use digits, such as 250.00.")
    if (left !== 0) throw new Error(`The bills must add up to ${formatMoney(total / 100)}.`)
    return unwrap(api.POST('/api/bank/lines/{id}/bill', { params: { path: { id: line.id } }, body: { applied: shares.filter((s) => s.cents !== 0).map((s) => ({ billId: s.billId, amount: s.cents / 100 })), overrideReason } }))
  }, () => onDone())
  if (bills.isPending) return <Loading />
  return (
    <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); run.mutate() }}>
      <Field label="Whose bill?">{(id) => <select id={id} className="input max-w-sm" value={vendorId} onChange={(e) => { setVendorId(Number(e.target.value)); setTyped({}) }}><option value={0}>Choose a vendor</option>{vendors.map(([id, name]) => <option key={id} value={id}>{name}</option>)}</select>}</Field>
      {mine.map((b) => (
        <label key={b.id} className="flex flex-wrap items-center gap-3"><span className="min-w-48 flex-1">{`Bill ${b.number}`.trim()}, due {formatDate(b.dueDate)}, {formatMoney(b.left)} left</span>
          <input className="input max-w-32 text-right" inputMode="decimal" value={typed[b.id] ?? ''} onChange={(e) => setTyped({ ...typed, [b.id]: e.target.value })} /></label>
      ))}
      {vendorId > 0 && left !== 0 && !Number.isNaN(left) && <p className={left < 0 ? 'text-red-700 dark:text-red-400' : ''}>{left > 0 ? `${formatMoney(left / 100)} still to sort.  If you paid more than the bill says, edit the bill first.` : `${formatMoney(-left / 100)} more than the bank says.`}</p>}
      <ErrorNote error={bills.error ?? run.error} />
      <Button type="submit" variant="primary" disabled={run.isPending}>Record payment</Button>
      {dialog}
    </form>
  )
}

function PayLoan({ line, onDone }: FormProps) {
  const loans = useQuery(loansQuery)
  const total = -line.amount
  const open = (loans.data?.loans ?? []).filter((l) => l.owed > 0 || l.id === line.loan?.loanId)
  const [chosen, setLoanId] = useState(line.loan?.loanId ?? 0)
  const loanId = chosen || (open.length === 1 ? open[0].id : 0)
  const split = useQuery(splitQuery(loanId, line.date, total))
  /** What was typed for the interest.  Until then, it follows the suggestion. */
  const [typed, setTyped] = useState<string>()
  const interest = typed === undefined ? split.data?.interest ?? 0 : typed.trim() ? parseNumber(typed) : 0
  const principal = (toCents(total) - toCents(interest)) / 100
  const { run, dialog } = useSave((overrideReason) => {
    if (!loanId) throw new Error('Choose the loan.')
    if (!split.data) throw new Error('Wait a moment for the interest to be worked out.')
    if (Number.isNaN(interest)) throw new Error("The interest isn't a number.  Use digits, such as 85.20.")
    return unwrap(api.POST('/api/bank/lines/{id}/loan', { params: { path: { id: line.id } }, body: { loanId, interest, overrideReason } }))
  }, () => onDone())
  if (loans.isPending) return <Loading />
  return (
    <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); run.mutate() }}>
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="Which loan?">{(id) => <select id={id} className="input" value={loanId} onChange={(e) => { setLoanId(Number(e.target.value)); setTyped(undefined) }}><option value={0}>Choose a loan</option>{open.map((l) => <option key={l.id} value={l.id}>{l.name}, {formatMoney(l.owed)} owed</option>)}</select>}</Field>
        <Field label="Part that's interest" hint="Use the statement's amount if it's different.">{(id) => <input id={id} className="input text-right" inputMode="decimal" value={typed ?? (split.data ? split.data.interest.toFixed(2) : '')} onChange={(e) => setTyped(e.target.value)} />}</Field>
      </div>
      {split.data?.recent && <Warning>You already have a payment on this loan on {formatDate(split.data.recent)}.  Make sure this isn't the same one.</Warning>}
      {split.data && !Number.isNaN(interest) && <p role="status">{formatMoney(interest)} is interest, which is a cost.  {formatMoney(principal)} pays down the loan, so you'd owe {formatMoney((toCents(split.data.owed) - toCents(principal)) / 100)}.</p>}
      <ErrorNote error={loans.error ?? split.error ?? run.error} />
      <Button type="submit" variant="primary" disabled={run.isPending}>Record payment</Button>
      {dialog}
    </form>
  )
}

let nextKey = 0

function Category({ line, account, accounts, waiting, onDone }: FormProps) {
  const vendors = useQuery(vendorsQuery)
  const projects = useQuery(projectsQuery)
  const customers = useQuery(customersQuery)
  const total = toCents(Math.abs(line.amount))
  const moneyIn = line.amount > 0
  const [vendorId, setVendorId] = useState(line.vendorId ?? 0)
  const expected = line.expected
  const [isExpected, setIsExpected] = useState(expected !== null)
  const [memo, setMemo] = useState(expected?.memo ?? '')
  const [lines, setLines] = useState(expected ? expected.lines.map((l) => ({ key: ++nextKey, accountId: l.accountId, amount: l.amount.toFixed(2), projectId: l.projectId ?? 0, tagId: l.tagId ?? 0, bill: null as BillChoice | null })) : [{ key: ++nextKey, accountId: line.categoryId ?? 0, amount: Math.abs(line.amount).toFixed(2), projectId: 0, tagId: 0, bill: null as BillChoice | null }])
  const [others, setOthers] = useState<Others>('none')
  const [adding, setAdding] = useState(false)
  const added = useRef(0)
  const [text, setText] = useState(ruleText(line.description))
  const typeOf = (id: number) => accounts.find((a) => a.id === id)?.type ?? ''
  const left = total - lines.reduce((n, l) => n + (l.amount.trim() ? toCents(parseNumber(l.amount)) : 0), 0)
  const isIncome = moneyIn && lines.some((l) => ['Income', 'OtherIncome'].includes(typeOf(l.accountId)))
  const caught = waiting.filter((l) => l.id !== line.id && l.suggestion !== 'Match' && l.suggestion !== 'Payment' && l.suggestion !== 'Bill' && !l.warning && l.amount > 0 === moneyIn && text.trim().length >= 3 && l.description.toLowerCase().includes(text.trim().toLowerCase()))
  const { run, dialog } = useSave(async (overrideReason) => {
    if (lines.some((l) => !l.accountId)) throw new Error('Choose a category for every line.')
    if (Number.isNaN(left) || lines.some((l) => !l.amount.trim())) throw new Error("An amount is blank or isn't a number.  Use digits, such as 42.50.")
    if (left !== 0) throw new Error(`The lines must add up to ${formatMoney(total / 100)}.`)
    const result = await unwrap(api.POST('/api/bank/lines/{id}/add', { params: { path: { id: line.id } }, body: {
      vendorId: vendorId || null, memo, lines: lines.map((l) => ({ accountId: l.accountId, description: '', amount: parseNumber(l.amount), projectId: l.projectId || null, tagId: l.tagId || null, bill: billInput(l.bill) })), rememberText: others !== 'none' && lines.length === 1 ? text : null, automatic: others === 'automatic', isExpected, overrideReason,
    } }))
    added.current = result.others
  }, () => onDone(added.current))
  const change = (key: number, patch: Partial<(typeof lines)[0]>) => setLines(lines.map((l) => (l.key === key ? { ...l, ...patch } : l)))
  const pickVendor = (id: number, usual = vendors.data?.find((v) => v.id === id)?.accountId) => {
    setVendorId(id)
    if (usual && lines.length === 1 && !lines[0].accountId) setLines([{ ...lines[0], accountId: usual }])
  }
  return (
    <>
    <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); run.mutate() }}>
      {isIncome && line.invoices.length > 0 && <Warning>This is the same amount as unpaid invoice {line.invoices[0].number} from {line.invoices[0].customerName}.  If it's their payment, choose "A customer paid me" instead, or the income would be counted twice.</Warning>}
      {isIncome && line.invoices.length === 0 && !account.isCard && <p className="text-slate-600 dark:text-slate-400">If a customer sent this for an invoice, choose "A customer paid me" instead.  Use this for things like bank interest.</p>}
      {expected && <label className="flex items-center gap-2"><input type="checkbox" checked={isExpected} onChange={(e) => setIsExpected(e.target.checked)} /> This is {expected.name}, due {formatDate(expected.date)}</label>}
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label={moneyIn ? 'From (optional)' : 'Paid to (optional)'}>{(id) => (
          <div className="flex gap-2">
            <select id={id} className="input min-w-0" value={vendorId} onChange={(e) => pickVendor(Number(e.target.value))}>
              <option value={0}>No vendor</option>
              {vendors.data?.filter((v) => v.isActive || v.id === vendorId).map((v) => <option key={v.id} value={v.id}>{v.name}</option>)}
            </select>
            <Button aria-label="Add a vendor" onClick={() => setAdding(true)}>Add</Button>
          </div>
        )}</Field>
        <Field label="Note (optional)">{(id) => <input id={id} className="input" placeholder={line.description} value={memo} onChange={(e) => setMemo(e.target.value)} />}</Field>
      </div>
      {lines.map((l, i) => (
        <div key={l.key} className="space-y-2">
        <div className="flex gap-3">
          <CategorySelect aria-label={`Category ${i + 1}`} accounts={accounts} value={l.accountId} onChange={(accountId) => change(l.key, { accountId })} />
          {lines.length > 1 && <>
            <input className="input max-w-32 text-right" inputMode="decimal" aria-label={`Amount ${i + 1}`} value={l.amount} onChange={(e) => change(l.key, { amount: e.target.value })} />
            <Button variant="ghost" aria-label={`Remove line ${i + 1}`} onClick={() => { const rest = lines.filter((x) => x.key !== l.key); setLines(rest.length === 1 ? [{ ...rest[0], amount: (total / 100).toFixed(2) }] : rest) }}>Remove</Button>
          </>}
        </div>
        {moneyIn && <TagSelect className="block max-w-64 text-xs font-medium" value={l.tagId} onChange={(tagId) => change(l.key, { tagId })} />}
        {!moneyIn && projects.data && customers.data && <CostFields value={l} onChange={({ projectId, tagId, bill }) => change(l.key, { projectId, tagId, bill })} projects={projects.data} customers={customers.data} cents={toCents(parseNumber(l.amount))} />}
        </div>
      ))}
      <button type="button" className="underline underline-offset-2" onClick={() => setLines([...lines, { key: ++nextKey, accountId: 0, amount: left > 0 ? (left / 100).toFixed(2) : '', projectId: 0, tagId: 0, bill: null }])}>Split into another category</button>
      {lines.length > 1 && left !== 0 && !Number.isNaN(left) && <p className="text-red-700 dark:text-red-400">{left > 0 ? `${formatMoney(left / 100)} still to sort.` : `${formatMoney(-left / 100)} too much.`}</p>}
      {lines.length === 1 && <fieldset className="space-y-2">
        <legend className="mb-1 font-medium">And others like it?</legend>
        <div className="flex flex-wrap gap-x-5 gap-y-2">
          {([['none', 'Just this line'], ['suggest', 'Suggest this next time'], ['automatic', 'Add lines like this automatically']] as const).map(([key, label]) => (
            <label key={key} className="flex items-center gap-2"><input type="radio" name={`others-${line.id}`} checked={others === key} onChange={() => setOthers(key)} /> {label}</label>
          ))}
        </div>
        {others !== 'none' && <label className="flex flex-wrap items-center gap-2">When a line contains <input className="input max-w-64" aria-label="Words to look for" required minLength={3} maxLength={100} value={text} onChange={(e) => setText(e.target.value)} /></label>}
        {others === 'automatic' && <p className="text-slate-600 dark:text-slate-400">
          {caught.length === 0 ? 'No other line here has those words yet.' : `Also adds ${caught.length === 1 ? 'one that\'s' : `${caught.length} that are`} waiting: ${[...new Set(caught.map((l) => l.description))].slice(0, 4).join('; ')}${new Set(caught.map((l) => l.description)).size > 4 ? '; and more' : ''}.`}{'  '}
          Anything that might already be in your books, be a duplicate, or be a customer paying you still waits for you.</p>}
      </fieldset>}
      <ErrorNote error={vendors.error ?? projects.error ?? customers.error ?? run.error} />
      <Button type="submit" variant="primary" disabled={run.isPending}>Add to my books</Button>
    </form>
    {dialog}
    {adding && <VendorForm vendor={null} startName={nameFrom(text)} onClose={() => setAdding(false)} onSaved={(v) => pickVendor(v.id, v.accountId)} />}
    </>
  )
}

function Transfer({ line, account, accounts, onDone }: FormProps) {
  const [other, setOther] = useState(0)
  const { run, dialog } = useSave((overrideReason) => {
    if (!other) throw new Error('Choose the other account.')
    return unwrap(api.POST('/api/bank/lines/{id}/transfer', { params: { path: { id: line.id } }, body: { otherAccountId: other, memo: '', overrideReason } }))
  }, () => onDone())
  const own = accounts.filter((a) => a.isActive && a.id !== account.id)
  const others = own.filter((a) => ['LongTermLiability', 'CurrentLiability', 'Equity', 'OtherCurrentAsset', 'FixedAsset'].includes(a.type) && !['UndepositedFunds', 'RetainedEarnings', 'OpeningBalanceEquity'].includes(a.role))
  return (
    <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); run.mutate() }}>
      <Field label={line.amount > 0 ? 'Where did it come from?' : 'Where did it go?'} hint="Paying a credit card, moving money to savings, and taking money out as an owner all go here.  None of them are expenses.">{(id) => (
        <select id={id} className="input max-w-sm" value={other} onChange={(e) => setOther(Number(e.target.value))}>
          <option value={0}>Choose an account</option>
          <optgroup label="Banks and cards">{own.filter(isPaidFrom).map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}</optgroup>
          <optgroup label="Owners, loans, and other">{others.map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}</optgroup>
        </select>
      )}</Field>
      <p className="text-slate-600 dark:text-slate-400">If you import the other account too, its side of this will be matched to the same transfer.</p>
      <ErrorNote error={run.error} />
      <Button type="submit" variant="primary" disabled={run.isPending}>Record transfer</Button>
      {dialog}
    </form>
  )
}

function Exclude({ line, onDone }: FormProps) {
  const save = useMutation({ mutationFn: () => unwrap(api.POST('/api/bank/lines/{id}/exclude', { params: { path: { id: line.id } } })), onSuccess: () => onDone() })
  return (
    <div className="space-y-3">
      <p>Only do this for a duplicate, or if you've recorded it another way.  Your books won't match your statement if you leave out something real.  For something personal, choose "Between my own accounts" and the account for money you take out, such as Shareholder Distributions or Owner's Draws.</p>
      <ErrorNote error={save.error} />
      <Button disabled={save.isPending} onClick={() => save.mutate()}>Leave it out</Button>
    </div>
  )
}
