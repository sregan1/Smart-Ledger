import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { api, unwrap, type Schemas } from '../api/client'
import { bankAccountsQuery, bankLinesQuery, bankRulesQuery, typeText, type BankAccount, type BankLine, type LineStatus } from '../bank'
import { BankImport } from '../components/bank-import'
import { LineChoices } from '../components/bank-line'
import { PageHeader, Tip } from '../components/help'
import { useClosedPeriod } from '../components/override'
import { Pill } from '../components/status'
import { Button, EmptyState, ErrorNote, Loading, SuccessNote } from '../components/ui'
import { formatDate, formatDateTime, formatMoney, toCents } from '../format'
import { pageHelp } from '../help/pages'
import { accountsQuery } from '../queries'

const tabs: { status: LineStatus; label: string; empty: string }[] = [
  { status: 'ToReview', label: 'To review', empty: 'Nothing to review.' },
  { status: 'Matched', label: 'Done', empty: 'Nothing here yet.  Lines you match or add will show here.' },
  { status: 'Excluded', label: 'Left out', empty: 'You haven\'t left anything out.' },
]

export function Bank() {
  const accounts = useQuery(bankAccountsQuery)
  const [chosen, setChosen] = useState<number>()
  const [status, setStatus] = useState<LineStatus>('ToReview')
  const [importing, setImporting] = useState(false)
  const account = accounts.data?.find((a) => a.id === chosen) ?? accounts.data?.find((a) => a.toReview > 0) ?? accounts.data?.[0]
  const start = <Button variant="primary" onClick={() => setImporting(true)}>Import bank file</Button>
  return (
    <>
      <PageHeader title="Bank activity" plain="What your bank says happened, checked against your books." help={pageHelp.bank}
        actions={<><Link to="/bank/connection"><Button>Bank connection</Button></Link><Link to="/bank/rules"><Button>Rules</Button></Link>{account && start}</>} />
      <ErrorNote error={accounts.error} />
      {accounts.isPending && <Loading />}
      {accounts.data && !account && <EmptyState title="No bank accounts" action={<Link to="/accounts"><Button>Chart of accounts</Button></Link>}>Add a bank account or credit card to your chart of accounts first.</EmptyState>}
      {account && <>
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
          {accounts.data!.map((a) => <AccountCard key={a.id} account={a} selected={a.id === account.id} onSelect={() => { setChosen(a.id); setStatus('ToReview') }} />)}
        </div>
        {account.connectionProblem && <p className="rounded-md border border-amber-300 bg-amber-50 px-3 py-2 text-sm text-amber-900 dark:border-amber-900 dark:bg-amber-950 dark:text-amber-200">{account.connectionProblem}  <Link to="/bank/connection" className="underline underline-offset-2">Bank connection</Link></p>}
        {account.lastImport === null && !account.isConnected ? (
          <EmptyState title={`Nothing imported for ${account.name}`} action={start}>Sign in to your bank's website, download your activity as a QFX, QBO, OFX, or CSV file, and import it here.  Or set up the bank connection, and it arrives by itself.  Nothing changes in your books until you review it.</EmptyState>
        ) : <>
          <div role="group" aria-label="Show" className="flex gap-2">{tabs.map((t) => (
            <Button key={t.status} variant={t.status === status ? 'primary' : 'secondary'} aria-pressed={t.status === status} onClick={() => setStatus(t.status)}>{t.label}{t.status === 'ToReview' && account.toReview > 0 && ` (${account.toReview})`}</Button>
          ))}</div>
          <Lines key={`${account.id} ${status}`} account={account} status={status} />
        </>}
        {importing && <BankImport account={account} onClose={() => setImporting(false)} onDone={() => { setChosen(account.id); setStatus('ToReview') }} />}
      </>}
    </>
  )
}

function AccountCard({ account: a, selected, onSelect }: { account: BankAccount; selected: boolean; onSelect: () => void }) {
  return (
    <button type="button" aria-pressed={selected} onClick={onSelect} className={`card space-y-1 p-4 text-left text-sm ${selected ? 'border-emerald-600 ring-1 ring-emerald-600 dark:border-emerald-500' : ''}`}>
      <span className="flex justify-between gap-2 font-semibold"><span>{a.name}</span>{a.toReview > 0 && <span className="rounded-full bg-amber-100 px-2 text-xs leading-5 whitespace-nowrap text-amber-900 dark:bg-amber-950 dark:text-amber-200">{a.toReview} to review</span>}</span>
      <span className="flex justify-between gap-2"><span>{a.isCard ? 'You owe, in your books' : 'In your books'}</span><span className="tabular-nums">{formatMoney(a.bookBalance)}</span></span>
      {a.bankBalance !== null && <span className="flex justify-between gap-2"><span>At the bank, {formatDate(a.bankBalanceDate!)}</span><span className="tabular-nums">{formatMoney(a.bankBalance)}</span></span>}
      <span className="block text-xs text-slate-500 dark:text-slate-400">{a.isConnected ? `Connected${a.lastImport ? `, last new lines ${formatDateTime(a.lastImport)}` : ''}` : a.lastImport ? `Last import ${formatDateTime(a.lastImport)}` : 'Nothing imported yet'}</span>
    </button>
  )
}

function Lines({ account, status }: { account: BankAccount; status: LineStatus }) {
  const client = useQueryClient()
  const lines = useQuery(bankLinesQuery(account.id, status))
  const accounts = useQuery(accountsQuery)
  const [open, setOpen] = useState<number>()
  const [note, setNote] = useState<React.ReactNode>(null)
  const closed = useClosedPeriod()
  const refresh = () => client.invalidateQueries()
  const ready = (lines.data ?? []).filter((l) => (l.suggestion === 'Match' || l.suggestion === 'Category' || (l.expected && toCents(l.expected.expected) === toCents(-l.amount))) && !l.warning)
  const accept = useMutation({
    mutationFn: (lineIds: number[]) => unwrap(api.POST('/api/bank/accounts/{id}/accept', { params: { path: { id: account.id } }, body: { lineIds } })), onSettled: refresh,
  })
  const expected = useMutation({ mutationFn: (l: BankLine) => { setNote(null); return closed.run((overrideReason) => unwrap(api.POST('/api/bank/lines/{id}/expected', { params: { path: { id: l.id } }, body: { overrideReason } })), () => { accept.reset(); void refresh() }) } })
  const undo = useMutation({
    mutationFn: (l: BankLine) => { setNote(null); return closed.run((overrideReason) => unwrap(api.POST('/api/bank/lines/{id}/undo', { params: { path: { id: l.id } }, body: { overrideReason } })), () => { void refresh(); if (l.addedByRule) setNote(<>That line is back under To review, and will wait for you.  The rule for "{l.addedByRule}" is still on.  <Link className="font-semibold underline" to="/bank/rules">Change it</Link></>) }) },
  })
  if (lines.isPending || accounts.isPending) return <Loading />
  if (lines.isError) return <ErrorNote error={lines.error} />
  const nameOf = (id: number | null) => accounts.data?.find((a) => a.id === id)?.name ?? ''
  return (
    <div className="space-y-3">
      <ErrorNote error={accept.error ?? expected.error ?? undo.error} />
      {note && <SuccessNote>{note}</SuccessNote>}
      {accept.data && accept.data.done > 0 && <SuccessNote>{accept.data.done === 1 ? 'One line is' : `${accept.data.done} lines are`} done.</SuccessNote>}
      {accept.data && accept.data.problems.length > 0 && <ErrorNote error={accept.data.problems.join('  ')} />}
      {status === 'ToReview' && ready.length > 1 && (
        <div className="card flex flex-wrap items-center gap-3 p-4 text-sm">
          <p className="mr-auto">{ready.length} lines have a suggestion.  Look them over first.</p>
          <Button variant="primary" disabled={accept.isPending} onClick={() => accept.mutate(ready.map((l) => l.id))}>Accept all {ready.length}</Button>
        </div>
      )}
      {lines.data.length === 0 ? <p className="card text-sm text-slate-600 dark:text-slate-400">{tabs.find((t) => t.status === status)!.empty}</p> : (
        <ul className="card divide-y divide-slate-100 p-0 text-sm dark:divide-slate-800" aria-label="Bank lines">
          {lines.data.map((l) => (
            <li key={l.id} className="space-y-3 px-4 py-3">
              <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
                <span className="w-24 whitespace-nowrap text-slate-600 dark:text-slate-400">{formatDate(l.date)}</span>
                <div className="min-w-40 flex-1">
                  <p className="font-medium wrap-anywhere">{l.description}{l.checkNumber && ` · Check ${l.checkNumber}`}{l.addedByRule && <span className="ml-2"><Pill tone="info">Automatic</Pill></span>}</p>
                  <p className="text-slate-600 dark:text-slate-400">{explain(l, nameOf)}</p>
                </div>
                <span className={`ml-auto font-medium whitespace-nowrap tabular-nums ${l.amount > 0 ? 'text-emerald-700 dark:text-emerald-400' : ''}`}>{l.amount > 0 && '+'}{formatMoney(l.amount)}</span>
                <span className="flex w-full justify-end gap-1 sm:w-52">
                  {status !== 'ToReview' ? <Button variant="ghost" disabled={undo.isPending} onClick={() => { if (!l.wasAdded || l.addedByRule || window.confirm(`This will void the ${typeText[l.transactionType!].toLowerCase()} made from this line, and put the line back to review.`)) undo.mutate(l) }}>Undo</Button> : <>
                    {(l.suggestion === 'Match' || l.suggestion === 'Category') && open !== l.id && <Button variant="primary" disabled={accept.isPending} onClick={() => { setNote(null); accept.mutate([l.id]) }}>{l.suggestion === 'Match' ? 'Match' : 'Add'}</Button>}
                    {l.expected?.canRecord && open !== l.id && <Button variant="primary" disabled={expected.isPending} onClick={() => expected.mutate(l)}>Add</Button>}
                    <Button variant={l.suggestion === 'None' || l.suggestion === 'Payment' || l.suggestion === 'Bill' || l.suggestion === 'Loan' || l.expected?.canRecord === false ? 'secondary' : 'ghost'} aria-expanded={open === l.id} onClick={() => setOpen(open === l.id ? undefined : l.id)}>{open === l.id ? 'Close' : l.suggestion === 'None' ? 'Choose' : l.suggestion === 'Payment' || l.suggestion === 'Bill' || l.suggestion === 'Loan' ? 'Record payment' : l.expected?.canRecord === false ? 'Split it' : 'Other'}</Button>
                  </>}
                </span>
              </div>
              {l.warning && <p className="rounded-md border border-amber-300 bg-amber-50 px-3 py-2 text-amber-900 dark:border-amber-900 dark:bg-amber-950 dark:text-amber-200">{l.warning}</p>}
              {open === l.id && <LineChoices line={l} account={account} accounts={accounts.data ?? []} waiting={lines.data} onDone={(others) => { setOpen(undefined); accept.reset(); setNote(others ? `Done.  Your new rule added ${others === 1 ? 'one more line' : `${others} more lines`} like it.  Find ${others === 1 ? 'it' : 'them'} under Done, marked Automatic.` : null); void refresh() }} />}
            </li>
          ))}
        </ul>
      )}
      {closed.dialog}
    </div>
  )
}

const describe = (m: Schemas['BankCandidate']) => `${typeText[m.type]}${m.number && ` ${m.number}`} on ${formatDate(m.date)}${m.description && `: ${m.description}`}`

function explain(l: BankLine, nameOf: (id: number | null) => string) {
  if (l.status === 'Excluded') return 'Left out of your books'
  if (l.addedByRule) return `Added as ${typeText[l.transactionType!].toLowerCase()} by your rule for "${l.addedByRule}"`
  if (l.status === 'Matched') return `${l.wasAdded ? 'Added as' : 'Matched to'} ${typeText[l.transactionType!].toLowerCase()}`
  if (l.suggestion === 'Match') return `Already in your books: ${describe(l.matches[0])}`
  if (l.suggestion === 'Payment') return `Same amount as invoice ${l.invoices[0].number}, ${l.invoices[0].customerName}`
  if (l.suggestion === 'Bill') return l.bills!.length > 1 ? `Same amount as ${l.bills!.length} unpaid bills from ${l.bills![0].vendorName}` : `Same amount as ${`bill ${l.bills![0].number}`.trim()} from ${l.bills![0].vendorName}, due ${formatDate(l.bills![0].dueDate)}`
  if (l.loan && l.suggestion === 'Loan') return `Looks like a payment on ${l.loan.name}.  Part of it is interest${l.waiting ? ', so your rule left it for you' : ''}`
  if (l.expected) return `${l.expected.name}, due ${formatDate(l.expected.date)}${toCents(l.expected.expected) === toCents(-l.amount) ? '' : `.  It's usually ${formatMoney(l.expected.expected)}`}${l.expected.canRecord ? '' : ', so choose how to split it'}`
  if (l.because) return `${l.because}, so it pays ${nameOf(l.categoryId)}`
  if (l.suggestion === 'Category') return `Suggested by a rule: ${nameOf(l.categoryId)}${l.waiting ? `.  Not added automatically: ${l.waiting}` : l.isAutomatic && !l.warning ? '.  Your rule couldn\'t add this.  Choose Add to see why.' : ''}`
  return 'Not in your books yet'
}

export function BankRules() {
  const client = useQueryClient()
  const rules = useQuery(bankRulesQuery)
  const automatic = useMutation({ mutationFn: (r: Schemas['BankRuleInfo']) => unwrap(api.PUT('/api/bank/rules/{id}/automatic', { params: { path: { id: r.id } }, body: { automatic: !r.isAutomatic } })), onSuccess: () => client.invalidateQueries() })
  const remove = useMutation({ mutationFn: (id: number) => unwrap(api.DELETE('/api/bank/rules/{id}', { params: { path: { id } } })), onSuccess: () => client.invalidateQueries() })
  return (
    <>
      <Link to="/bank" className="text-sm underline underline-offset-2">Bank activity</Link>
      <PageHeader title="Bank rules" term="Bank rule" plain="What to do when a line from your bank contains certain words." help={pageHelp.bank} />
      <ErrorNote error={rules.error ?? remove.error ?? automatic.error} />
      {!!automatic.data?.others && <SuccessNote>That added {automatic.data.others === 1 ? 'one line that was' : `${automatic.data.others} lines that were`} waiting.  Find them in Bank activity, under Done.</SuccessNote>}
      {rules.isPending ? <Loading /> : rules.data?.length === 0
        ? <EmptyState title="No rules yet">When you add a bank line, choose "Suggest this next time" or "Add lines like this automatically" to make a rule.  To change a rule, do the same again with the same words.</EmptyState>
        : <ul className="card divide-y divide-slate-100 p-0 text-sm dark:divide-slate-800">{rules.data?.map((r) => (
          <li key={r.id} className="flex flex-wrap items-center gap-3 px-4 py-2">
            <span>{r.moneyIn ? 'Money in' : 'Money out'} containing <b>{r.text}</b></span>
            <span className="text-slate-600 dark:text-slate-400">{r.accountName}{r.vendorName && `, ${r.vendorName}`}</span>
            <label className="ml-auto flex items-center gap-2"><input type="checkbox" aria-label={`Add lines with ${r.text} automatically`} checked={r.isAutomatic} disabled={automatic.isPending} onChange={() => automatic.mutate(r)} /> Automatic<Tip>Adds matching lines by itself, without waiting for you.  Anything doubtful still waits.</Tip></label>
            <Button variant="ghost" aria-label={`Remove the rule for ${r.text}`} disabled={remove.isPending} onClick={() => remove.mutate(r.id)}>Remove</Button>
          </li>
        ))}</ul>}
    </>
  )
}
