import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { api, unwrap } from '../api/client'
import { PageHeader } from '../components/help'
import { Button, EmptyState, ErrorNote, Field, Loading } from '../components/ui'
import { formatDate, formatMoney, today } from '../format'
import { pageHelp } from '../help/pages'

export function TrialBalance() {
  const [asOf, setAsOf] = useState(today())
  const report = useQuery({
    queryKey: ['trial-balance', asOf], enabled: asOf !== '',
    queryFn: () => unwrap(api.GET('/api/reports/trial-balance', { params: { query: { asOf } } })),
  })
  const data = report.data
  return (
    <>
      <PageHeader title="Trial balance" term="Trial balance" plain="Every account's balance on one day, to show that the books add up." help={pageHelp.trialBalance} />
      <div className="max-w-48">
        <Field label="As of">{(id) => <input id={id} className="input" type="date" value={asOf} onChange={(e) => setAsOf(e.target.value)} />}</Field>
      </div>
      <ErrorNote error={report.error} />
      {report.isLoading && <Loading />}
      {data && data.rows.length === 0 && (
        <EmptyState title="Nothing to show yet" action={<Link to="/journal" search={{ new: true }}><Button variant="primary">Record an entry</Button></Link>}>
          No account has a balance on {formatDate(data.asOf)}.
        </EmptyState>
      )}
      {data && data.rows.length > 0 && (
        <div className="card overflow-x-auto p-0">
          <table className="w-full text-sm" aria-label={`Trial balance as of ${formatDate(data.asOf)}`}>
            <thead className="border-b border-slate-200 text-left dark:border-slate-800">
              <tr><th className="px-4 py-2">Account</th><th className="px-4 py-2 text-right">Debit</th><th className="px-4 py-2 text-right">Credit</th></tr>
            </thead>
            <tbody>{data.rows.map((r) => (
              <tr key={r.accountId} className="border-b border-slate-100 dark:border-slate-800">
                <td className="px-4 py-2">{r.number} {r.name}</td>
                <td className="px-4 py-2 text-right tabular-nums">{r.debit ? formatMoney(r.debit) : ''}</td>
                <td className="px-4 py-2 text-right tabular-nums">{r.credit ? formatMoney(r.credit) : ''}</td>
              </tr>
            ))}</tbody>
            <tfoot className="font-semibold">
              <tr><td className="px-4 py-2">Total</td><td className="px-4 py-2 text-right tabular-nums">{formatMoney(data.totalDebit)}</td><td className="px-4 py-2 text-right tabular-nums">{formatMoney(data.totalCredit)}</td></tr>
            </tfoot>
          </table>
        </div>
      )}
    </>
  )
}
