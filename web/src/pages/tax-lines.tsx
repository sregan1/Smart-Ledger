import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { api, unwrap, type Schemas } from '../api/client'
import { PageHeader } from '../components/help'
import { Button, ErrorNote, Loading, SuccessNote } from '../components/ui'
import { pageHelp } from '../help/pages'
import { accountsQuery, companyQuery } from '../queries'
import { isProfit, LineOptions, linesFor, taxLinesQuery, type TaxLine } from '../tax'

type Account = Schemas['AccountInfo']

export function TaxLines() {
  const client = useQueryClient()
  const accounts = useQuery(accountsQuery)
  const lines = useQuery(taxLinesQuery)
  const form = useQuery(companyQuery).data?.taxForm
  const save = useMutation({
    mutationFn: ({ id, line }: { id: number; line: TaxLine | null }) => unwrap(api.PUT('/api/accounts/tax-line', { body: { accountIds: [id], taxLine: line } })),
    onSettled: () => client.invalidateQueries(),
  })
  const all = (accounts.data ?? []).filter((a) => a.isActive || a.taxLine)
  // Uncategorized amounts need a real category, not a tax line.
  const profit = all.filter((a) => isProfit(a.type) && a.role === 'None')
  const missing = profit.filter((a) => !a.taxLine)
  const groups: [string, string, Account[]][] = [
    ['Needs a line', 'Until you choose, these are listed on their own at the bottom of the Tax Summary.', missing],
    ['Income and spending', '', profit.filter((a) => a.taxLine)],
    ['Owners', 'Money you put in and take out.  Choose a line only for what owners take out and for loans from them.', all.filter((a) => lines.data && !isProfit(a.type) && a.role === 'None' && linesFor(a.type, lines.data).length > 0)],
  ]
  return (
    <>
      <PageHeader title="Tax lines" plain={`Where each category goes on your tax return${form ? `, ${form}` : ''}.`} help={pageHelp.taxLines}
        actions={<Link to="/reports/$kind" params={{ kind: 'TaxSummary' }}><Button>See the Tax Summary</Button></Link>} />
      <ErrorNote error={accounts.error ?? lines.error ?? save.error} />
      {(accounts.isPending || lines.isPending) && <Loading />}
      {accounts.data && lines.data && <>
        {missing.length === 0 && <SuccessNote>Every category has a line.</SuccessNote>}
        {groups.filter(([, , list]) => list.length > 0).map(([title, note, list]) => (
          <section key={title} className="card space-y-2">
            <h2 className="font-semibold">{title}</h2>
            {note && <p className="text-sm text-slate-600 dark:text-slate-400">{note}</p>}
            <ul className="divide-y divide-slate-100 text-sm dark:divide-slate-800">{list.map((a) => (
              <li key={a.id} className="grid items-center gap-x-4 gap-y-1 py-2.5 sm:grid-cols-[1fr_24rem]">
                <span><span className="font-medium">{a.name}</span><span className="block text-slate-600 dark:text-slate-400">{lines.data.find((l) => l.line === a.taxLine)?.plain ?? a.description}</span></span>
                <select className="input" aria-label={`Tax line for ${a.name}`} disabled={save.isPending} value={a.taxLine ?? ''} onChange={(e) => save.mutate({ id: a.id, line: (e.target.value || null) as TaxLine | null })}><LineOptions type={a.type} lines={lines.data} /></select>
              </li>
            ))}</ul>
          </section>
        ))}
      </>}
    </>
  )
}
