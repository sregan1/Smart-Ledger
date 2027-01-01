import { useQuery } from '@tanstack/react-query'
import { ArrowDown, ArrowUp, ChevronDown } from 'lucide-react'
import type { Schemas } from '../api/client'
import { projectsQuery } from '../projects'
import { accountsQuery, customersQuery, ownFieldsQuery, tagsQuery } from '../queries'
import type { Design, Options } from '../reports'
import { vendorsQuery } from '../spending'
import { Field } from './ui'

const columns = ['Date', 'Type', 'Number', 'Customer', 'Vendor', 'Project', 'Category', 'Tag', 'Description']
const usual = ['Date', 'Number', 'Customer', 'Vendor', 'Category', 'Description']
const groups: Schemas['ReportGroup'][] = ['Customer', 'Vendor', 'Project', 'Category', 'Tag', 'Month']

/** The choices only a report you design has: what's in it, how it's grouped, and its columns in order. */
export function DesignChoices({ options, onChange }: { options: Options; onChange: (patch: Partial<Options>) => void }) {
  const customers = useQuery(customersQuery), vendors = useQuery(vendorsQuery), projects = useQuery(projectsQuery), tags = useQuery(tagsQuery), accounts = useQuery(accountsQuery), fields = useQuery(ownFieldsQuery)
  const d = options.design ?? {}
  const change = (patch: Design) => onChange({ design: { ...d, ...patch } })
  const anyTags = !!tags.data?.length
  const pick = (label: string, none: string, value: number | null | undefined, items: { id: number; name: string }[] | undefined, set: (id: number | undefined) => void) => (
    <Field label={label}>{(id) => (
      <select id={id} className="input" value={value ?? ''} onChange={(e) => set(e.target.value === '' ? undefined : Number(e.target.value))}>
        <option value="">All of them</option>{items?.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}{none && <option value={0}>{none}</option>}
      </select>
    )}</Field>
  )
  const all = [...columns.filter((c) => c !== 'Tag' || anyTags), ...(fields.data ?? []).filter((f) => f.isActive).map((f) => `own:${f.id}`)]
  const nameOf = (c: string) => (c.startsWith('own:') ? fields.data?.find((f) => `own:${f.id}` === c)?.name ?? '' : c)
  const chosen = d.columns?.length ? d.columns : usual.filter((c) => c !== d.group) // the heading of each group already says it
  const move = (at: number, by: number) => { const next = [...chosen]; [next[at], next[at + by]] = [next[at + by], next[at]]; change({ columns: next }) }
  const amount = (key: 'least' | 'most', label: string) => <Field label={label}>{(id) => <input id={id} type="number" min={0} step="0.01" className="input max-w-32" value={d[key] ?? ''} onChange={(e) => change({ [key]: e.target.value === '' ? undefined : Number(e.target.value) })} />}</Field>
  return (
    <>
      <Field label="Show">{(id) => (
        <select id={id} className="input" value={d.show ?? 'Both'} onChange={(e) => change({ show: e.target.value as Design['show'] })}><option value="Both">Income and costs</option><option value="Income">Income only</option><option value="Costs">Costs only</option></select>
      )}</Field>
      {pick('Customer', 'No customer', d.customerId, customers.data, (customerId) => change({ customerId }))}
      {pick('Vendor', 'No vendor', d.vendorId, vendors.data, (vendorId) => change({ vendorId }))}
      {pick('Project', 'No project', d.projectId, projects.data?.map((p) => ({ id: p.id, name: `${p.name}, ${p.customerName}` })), (projectId) => change({ projectId }))}
      {pick('Category', '', options.accountId, accounts.data?.filter((a) => ['Income', 'CostOfServices', 'Expense', 'OtherIncome', 'OtherExpense'].includes(a.type)), (accountId) => onChange({ accountId }))}
      {anyTags && pick('Tag', 'No tag', options.tagId, tags.data, (tagId) => onChange({ tagId }))}
      {amount('least', 'At least')}
      {amount('most', 'At most')}
      <Field label="With these words">{(id) => <input id={id} className="input max-w-44" maxLength={60} value={d.words ?? ''} onChange={(e) => change({ words: e.target.value || undefined })} />}</Field>
      <Field label="Group by">{(id) => (
        <select id={id} className="input" value={d.group ?? 'None'} onChange={(e) => change({ group: e.target.value as Design['group'] })}><option value="None">Nothing</option>{groups.filter((g) => g !== 'Tag' || anyTags).map((g) => <option key={g}>{g}</option>)}</select>
      )}</Field>
      {(d.group ?? 'None') !== 'None' && <label className="flex items-center gap-2 py-2 text-sm"><input type="checkbox" checked={options.detail} onChange={(e) => onChange({ detail: e.target.checked })} /> List each entry</label>}
      {((d.group ?? 'None') === 'None' || options.detail) && <>
        <Field label="Order">{(id) => (
          <select id={id} className="input" value={d.order ?? 'Date'} onChange={(e) => change({ order: e.target.value as Design['order'] })}><option value="Date">Oldest first</option><option value="Newest">Newest first</option><option value="Largest">Largest first</option></select>
        )}</Field>
        <details className="relative">
          <summary className="input flex cursor-pointer list-none items-center gap-2">Columns <ChevronDown size={14} /></summary>
          <ul className="absolute right-0 z-10 mt-1 w-72 rounded-md border border-slate-300 bg-white p-3 text-sm shadow-lg dark:border-slate-700 dark:bg-slate-900" aria-label="Columns, in order">
            {chosen.map((c, i) => <li key={c} className="flex items-center gap-1">
              <label className="flex flex-1 items-center gap-2 py-1"><input type="checkbox" checked disabled={chosen.length === 1} onChange={() => change({ columns: chosen.filter((x) => x !== c) })} /> {nameOf(c)}</label>
              <button type="button" className="rounded p-1 hover:bg-slate-100 disabled:opacity-30 dark:hover:bg-slate-800" aria-label={`Move ${nameOf(c)} earlier`} disabled={i === 0} onClick={() => move(i, -1)}><ArrowUp size={15} /></button>
              <button type="button" className="rounded p-1 hover:bg-slate-100 disabled:opacity-30 dark:hover:bg-slate-800" aria-label={`Move ${nameOf(c)} later`} disabled={i === chosen.length - 1} onClick={() => move(i, 1)}><ArrowDown size={15} /></button>
            </li>)}
            {all.filter((c) => !chosen.includes(c)).map((c) => <li key={c}><label className="flex items-center gap-2 py-1"><input type="checkbox" checked={false} disabled={chosen.length >= 9} onChange={() => change({ columns: [...chosen, c] })} /> {nameOf(c)}</label></li>)}
          </ul>
        </details>
      </>}
    </>
  )
}
