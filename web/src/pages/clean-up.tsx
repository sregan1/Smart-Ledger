import { useState } from 'react'
import { queryOptions, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { api, unwrap, type Schemas } from '../api/client'
import { EntryLink } from '../components/entry-link'
import { PageHeader } from '../components/help'
import { Button, EmptyState, ErrorNote, Loading } from '../components/ui'
import { WriteOffDialog } from '../components/write-off'
import { formatDate, formatMoney, today } from '../format'
import { pageHelp } from '../help/pages'

type Group = Schemas['CleanUpGroup']
type Item = Group['items'][number]
const muted = 'text-slate-600 dark:text-slate-400'
const FIRST = 10
const names: Partial<Record<Schemas['TransactionType'], string>> = { Invoice: 'Invoice', CreditMemo: 'Credit memo', Payment: 'Payment', Expense: 'Expense', Bill: 'Bill', Journal: 'Journal entry', Payroll: 'Payroll', BillPayment: 'Bill payment', VendorCredit: 'Vendor credit' }

const cleanUpQuery = queryOptions({ queryKey: ['clean-up'], queryFn: () => unwrap(api.GET('/api/clean-up')) })

/** Likely mistakes, one at a time.  Fix each where it lives, or say it's fine. */
export function CleanUp() {
  const client = useQueryClient()
  const list = useQuery(cleanUpQuery)
  const [writingOff, setWritingOff] = useState<Item | null>(null)
  const mark = useMutation({
    mutationFn: ({ kind, item, isFine }: { kind: Group['kind']; item: Item; isFine: boolean }) => unwrap(api.PUT('/api/clean-up', { body: { kind, id: item.id, amount: item.amount, isFine } })),
    onSuccess: (now) => { client.setQueryData(cleanUpQuery.queryKey, now); void client.invalidateQueries({ queryKey: ['overview'] }) },
    onError: () => client.invalidateQueries(cleanUpQuery),
  })
  const d = list.data
  const act = (kind: Group['kind'], item: Item, isFine: boolean) => mark.mutate({ kind, item, isFine })
  return (
    <>
      <PageHeader title="Clean up" plain="Likely mistakes in your books, most of all ones that came from QuickBooks." help={pageHelp.cleanUp} />
      <ErrorNote error={list.error ?? mark.error} />
      {list.isPending && <Loading />}
      {d && d.count === 0 && <EmptyState title="Nothing looks wrong">{d.fine.length > 0 ? 'Everything left is something you marked as fine.' : 'None of the usual mistakes are in your books.'}</EmptyState>}
      {d && d.count > 0 && <p className="text-sm">{d.count === 1 ? 'One thing is' : `${d.count} things are`} worth a look.  Nothing changes unless you change it.</p>}
      {d?.groups.map((g) => <Section key={g.kind} g={g} busy={mark.isPending} onMark={(i) => act(g.kind, i, true)} onWriteOff={setWritingOff} />)}
      {d && d.fine.length > 0 && (
        <details className="card">
          <summary className="cursor-pointer font-semibold">Marked as fine ({d.fine.reduce((n, g) => n + g.count, 0)})</summary>
          {d.fine.map((g) => <div key={g.kind} className="mt-4"><h3 className="text-sm font-medium">{g.title}</h3><Items g={g} busy={mark.isPending} action="List it again" onAction={(i) => act(g.kind, i, false)} /></div>)}
        </details>
      )}
      {writingOff && <WriteOffDialog invoice={{ id: writingOff.id, number: writingOff.number, customerName: writingOff.name, balance: writingOff.amount }} onClose={() => setWritingOff(null)} />}
    </>
  )
}

function Section({ g, busy, onMark, onWriteOff }: { g: Group; busy: boolean; onMark: (i: Item) => void; onWriteOff: (i: Item) => void }) {
  return (
    <section className="card space-y-2" aria-label={g.title}>
      <div className="flex flex-wrap items-baseline justify-between gap-x-4"><h2 className="font-semibold">{g.title}</h2><p className="text-sm tabular-nums">{g.count}, {formatMoney(g.amount)}</p></div>
      <p className={`text-sm ${muted}`}>{g.why}</p>
      <p className="text-sm"><b>What to do:</b> {g.fix}{g.kind === 'NeverDeposited' && <>{'  '}<Link to="/deposits/new" className="font-medium underline underline-offset-2">Record a deposit</Link></>}</p>
      <Items g={g} busy={busy} action="It's fine" onAction={onMark} onWriteOff={g.kind === 'OldUnpaid' ? onWriteOff : undefined} />
    </section>
  )
}

function Items({ g, busy, action, onAction, onWriteOff }: { g: Group; busy: boolean; action: string; onAction: (i: Item) => void; onWriteOff?: (i: Item) => void }) {
  const [all, setAll] = useState(false)
  const shown = all ? g.items : g.items.slice(0, FIRST)
  return (
    <>
      <ul className="divide-y divide-slate-100 text-sm dark:divide-slate-800">
        {shown.map((i) => {
          const what = `${(i.type && names[i.type]) ?? ''} ${i.number}`.trim()
          return (
            <li key={i.id} className="flex flex-wrap items-center gap-x-3 gap-y-1 py-2">
              <div className="mr-auto min-w-40">
                <p className="font-medium wrap-anywhere">{i.type
                  ? <EntryLink type={i.type} id={i.id}>{i.name || what || 'No name'}</EntryLink>
                  : <Link className="underline underline-offset-2" to="/reports/ledger/$account/$from/$to/$basis" params={{ account: String(i.id), from: '1990-01-01', to: today(), basis: 'accrual' }}>{i.name}</Link>}</p>
                {(i.date || i.otherId !== null) && <p className={muted}>{i.date && formatDate(i.date)}{i.name && what && `, ${what}`}{i.otherId !== null && <>{'.  '}Same as <EntryLink type={i.type} id={i.otherId}>this one</EntryLink></>}</p>}
              </div>
              <span className="tabular-nums">{formatMoney(i.amount)}</span>
              {onWriteOff && <Button disabled={busy} aria-label={`Write off invoice ${i.number}`} onClick={() => onWriteOff(i)}>Write off</Button>}
              <Button variant="ghost" disabled={busy} aria-label={`${action}: ${i.name} ${i.number}`.trim()} onClick={() => onAction(i)}>{action}</Button>
            </li>
          )
        })}
      </ul>
      {g.items.length > FIRST && <Button variant="ghost" onClick={() => setAll(!all)}>{all ? 'Show fewer' : `Show all ${g.items.length}`}</Button>}
      {all && g.count > g.items.length && <p className={`text-xs ${muted}`}>The newest {g.items.length} of {g.count}.  The rest appear as you work through these.</p>}
    </>
  )
}
