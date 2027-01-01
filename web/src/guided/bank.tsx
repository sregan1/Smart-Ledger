import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { api, unwrap } from '../api/client'
import { bankAccountsQuery, bankLinesQuery, typeText, type BankAccount, type BankLine } from '../bank'
import { BankImport } from '../components/bank-import'
import { LineChoices } from '../components/bank-line'
import { Button, EmptyState, ErrorNote, Loading, SuccessNote } from '../components/ui'
import { formatDate, formatDateTime, formatMoney } from '../format'
import { accountsQuery } from '../queries'
import { Answers, Caution, Finished, Step } from './frame'
import { useAnswers } from './saved'

/** @param later Lines to skip for now. */
interface Sorting { step: number; accountId: number; later: number[] }
const guide = 'Sort my bank activity'

export function BankGuide() {
  const accounts = useQuery(bankAccountsQuery)
  const { answers: a, change, startOver } = useAnswers<Sorting>('/guide/bank', { step: 0, accountId: 0, later: [] })
  const [importing, setImporting] = useState(false)
  if (accounts.error) return <ErrorNote error={accounts.error} />
  if (!accounts.data) return <Loading />
  if (accounts.data.length === 0) return <EmptyState title="No bank accounts" action={<Link to="/accounts"><Button variant="primary">Chart of accounts</Button></Link>}>Add a bank account or credit card to your chart of accounts first.</EmptyState>

  const account = accounts.data.find((x) => x.id === a.accountId)
  const step = account ? a.step : 0
  const frame = { guide, of: 3, at: step, onStartOver: startOver }
  if (step === 0 || !account) return (
    <Step {...frame} question="Which account?" why="Do one at a time.  Start with the one you use most.">
      <Answers items={accounts.data.map((x) => ({ key: x.id, label: x.name, note: x.lastImport ? `Last brought in ${formatDateTime(x.lastImport)}` : 'Nothing brought in yet', right: x.toReview > 0 ? `${x.toReview} to sort` : '', pick: () => change({ step: x.isConnected && x.toReview > 0 ? 2 : 1, accountId: x.id, later: [] }) }))} />
    </Step>
  )
  if (step === 1) return (
    <Step {...frame} question={`Get the latest from ${account.name}`} onBack={() => change({ step: 0 })}
      why="Your bank can give you a file of everything that happened.  Lines you've already brought in are skipped, so it's fine if the dates overlap."
      outside={importing && <BankImport account={account} onClose={() => { setImporting(false); if (account.toReview > 0) change({ step: 2 }) }} onDone={() => {}} />}>
      {account.isConnected && <p className="text-sm">This account is connected, so new lines arrive by themselves.  Import a file only if something is missing.</p>}
      <ol className="list-decimal space-y-1 pl-5 text-sm">
        <li>Sign in to the website for {account.name}.</li>
        <li>Look for <b>Download</b> or <b>Export</b>.  Choose QFX, QBO, OFX, or CSV.</li>
        <li>Pick dates starting a few days before {account.lastImport ? 'the last time you did this' : 'your books begin'}.</li>
        <li>Come back here and import the file.</li>
      </ol>
      <div className="flex flex-wrap gap-2">
        <Button variant="primary" onClick={() => setImporting(true)}>Import the file</Button>
        {account.toReview > 0 && <Button onClick={() => change({ step: 2 })}>Skip this, and sort the {account.toReview} already here</Button>}
      </div>
    </Step>
  )
  return <Lines key={account.id} account={account} later={a.later} others={accounts.data.filter((x) => x.id !== account.id && x.toReview > 0)}
    onLater={(id) => change({ later: [...a.later, id] })} onAgain={() => change({ later: [] })} onBack={() => change({ step: 1 })} onOther={(id) => change({ step: 2, accountId: id, later: [] })} onFinish={startOver} />
}

function Lines({ account, later, others, onLater, onAgain, onBack, onOther, onFinish }: {
  account: BankAccount; later: number[]; others: BankAccount[]; onLater: (id: number) => void; onAgain: () => void; onBack: () => void; onOther: (id: number) => void; onFinish: () => void
}) {
  const client = useQueryClient()
  const lines = useQuery(bankLinesQuery(account.id, 'ToReview'))
  const accounts = useQuery(accountsQuery)
  const [other, setOther] = useState(0)
  const [note, setNote] = useState('')
  const [done, setDone] = useState(0)
  const next = async (more = 0) => {
    setOther(0)
    setDone((n) => n + 1 + more)
    setNote(more ? `Your new rule added ${more === 1 ? 'one more line' : `${more} more lines`} like it.` : '')
    await client.invalidateQueries()
  }
  const accept = useMutation({
    mutationFn: async (l: BankLine) => { const r = await unwrap(api.POST('/api/bank/accounts/{id}/accept', { params: { path: { id: account.id } }, body: { lineIds: [l.id] } })); if (r.problems.length) throw new Error(r.problems.join('  ')) },
    onSuccess: () => next(),
  })
  const error = lines.error ?? accounts.error
  if (error) return <ErrorNote error={error} />
  if (!lines.data || !accounts.data) return <Loading />

  // Oldest first, the way a statement reads.
  const left = lines.data.filter((l) => !later.includes(l.id)).reverse()
  const line = left[0]
  if (!line) return (
    <Finished title={later.length && lines.data.length ? 'That\'s all but the ones you skipped' : `${account.name} is sorted`} actions={<>
      {lines.data.length > 0 && <Button variant="primary" onClick={onAgain}>Go back to the {lines.data.length === 1 ? 'one' : lines.data.length} you skipped</Button>}
      {others.map((x) => <Button key={x.id} onClick={() => onOther(x.id)}>Sort {x.name} ({x.toReview})</Button>)}
      {lines.data.length === 0 && <Link to="/reconcile" onClick={onFinish}><Button variant={others.length ? 'secondary' : 'primary'}>Reconcile</Button></Link>}
      <Button onClick={onFinish}>Finish</Button>
    </>}>
      {done > 0 && <SuccessNote>You sorted {done === 1 ? 'one line' : `${done} lines`}.</SuccessNote>}
      {lines.data.length === 0 && <p>When you have the bank's statement, reconcile the account.  That proves your books and the bank agree.</p>}
    </Finished>
  )

  const ready = (line.suggestion === 'Match' || line.suggestion === 'Category') && !line.warning
  const match = line.matches[0]
  const choosing = !ready || other === line.id
  return (
    <Step guide={guide} at={2} of={3} onStartOver={onFinish} question={`${left.length === 1 ? 'The last line' : 'The next line'} from ${account.name}`} onBack={onBack} why={left.length > 1 ? `${left.length} left to sort, oldest first.` : undefined} error={accept.error}>
      {note && <SuccessNote>{note}</SuccessNote>}
      <div className="flex flex-wrap items-baseline gap-x-4 gap-y-1 rounded-lg border border-slate-300 px-4 py-3 dark:border-slate-700">
        <span className="text-sm whitespace-nowrap">{formatDate(line.date)}</span>
        <span className="min-w-40 flex-1 font-medium wrap-anywhere">{line.description}{line.checkNumber && ` · Check ${line.checkNumber}`}</span>
        <span className="font-semibold whitespace-nowrap tabular-nums">{formatMoney(Math.abs(line.amount))} {line.amount > 0 ? 'in' : 'out'}</span>
      </div>
      {line.warning && <Caution>{line.warning}</Caution>}
      {ready && <div className="space-y-3 text-sm">
        <p>{line.suggestion === 'Match' ? <>This looks like something already in your books: <b>{typeText[match.type]} {match.number}</b> on {formatDate(match.date)}{match.description && `, ${match.description}`}.</> : <>Your rule says this is <b>{accounts.data.find((x) => x.id === line.categoryId)?.name}</b>.</>}</p>
        <div className="flex gap-2">
          <Button variant="primary" disabled={accept.isPending} onClick={() => accept.mutate(line)}>Yes, that's it</Button>
          {!choosing && <Button onClick={() => setOther(line.id)}>No, it's something else</Button>}
        </div>
      </div>}
      {choosing && <div className="text-sm"><LineChoices key={line.id} line={line} account={account} accounts={accounts.data} waiting={lines.data} onDone={(more) => void next(more)} /></div>}
      <button type="button" className="text-sm underline underline-offset-2" onClick={() => { accept.reset(); setNote(''); onLater(line.id) }}>I'm not sure.  Skip it for now</button>
    </Step>
  )
}
