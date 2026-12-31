import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { api, unwrap } from '../api/client'
import { PageHeader } from '../components/help'
import { ErrorNote, Loading } from '../components/ui'
import { formatDateTime } from '../format'
import { glossary } from '../help/glossary'
import { pageHelp } from '../help/pages'

export function History() {
  const history = useQuery({ queryKey: ['audit'], queryFn: () => unwrap(api.GET('/api/audit')) })
  return (
    <>
      <PageHeader title="History" plain="Who changed what, and when.  The 200 most recent changes." help={pageHelp.history} />
      <ErrorNote error={history.error} />
      {history.isPending ? <Loading /> : (
        <ul className="card divide-y divide-slate-100 p-0 text-sm dark:divide-slate-800">
          {history.data?.map((a, i) => (
            <li key={i} className="px-4 py-2">
              <span className="font-medium">{a.action}:</span> {a.summary}
              <span className="block text-xs text-slate-500 dark:text-slate-400">{formatDateTime(a.at)} by {a.user}</span>
              {a.overrideReason && <span className="block text-xs text-amber-700 dark:text-amber-400">Closed period changed.  Reason: {a.overrideReason}</span>}
            </li>
          ))}
        </ul>
      )}
    </>
  )
}

export function Glossary() {
  const [text, setText] = useState('')
  const q = text.trim().toLowerCase()
  const terms = glossary.filter((g) => `${g.term} ${g.plain} ${g.detail}`.toLowerCase().includes(q))
  return (
    <>
      <header><h1 className="text-2xl font-semibold">Glossary</h1><p className="text-sm text-slate-600 dark:text-slate-400">Accounting words in everyday language.</p></header>
      <input className="input max-w-sm" type="search" aria-label="Search the glossary" placeholder="Search terms" value={text} onChange={(e) => setText(e.target.value)} />
      <dl className="card divide-y divide-slate-100 p-0 dark:divide-slate-800">
        {terms.map((g) => (
          <div key={g.term} className="px-4 py-3">
            <dt className="font-semibold">{g.term} <span className="font-normal text-slate-500 dark:text-slate-400">· {g.plain}</span></dt>
            <dd className="text-sm">{g.detail}</dd>
          </div>
        ))}
        {terms.length === 0 && <div className="px-4 py-6 text-center text-sm text-slate-500 dark:text-slate-400">No terms match.</div>}
      </dl>
    </>
  )
}
