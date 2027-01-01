import { useRef, useState } from 'react'
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useBlocker, useNavigate } from '@tanstack/react-router'
import type { ColumnDef } from '@tanstack/react-table'
import { api, unwrap, type Schemas } from '../api/client'
import { typeText } from '../bank'
import { EntryLink } from '../components/entry-link'
import { PageHeader } from '../components/help'
import { useClosedPeriod } from '../components/override'
import { EffectPreview } from '../components/preview'
import { DataTable } from '../components/table'
import { Button, Dialog, EmptyState, ErrorNote, Field, Loading } from '../components/ui'
import { formatDate, formatMoney, parseNumber, toCents, today } from '../format'
import { pageHelp } from '../help/pages'
import { loanQuery, loansQuery, splitQuery } from '../loans'
import { accountsQuery } from '../queries'
import { isPaidFrom, vendorsQuery } from '../spending'
import { VendorForm } from './vendors'

type Summary = Schemas['LoanSummary']
type Info = Schemas['LoanInfo']
type Accounts = Schemas['AccountInfo'][]
const muted = 'text-slate-600 dark:text-slate-400'
const costTypes = ['Expense', 'CostOfServices', 'OtherExpense']
const isOwed = (a: Accounts[0]) => (a.type === 'LongTermLiability' || a.type === 'CurrentLiability') && a.role === 'None'
const percent = (rate: number) => `${rate}%`

const columns: ColumnDef<Summary>[] = [
  { accessorKey: 'name', header: 'Name', cell: ({ row: { original: r } }) => <Link to="/loans/$id" params={{ id: String(r.id) }} className="font-medium text-emerald-800 underline underline-offset-2 dark:text-emerald-300">{r.name}</Link> },
  { accessorKey: 'lender', header: 'Lender' },
  { accessorKey: 'rate', header: 'Rate', meta: { right: true }, cell: ({ row: { original: r } }) => percent(r.rate) },
  { accessorKey: 'payment', header: 'Payment', meta: { right: true }, cell: ({ row: { original: r } }) => formatMoney(r.payment) },
  { id: 'due', header: 'Next due', accessorFn: (r) => r.nextDue ?? '', cell: ({ row: { original: r } }) => (r.nextDue ? formatDate(r.nextDue) : 'Paid off') },
  { accessorKey: 'owed', header: 'You owe', meta: { right: true }, cell: ({ row: { original: r } }) => formatMoney(r.owed) },
]

export function LoanList() {
  const page = useQuery(loansQuery)
  if (page.isPending) return <Loading />
  if (page.isError) return <ErrorNote error={page.error} />
  const { loans } = page.data
  return (
    <>
      <PageHeader title="Loans" plain="Money you borrowed, and how much of each payment is interest." help={pageHelp.loans} actions={<Link to="/loans/new"><Button variant="primary">Add a loan</Button></Link>} />
      {loans.length === 0
        ? <EmptyState title="No loans yet">If the business is paying back a loan, add it here once.  After that, each payment is split into interest and principal for you, and you can check the balance against the lender's statement.</EmptyState>
        : <DataTable data={loans} columns={columns} label="Loans" />}
    </>
  )
}

export function LoanNew() {
  const page = useQuery(loansQuery)
  const accounts = useQuery(accountsQuery)
  if (page.error ?? accounts.error) return <ErrorNote error={page.error ?? accounts.error} />
  if (!page.data || !accounts.data) return <Loading />
  return <Form accounts={accounts.data} input={{ name: '', accountId: null, interestAccountId: page.data.interestAccountId ?? 0, paidFromAccountId: accounts.data.find((a) => a.type === 'Bank' && a.isActive)?.id ?? 0, vendorId: null, payment: 0, rate: 0, interestBy: 'Monthly', nextDue: '', notes: '', version: 0 }} />
}

export function LoanEdit({ id }: { id: number }) {
  const loan = useQuery(loanQuery(id))
  const accounts = useQuery(accountsQuery)
  if (loan.error ?? accounts.error) return <ErrorNote error={loan.error ?? accounts.error} />
  if (!loan.data || !accounts.data) return <Loading />
  return <Form key={loan.data.input.version} id={id} accounts={accounts.data} input={loan.data.input} />
}

function AccountPick({ id, accounts, value, which, onPick }: { id: string; accounts: Accounts; value: number; which: (a: Accounts[0]) => boolean; onPick: (id: number) => void }) {
  return <select id={id} className="input" required value={value || ''} onChange={(e) => onPick(Number(e.target.value))}><option value="">Choose an account</option>{accounts.filter((a) => which(a) && (a.isActive || a.id === value)).map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}</select>
}

/** How the loan gets into the books: it's there already, or the money is recorded now. */
type Begin = 'already' | 'bank' | 'bought'

function Form({ id, input, accounts }: { id?: number; input: Schemas['LoanInput']; accounts: Accounts }) {
  const client = useQueryClient()
  const navigate = useNavigate()
  const vendors = useQuery(vendorsQuery)
  const closed = useClosedPeriod()
  const isNew = id === undefined
  const [form, setForm] = useState({ ...input, payment: input.payment ? input.payment.toFixed(2) : '', rate: isNew ? '' : String(input.rate) })
  const [begin, setBegin] = useState<Begin>('already')
  const [start, setStart] = useState({ date: '', amount: '', accountId: 0 })
  const [adding, setAdding] = useState(false)
  const dirty = useRef(false)
  useBlocker({ shouldBlockFn: () => dirty.current && !window.confirm('Leave without saving this loan?'), enableBeforeUnload: () => dirty.current })
  const change = (patch: Partial<typeof form>) => { dirty.current = true; save.reset(); setForm({ ...form, ...patch }) }
  const changeStart = (patch: Partial<typeof start>) => { dirty.current = true; save.reset(); setStart({ ...start, ...patch }) }
  const save = useMutation({
    mutationFn: async () => {
      const [payment, rate, amount] = [parseNumber(form.payment), parseNumber(form.rate), begin === 'already' ? 0 : parseNumber(start.amount)]
      if ([payment, rate, amount].some(Number.isNaN)) throw new Error("An amount isn't a number.  Use digits, such as 450.00.")
      const body = { ...form, payment, rate, start: isNew && begin !== 'already' ? { date: start.date, amount, accountId: start.accountId } : null }
      let saved: Info | undefined
      await closed.run(async (overrideReason) => { saved = await unwrap(isNew ? api.POST('/api/loans', { body: { ...body, overrideReason } }) : api.PUT('/api/loans/{id}', { params: { path: { id } }, body })) },
        async () => { dirty.current = false; await navigate({ to: '/loans/$id', params: { id: String(saved!.summary.id) } }); void client.invalidateQueries() })
    },
  })
  const owed = accounts.find((a) => a.id === form.accountId)
  return (
    <>
      <PageHeader title={isNew ? 'Add a loan' : 'Edit loan'} plain="Most of this is on the lender's statement or your loan papers." help={pageHelp.loans} />
      <form className="space-y-5" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <section className="card grid gap-4 sm:grid-cols-2" aria-label="Details">
          <Field label="Name" hint="Such as Van loan.">{(f) => <input id={f} className="input" required maxLength={100} value={form.name} onChange={(e) => change({ name: e.target.value })} />}</Field>
          <Field label="Lender (optional)">{(f) => (
            <div className="flex gap-2">
              <select id={f} className="input min-w-0" value={form.vendorId ?? 0} onChange={(e) => change({ vendorId: Number(e.target.value) || null })}><option value={0}>No vendor</option>{vendors.data?.filter((v) => v.isActive || v.id === form.vendorId).map((v) => <option key={v.id} value={v.id}>{v.name}</option>)}</select>
              <Button aria-label="Add a lender" onClick={() => setAdding(true)}>Add</Button>
            </div>
          )}</Field>
          <Field label="Usual payment" hint="What you pay each month, interest included.">{(f) => <input id={f} className="input text-right" inputMode="decimal" required value={form.payment} onChange={(e) => change({ payment: e.target.value })} />}</Field>
          <Field label="Yearly interest rate" hint="A percentage, such as 6.75.  Enter 0 if there's no interest.">{(f) => <input id={f} className="input text-right" inputMode="decimal" required value={form.rate} onChange={(e) => change({ rate: e.target.value })} />}</Field>
          <Field label="Next payment due" hint="Later ones are due on the same day of each month.">{(f) => <input id={f} className="input" type="date" required value={form.nextDue} onChange={(e) => change({ nextDue: e.target.value })} />}</Field>
          <Field label="Paid from">{(f) => <AccountPick id={f} accounts={accounts} value={form.paidFromAccountId} which={isPaidFrom} onPick={(v) => change({ paidFromAccountId: v })} />}</Field>
        </section>
        <fieldset className="card space-y-3 text-sm">
          <legend className="sr-only">How the lender works out interest</legend>
          <h2 className="text-base font-semibold">How the lender works out interest</h2>
          <label className="flex items-start gap-2"><input className="mt-1" type="radio" name="by" checked={form.interestBy === 'Monthly'} onChange={() => change({ interestBy: 'Monthly' })} /><span><b>By the month.</b>  The same whatever day you pay.  Choose this if you aren't sure.</span></label>
          <label className="flex items-start gap-2"><input className="mt-1" type="radio" name="by" checked={form.interestBy === 'Daily'} onChange={() => change({ interestBy: 'Daily' })} /><span><b>By the day.</b>  Common for car loans and lines of credit.  The papers may say "simple interest."</span></label>
          <p className={muted}>This only suggests an amount.  You can type what the statement says for any payment.</p>
        </fieldset>
        {isNew && <fieldset className="card space-y-3 text-sm">
          <legend className="sr-only">Is it in your books yet?</legend>
          <h2 className="text-base font-semibold">Is it in your books yet?</h2>
          {([['already', <><b>Yes, or I'll record it myself.</b>  Choose the account it's in below.</>], ['bank', <><b>No, and the money went to my bank account.</b></>], ['bought', <><b>No, and it paid for something directly</b>, such as a vehicle.</>]] as const).map(([key, label]) => (
            <label key={key} className="flex items-start gap-2"><input className="mt-1" type="radio" name="begin" checked={begin === key} onChange={() => { dirty.current = true; setBegin(key); setStart({ ...start, accountId: 0 }) }} /><span>{label}</span></label>
          ))}
          {begin !== 'already' && <div className="ml-6 grid gap-4 sm:grid-cols-2">
            <Field label="Date you borrowed it">{(f) => <input id={f} className="input" type="date" required value={start.date} onChange={(e) => changeStart({ date: e.target.value })} />}</Field>
            <Field label="Amount borrowed">{(f) => <input id={f} className="input text-right" inputMode="decimal" required value={start.amount} onChange={(e) => changeStart({ amount: e.target.value })} />}</Field>
            <Field label={begin === 'bank' ? 'Bank account it went to' : 'Account for what it bought'}>{(f) => <AccountPick id={f} accounts={accounts} value={start.accountId} which={(a) => (begin === 'bank' ? a.type === 'Bank' : a.type === 'FixedAsset' && !a.name.toLowerCase().includes('accumulated'))} onPick={(v) => changeStart({ accountId: v })} />}</Field>
            <p className={`sm:col-span-2 ${muted}`}>Borrowed money isn't income, so this doesn't change your profit.</p>
          </div>}
        </fieldset>}
        <section className="card grid gap-4 sm:grid-cols-2" aria-label="Accounts used, and notes">
          <Field label="What you owe is kept in" hint={owed ? 'It has to hold only this loan, so its balance can be compared with the lender\'s.' : 'A new account gets the loan\'s name.'}>{(f) => (
            <select id={f} className="input" value={form.accountId ?? 0} onChange={(e) => change({ accountId: Number(e.target.value) || null })}>
              {isNew && <option value={0}>A new account for this loan</option>}
              {accounts.filter((a) => isOwed(a) && (a.isActive || a.id === form.accountId)).map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}
            </select>
          )}</Field>
          <Field label="Interest goes to">{(f) => <AccountPick id={f} accounts={accounts} value={form.interestAccountId} which={(a) => costTypes.includes(a.type)} onPick={(v) => change({ interestAccountId: v })} />}</Field>
          <Field label="Notes (optional)" hint="Such as the loan number's last four digits.">{(f) => <textarea id={f} className="input" rows={2} maxLength={2000} value={form.notes} onChange={(e) => change({ notes: e.target.value })} />}</Field>
        </section>
        <ErrorNote error={save.error ?? vendors.error} />
        <div className="flex justify-end gap-2">
          <Button onClick={() => void navigate(isNew ? { to: '/loans' } : { to: '/loans/$id', params: { id: String(id) } })}>Cancel</Button>
          <Button type="submit" variant="primary" disabled={save.isPending}>Save</Button>
        </div>
      </form>
      {closed.dialog}
      {adding && <VendorForm vendor={null} onClose={() => setAdding(false)} onSaved={(v) => change({ vendorId: v.id })} />}
    </>
  )
}

export function LoanView({ id }: { id: number }) {
  const loan = useQuery(loanQuery(id))
  const client = useQueryClient()
  const navigate = useNavigate()
  const [open, setOpen] = useState<'pay' | 'compare'>()
  const remove = useMutation({ mutationFn: () => unwrap(api.DELETE('/api/loans/{id}', { params: { path: { id } } })), onSuccess: async () => { await navigate({ to: '/loans' }); void client.invalidateQueries({ queryKey: ['loans'], exact: true }) } })
  if (loan.isPending) return <Loading />
  if (loan.isError) return <><ErrorNote error={loan.error} /><Link to="/loans" className="underline">All loans</Link></>
  const { summary: s, input, entries, accountName, paymentsLeft, interestLeft, interestThisYear } = loan.data
  const row = (label: string, value: string, strong = false) => <div className="contents"><dt className={strong ? 'font-semibold' : ''}>{label}</dt><dd className={`text-right tabular-nums ${strong ? 'font-semibold' : ''}`}>{value}</dd></div>
  const missing = entries.filter((e) => e.needsInterest)
  return (
    <>
      <Link to="/loans" className="text-sm underline underline-offset-2">All loans</Link>
      <header className="flex flex-wrap items-center gap-3">
        <h1 className="text-2xl font-semibold wrap-anywhere">{s.name}</h1>
        <div className="ml-auto flex flex-wrap gap-2">
          <Button disabled={remove.isPending} onClick={() => { if (window.confirm(`Take ${s.name} off this list?  Everything you've recorded stays in your books.`)) remove.mutate() }}>Delete</Button>
          <Link to="/loans/$id/edit" params={{ id: String(id) }}><Button>Edit</Button></Link>
          <Button onClick={() => setOpen('compare')}>Compare with a statement</Button>
          <Button variant="primary" disabled={s.owed <= 0} onClick={() => setOpen('pay')}>Record a payment</Button>
        </div>
      </header>
      <ErrorNote error={remove.error} />
      <div className="grid items-start gap-4 lg:grid-cols-2">
        <section className="card space-y-3 text-sm" aria-label="Where it stands">
          <h2 className="text-base font-semibold">Where it stands</h2>
          <dl className="grid grid-cols-[1fr_auto] gap-y-1">
            {row('You owe', formatMoney(s.owed), true)}
            {row('Usual payment', formatMoney(s.payment))}
            {row('Yearly rate', percent(s.rate))}
            {s.nextDue && row('Next due', formatDate(s.nextDue))}
            {row('Interest paid this year', formatMoney(interestThisYear))}
          </dl>
          {s.owed === 0 && entries.length > 0 ? <p>It's paid off.</p>
            : s.owed < 0 ? <p className="text-amber-800 dark:text-amber-300">Your books show that you've paid back more than you borrowed.  Check when the loan started, and for a payment recorded twice.</p>
            : entries.length === 0 ? <p>Nothing has been borrowed yet, according to your books.  Record the money arriving, or enter what you owe in <Link to="/start" className="underline">starting balances</Link>, using the account {accountName}.</p>
            : paymentsLeft === null ? <p className="text-amber-800 dark:text-amber-300">At this payment and rate, the loan would never be paid off.  Check both.</p>
            : <p>At this rate, {paymentsLeft === 1 ? 'one more payment pays' : `${paymentsLeft} more payments pay`} it off in {new Date(`${s.paidOff}T00:00`).toLocaleDateString('en-US', { month: 'long', year: 'numeric' })}, with about {formatMoney(interestLeft!)} more in interest.</p>}
          {input.notes && <p className="whitespace-pre-line">{input.notes}</p>}
        </section>
        <section className="card space-y-3 text-sm" aria-label="The lender's statement">
          <h2 className="text-base font-semibold">The lender's statement</h2>
          {s.check ? <Checked id={id} check={s.check} version={input.version ?? 0} payment={s.payment} /> : <p className={muted}>When a statement comes, compare what it says you owe with your books.  That shows whether the interest was split right, and whether a payment is missing.</p>}
        </section>
      </div>
      {missing.length > 0 && <p className="rounded-md border border-amber-300 bg-amber-50 px-3 py-2 text-sm text-amber-900 dark:border-amber-900 dark:bg-amber-950 dark:text-amber-200">{missing.length === 1 ? 'One payment has' : `${missing.length} payments have`} no interest, so your costs are too low and the loan looks smaller than it is.  They're marked below.  Edit each one and split it, or compare your books with the statement to fix them all at once.</p>}
      {entries.length > 0 && (
        <section className="card relative overflow-x-auto p-0 text-sm" aria-label="Payments and other changes">
          <table className="w-full">
            <thead><tr className={`border-b border-slate-200 text-left dark:border-slate-800 ${muted}`}><th className="px-4 py-2 font-medium">Date</th><th className="px-4 py-2 font-medium">What</th><th className="px-4 py-2 text-right font-medium">Interest</th><th className="px-4 py-2 text-right font-medium">Change to what you owe</th><th className="px-4 py-2 text-right font-medium">You owe</th></tr></thead>
            <tbody className="divide-y divide-slate-100 dark:divide-slate-800">{[...entries].reverse().map((e) => (
              <tr key={e.id}>
                <td className="px-4 py-2 whitespace-nowrap">{formatDate(e.date)}</td>
                <td className="px-4 py-2 wrap-anywhere"><EntryLink type={e.type} id={e.id}>{e.description || typeText[e.type]}</EntryLink>{e.needsInterest && <span className="ml-2 font-medium text-amber-800 dark:text-amber-300">No interest</span>}</td>
                <td className="px-4 py-2 text-right tabular-nums">{e.interest ? formatMoney(e.interest) : ''}</td>
                <td className="px-4 py-2 text-right tabular-nums">{formatMoney(e.change)}</td>
                <td className="px-4 py-2 text-right tabular-nums">{formatMoney(e.owed)}</td>
              </tr>
            ))}</tbody>
          </table>
        </section>
      )}
      {open === 'pay' && <PayDialog loan={loan.data} onClose={() => setOpen(undefined)} />}
      {open === 'compare' && <CompareDialog loan={loan.data} onClose={() => setOpen(undefined)} />}
    </>
  )
}

function Checked({ id, check: c, version, payment }: { id: number; check: Schemas['LoanCheck']; version: number; payment: number }) {
  const client = useQueryClient()
  const closed = useClosedPeriod()
  const fix = useMutation({ mutationFn: () => closed.run((overrideReason) => unwrap(api.POST('/api/loans/{id}/correct', { params: { path: { id } }, body: { version, overrideReason } })), () => client.invalidateQueries()) })
  const [gap, more] = [Math.abs(c.difference), c.difference > 0]
  const isBig = toCents(gap) * 2 >= toCents(payment)
  return (
    <>
      <dl className="grid grid-cols-[1fr_auto] gap-y-1">
        <dt>The lender said you owed, {formatDate(c.date)}</dt><dd className="text-right tabular-nums">{formatMoney(c.theirs)}</dd>
        <dt>Your books, the same day</dt><dd className="text-right tabular-nums">{formatMoney(c.yours)}</dd>
      </dl>
      {c.difference === 0 ? <p className="font-medium text-emerald-800 dark:text-emerald-300">They agree.</p> : <>
        <p className="font-medium">You owe {formatMoney(gap)} {more ? 'more' : 'less'} than your books show.</p>
        {isBig
          ? <p>That's too much to be rounding.  First look for a payment that's {more ? 'recorded twice, or has no interest in it' : 'missing'}, or one the lender hadn't counted yet.</p>
          : <p>A small difference usually means that the lender worked out the interest a little differently.</p>}
        <p>If the lender's right, the difference can go to interest.  That {more ? `adds ${formatMoney(gap)} to your costs` : `lowers your costs by ${formatMoney(gap)}`}, and your books will agree with the statement.</p>
        <Button variant={isBig ? 'secondary' : 'primary'} disabled={fix.isPending} onClick={() => { if (!isBig || window.confirm(`Put ${formatMoney(gap)} ${more ? 'into' : 'back from'} interest?  Only do this once you know no payment is ${more ? 'recorded twice' : 'missing'}.`)) fix.mutate() }}>Put the difference in interest</Button>
      </>}
      <ErrorNote error={fix.error} />
      {closed.dialog}
    </>
  )
}

function PayDialog({ loan, onClose }: { loan: Info; onClose: () => void }) {
  const client = useQueryClient()
  const closed = useClosedPeriod()
  const accounts = useQuery(accountsQuery)
  const { summary: s, input } = loan
  const [form, setForm] = useState({ date: s.nextDue && s.nextDue < today() ? s.nextDue : today(), amount: s.payment.toFixed(2), from: input.paidFromAccountId, reference: '' })
  /** What was typed for the interest.  Until then, it follows the suggestion. */
  const [typed, setTyped] = useState<string>()
  const amount = form.amount.trim() ? parseNumber(form.amount) : 0
  const split = useQuery({ ...splitQuery(s.id, form.date, Number.isNaN(amount) ? 0 : amount), placeholderData: keepPreviousData })
  const interest = typed === undefined ? split.data?.interest ?? 0 : typed.trim() ? parseNumber(typed) : 0
  const bad = Number.isNaN(amount) || Number.isNaN(interest)
  const body = (overrideReason: string | null) => ({ date: form.date, paidFromAccountId: form.from, amount, interest, reference: form.reference, memo: '', overrideReason })
  const settled = !bad && amount > 0 && form.date !== '' && !!split.data && !split.isPlaceholderData
  const preview = useQuery({ queryKey: ['loans', s.id, 'preview', form, interest], queryFn: () => unwrap(api.POST('/api/loans/{id}/payments/preview', { params: { path: { id: s.id } }, body: body(null) })), enabled: settled, retry: false, gcTime: 0 })
  const save = useMutation({
    mutationFn: async () => {
      if (bad) throw new Error("An amount isn't a number.  Use digits, such as 450.00.")
      if (!settled) throw new Error('Wait a moment for the interest to be worked out.')
      await closed.run((reason) => unwrap(api.POST('/api/loans/{id}/payments', { params: { path: { id: s.id } }, body: body(reason) })), () => { void client.invalidateQueries(); onClose() })
    },
  })
  const change = (patch: Partial<typeof form>) => { save.reset(); setForm({ ...form, ...patch }) }
  return (
    <Dialog title={`Payment on ${s.name}`} onClose={onClose}>
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="Date paid">{(f) => <input id={f} className="input" type="date" required value={form.date} onChange={(e) => change({ date: e.target.value })} />}</Field>
          <Field label="Paid from">{(f) => <select id={f} className="input" value={form.from} onChange={(e) => change({ from: Number(e.target.value) })}>{accounts.data?.filter((a) => isPaidFrom(a) && (a.isActive || a.id === form.from)).map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}</select>}</Field>
          <Field label="Amount">{(f) => <input id={f} className="input text-right" inputMode="decimal" required value={form.amount} onChange={(e) => change({ amount: e.target.value })} />}</Field>
          <Field label="Part that's interest" hint="Use the statement's amount if it's different.">{(f) => <input id={f} className="input text-right" inputMode="decimal" value={typed ?? (split.data ? split.data.interest.toFixed(2) : '')} onChange={(e) => { save.reset(); setTyped(e.target.value) }} />}</Field>
          <Field label="Reference (optional)" hint="Such as a check number.">{(f) => <input id={f} className="input" maxLength={40} value={form.reference} onChange={(e) => change({ reference: e.target.value })} />}</Field>
        </div>
        {split.data?.recent && <p className="rounded-md border border-amber-300 bg-amber-50 px-3 py-2 text-sm text-amber-900 dark:border-amber-900 dark:bg-amber-950 dark:text-amber-200">You already have a payment on {formatDate(split.data.recent)}.  Make sure this isn't the same one.</p>}
        {split.data && !bad && amount > split.data.payoff && split.data.owed > 0 && <p className="text-sm">About {formatMoney(split.data.payoff)} would pay it off.</p>}
        {settled && preview.data && !preview.error && <EffectPreview lines={preview.data} note={`After this, you'd owe ${formatMoney((toCents(split.data!.owed) - toCents(amount) + toCents(interest)) / 100)}.  Only the interest is a cost.  The rest pays back what you borrowed.`} />}
        <ErrorNote error={save.error ?? split.error ?? preview.error ?? accounts.error} />
        <div className="flex justify-end gap-2"><Button onClick={onClose}>Cancel</Button><Button type="submit" variant="primary" disabled={save.isPending}>Record payment</Button></div>
      </form>
      {closed.dialog}
    </Dialog>
  )
}

function CompareDialog({ loan, onClose }: { loan: Info; onClose: () => void }) {
  const client = useQueryClient()
  const [form, setForm] = useState({ date: '', owed: '' })
  const save = useMutation({
    mutationFn: () => {
      const owed = parseNumber(form.owed)
      if (Number.isNaN(owed)) throw new Error("The amount isn't a number.  Use digits, such as 18250.00.")
      return unwrap(api.POST('/api/loans/{id}/statement', { params: { path: { id: loan.summary.id } }, body: { date: form.date, owed, version: loan.input.version ?? 0 } }))
    },
    onSuccess: () => { void client.invalidateQueries({ queryKey: ['loans'] }); onClose() },
  })
  return (
    <Dialog title="Compare with a statement" onClose={onClose}>
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <p className="text-sm">Use the principal balance, which is what's left of the money you borrowed.  The payoff amount is higher, because it adds interest up to the day you'd pay.</p>
        <Field label="Statement date">{(f) => <input id={f} className="input" type="date" required max={today()} value={form.date} onChange={(e) => setForm({ ...form, date: e.target.value })} />}</Field>
        <Field label="What it says you still owe">{(f) => <input id={f} className="input text-right" inputMode="decimal" required value={form.owed} onChange={(e) => setForm({ ...form, owed: e.target.value })} />}</Field>
        <p className={`text-sm ${muted}`}>Comparing doesn't change your books.</p>
        <ErrorNote error={save.error} />
        <div className="flex justify-end gap-2"><Button onClick={onClose}>Cancel</Button><Button type="submit" variant="primary" disabled={save.isPending}>Compare</Button></div>
      </form>
    </Dialog>
  )
}
