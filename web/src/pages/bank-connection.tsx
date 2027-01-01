import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { api, unwrap, type Schemas } from '../api/client'
import { bankAccountsQuery, bankConnectionQuery } from '../bank'
import { PageHeader } from '../components/help'
import { Button, EmptyState, ErrorNote, Field, Loading, SuccessNote } from '../components/ui'
import { formatDate, formatDateTime, formatMoney } from '../format'
import { pageHelp } from '../help/pages'

type Connection = Schemas['BankConnectionInfo']
type Choice = { accountId: number | null; startFrom: string }
const muted = 'text-slate-600 dark:text-slate-400'
const out = { className: 'underline underline-offset-2', target: '_blank', rel: 'noreferrer' }

export function BankConnection() {
  const client = useQueryClient()
  const connection = useQuery(bankConnectionQuery)
  const c = connection.data
  const done = (next: Connection) => { client.setQueryData(bankConnectionQuery.queryKey, next); void client.invalidateQueries() }
  return (
    <>
      <Link to="/bank" className="text-sm underline underline-offset-2">Bank activity</Link>
      <PageHeader title="Bank connection" plain="New bank and card activity arrives by itself, once a day." help={pageHelp.bankConnection} />
      <ErrorNote error={connection.error} />
      {connection.isPending && <Loading />}
      {c && !c.isAvailable && <EmptyState title="Not in the practice company">The practice company never connects to a real bank.  Open your own books to set this up.</EmptyState>}
      {c?.isAvailable && <>
        {(!c.isConnected || c.needsNewCode) && <Connect again={c.isConnected} problem={c.problem} onDone={done} />}
        {c.isConnected && <Connected connection={c} onDone={done} />}
      </>}
    </>
  )
}

function Connect({ again, problem, onDone }: { again: boolean; problem: string; onDone: (c: Connection) => void }) {
  const [code, setCode] = useState('')
  const connect = useMutation({ mutationFn: () => unwrap(api.POST('/api/bank/connection', { body: { code } })), onSuccess: (c) => { setCode(''); onDone(c) } })
  return (
    <section className="card space-y-4 text-sm">
      <h2 className="text-base font-semibold">{again ? 'Connect again' : 'Connect your bank'}</h2>
      {again ? <ErrorNote error={problem} /> : <p>A company named <b>SimpleFIN Bridge</b> passes along what your bank lists.  It's optional, and importing files always works.</p>}
      <ol className="list-decimal space-y-2 pl-5">
        {!again && <li>Open an account at <a href="https://bridge.simplefin.org" {...out}>SimpleFIN Bridge</a>.  It's a separate company with its own small fee: $1.50 a month or $15 a year, plus tax, as of January 2027.  Smart Ledger gets none of it.</li>}
        {!again && <li>On their site, add your bank and sign in to it.  Smart Ledger never sees your bank password.</li>}
        <li>Get a <a href="https://bridge.simplefin.org/simplefin/create" {...out}>setup code</a> there.  They call it a setup token.  Copy all of it.</li>
        <li>Paste it here.</li>
      </ol>
      <form className="space-y-3" onSubmit={(e) => { e.preventDefault(); connect.mutate() }}>
        <Field label="Setup code" hint="It works only once.  Don't send it to anyone.">{(id) => <textarea id={id} className="input h-20 font-mono break-all" required spellCheck={false} autoComplete="off" value={code} onChange={(e) => setCode(e.target.value)} />}</Field>
        <ErrorNote error={connect.error} />
        <Button type="submit" variant="primary" disabled={connect.isPending}>{connect.isPending ? 'Connecting' : 'Connect'}</Button>
      </form>
    </section>
  )
}

function Connected({ connection: c, onDone }: { connection: Connection; onDone: (c: Connection) => void }) {
  const client = useQueryClient()
  const mine = useQuery(bankAccountsQuery)
  const [choices, setChoices] = useState<Record<number, Choice>>({})
  const of = (a: Schemas['BankFeedInfo']): Choice => choices[a.id] ?? { accountId: a.accountId, startFrom: a.startFrom ?? '' }
  const changed = c.accounts.filter((a) => { const x = of(a); return x.accountId !== a.accountId || (x.accountId !== null && x.startFrom !== (a.startFrom ?? '')) })
  const check = useMutation({ mutationFn: () => unwrap(api.POST('/api/bank/connection/check')), onSuccess: (r) => onDone(r.connection) })
  const save = useMutation({
    mutationFn: async () => {
      let last = c
      const put = async (id: number, body: Schemas['BankFeedUpdate']) => { last = await unwrap(api.PUT('/api/bank/connection/accounts/{id}', { params: { path: { id } }, body })) }
      // Stop the ones being moved first, so two accounts can trade places.
      for (const a of changed) if (a.accountId !== null && of(a).accountId !== a.accountId) await put(a.id, { accountId: null, startFrom: null })
      for (const a of changed) if (of(a).accountId !== null) await put(a.id, { accountId: of(a).accountId, startFrom: of(a).startFrom || null })
      return last
    },
    onSuccess: (last) => { const any = last.accounts.some((a) => a.accountId !== null); setChoices({}); onDone(last); if (any) check.mutate() },
    onError: () => client.invalidateQueries({ queryKey: bankConnectionQuery.queryKey }),
  })
  const remove = useMutation({ mutationFn: () => unwrap(api.DELETE('/api/bank/connection')), onSuccess: () => onDone({ ...c, isConnected: false, needsNewCode: false, problem: '', notice: '', accounts: [] }) })
  const busy = save.isPending || check.isPending || remove.isPending
  const inUse = c.accounts.some((a) => a.accountId !== null)
  const set = (a: Schemas['BankFeedInfo'], patch: Partial<Choice>) => setChoices({ ...choices, [a.id]: { ...of(a), ...patch } })
  return (
    <>
      <section className="card space-y-3 text-sm">
        <div className="flex flex-wrap items-center gap-3">
          <p className="mr-auto">{c.checkedAt ? <>Last checked <b>{formatDateTime(c.checkedAt)}</b>.</> : 'Not checked yet.'}  {inUse && 'It checks once a day while this computer is on.'}</p>
          <Button disabled={busy || changed.length > 0} onClick={() => check.mutate()}>{check.isPending ? 'Checking' : 'Check now'}</Button>
        </div>
        {!c.needsNewCode && <ErrorNote error={check.error ?? c.problem} />}
        {c.notice && !c.problem && <p className="rounded-md border border-amber-300 bg-amber-50 px-3 py-2 text-amber-900 dark:border-amber-900 dark:bg-amber-950 dark:text-amber-200">SimpleFIN Bridge says: {c.notice}</p>}
        {check.data && <SuccessNote>{check.data.added === 0 ? 'Nothing new.' : <>{check.data.added === 1 ? 'One new line.' : `${check.data.added} new lines.`}  <Link to="/bank" className="underline underline-offset-2">Review {check.data.added === 1 ? 'it' : 'them'}</Link></>}</SuccessNote>}
      </section>
      <section className="card space-y-4 text-sm">
        <div><h2 className="text-base font-semibold">Where each account goes</h2><p className={muted}>Nothing comes in from an account until you choose where it goes.</p></div>
        {c.accounts.length === 0 && <p>No accounts yet.  Add your bank at <a href="https://bridge.simplefin.org" {...out}>SimpleFIN Bridge</a>, then choose <b>Check now</b>.</p>}
        <ul className="divide-y divide-slate-100 dark:divide-slate-800">{c.accounts.map((a) => (
          <li key={a.id} className="space-y-2 py-3">
            <div className="flex flex-wrap items-end gap-3">
              <div className="mr-auto min-w-48"><p className="font-medium">{a.name}</p><p className={muted}>{a.bank}{a.balance !== null && `${a.bank && ', '}${formatMoney(a.balance)}${a.balanceDate ? ` on ${formatDate(a.balanceDate)}` : ''}`}</p></div>
              {a.isUsable ? <>
                <label className="space-y-1"><span className="block font-medium">Goes to</span>
                  <select className="input min-w-44" aria-label={`Where ${a.name} goes`} value={of(a).accountId ?? ''} onChange={(e) => set(a, { accountId: e.target.value ? Number(e.target.value) : null, startFrom: '' })}>
                    <option value="">Nowhere</option>
                    {mine.data?.map((m) => <option key={m.id} value={m.id} disabled={c.accounts.some((o) => o.id !== a.id && of(o).accountId === m.id)}>{m.name}</option>)}
                  </select></label>
                {of(a).accountId !== null && <label className="space-y-1"><span className="block font-medium">Starting</span><input type="date" className="input" aria-label={`First day for ${a.name}`} value={of(a).startFrom} onChange={(e) => set(a, { startFrom: e.target.value })} /></label>}
              </> : <p className={muted}>Not in US dollars, so it can't be used.</p>}
            </div>
            {of(a).accountId !== null && of(a).startFrom === '' && <p className={muted}>With no date, it starts after the last line you already have.</p>}
            {a.problem && a.problem !== c.problem && <p className="text-amber-800 dark:text-amber-300">{a.problem}</p>}
          </li>
        ))}</ul>
        <ErrorNote error={save.error ?? remove.error} />
        <div className="flex flex-wrap gap-3">
          {changed.length > 0 && <Button variant="primary" disabled={busy} onClick={() => save.mutate()}>{save.isPending ? 'Saving' : 'Save, and bring in what\'s new'}</Button>}
          <Button variant="ghost" className="ml-auto" disabled={busy} onClick={() => { if (window.confirm('Remove the bank connection?  Lines that already came in stay.  To stop paying, also cancel at SimpleFIN Bridge.')) remove.mutate() }}>Remove the connection</Button>
        </div>
      </section>
    </>
  )
}
