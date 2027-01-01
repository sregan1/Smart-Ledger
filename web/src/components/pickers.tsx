import { Link } from '@tanstack/react-router'
import type { Schemas } from '../api/client'
import { formatMoney } from '../format'
import { billingText, type Project } from '../projects'
import { categoryGroups, isCategory } from '../spending'
import { TagSelect } from './tags'

/** Every account money can be spent on, grouped so the usual ones come first. */
export function CategorySelect({ accounts, value, onChange, id, className = 'input', empty = 'Choose a category', required, 'aria-label': label }: {
  accounts: Schemas['AccountInfo'][]; value: number | null; onChange: (id: number) => void; id?: string; className?: string; empty?: string; required?: boolean; 'aria-label'?: string
}) {
  const shown = accounts.filter((a) => isCategory(a) && (a.isActive || a.id === value))
  return (
    <select id={id} aria-label={label} className={className} required={required} value={value || ''} onChange={(e) => onChange(Number(e.target.value))}>
      <option value="">{empty}</option>
      {categoryGroups.map((g) => {
        const group = shown.filter((a) => (g.types as readonly string[]).includes(a.type))
        return group.length > 0 && <optgroup key={g.label} label={g.label}>{group.map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}</optgroup>
      })}
    </select>
  )
}

/** Current projects, plus the one already chosen.  Pass a customer to show only theirs. */
export function ProjectSelect({ projects, value, onChange, customerId, id, className = 'input', empty = 'No project', required, disabled, 'aria-label': label }: {
  projects: Project[]; value: number | null; onChange: (id: number) => void; customerId?: number; id?: string; className?: string; empty?: string; required?: boolean; disabled?: boolean; 'aria-label'?: string
}) {
  const shown = projects.filter((p) => (p.isActive || p.id === value) && (customerId === undefined || p.customerId === customerId))
  const customers = [...new Set(shown.map((p) => p.customerName))]
  return (
    <select id={id} aria-label={label} className={className} required={required} disabled={disabled} value={value || ''} onChange={(e) => onChange(Number(e.target.value))}>
      <option value="">{empty}</option>
      {customerId !== undefined ? shown.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)
        : customers.map((c) => <optgroup key={c} label={c}>{shown.filter((p) => p.customerName === c).map((p) => <option key={p.id} value={p.id}>{p.name}{p.billing === 'NotBillable' ? ` (${billingText.NotBillable.toLowerCase()})` : ''}</option>)}</optgroup>)}
    </select>
  )
}

export interface BillChoice { id: number | null; customerId: number; markup: string }
/** The project, tag, and customer a cost belongs to. */
export interface CostExtras { projectId: number; tagId: number; bill: BillChoice | null }

const billed = (cents: number, markup: string) => { const percent = markup.trim() === '' ? 0 : Number(markup); return Number.isNaN(cents) || Number.isNaN(percent) || percent < 0 ? null : Math.round(cents * (100 + percent) / 100) / 100 }
/** For the server.  A markup that can't be read is reported instead of being dropped. */
export const billInput = (bill: BillChoice | null): Schemas['BillInput'] | null => {
  if (!bill) return null
  const markupPercent = bill.markup.trim() === '' ? 0 : Number(bill.markup)
  if (Number.isNaN(markupPercent)) throw new Error("The markup isn't a number.  Use digits, such as 10.")
  if (!bill.customerId) throw new Error('Choose the customer to bill for this cost.')
  return { id: bill.id, customerId: bill.customerId, markupPercent }
}

/** Whether a cost is waiting for a customer's invoice, or which one it's on. */
export function BilledTo({ bill }: { bill: Schemas['BillInfo'] | null }) {
  return bill && <span className="text-slate-600 dark:text-slate-400">{bill.invoiceId !== null ? <>Billed to {bill.customerName} on <Link className="underline underline-offset-2" to="/invoices/$id" params={{ id: String(bill.invoiceId) }}>invoice {bill.invoiceNumber}</Link></> : `${formatMoney(bill.amount)} to bill to ${bill.customerName}`}</span>
}

/** Choosing a project fills in its tag, unless it has none. */
export const tagFor = (projects: Project[], projectId: number, now: number) => projects.find((p) => p.id === projectId)?.tagId ?? now

/** Puts a cost on a project, gives it a tag, or marks it to be billed to a customer. */
export function CostFields({ value, onChange, projects, customers, cents, invoice, canBill = true }: {
  value: CostExtras; onChange: (v: CostExtras) => void; projects: Project[]; customers: Schemas['CustomerInfo'][]; cents: number; invoice?: string; canBill?: boolean
}) {
  const owner = projects.find((p) => p.id === value.projectId)?.customerId
  const amount = value.bill && billed(cents, value.bill.markup)
  return (
    <div className="grid gap-2 text-xs font-medium sm:grid-cols-4 sm:items-end">
      {projects.length > 0 && <label>Project (optional)<ProjectSelect className="input mt-1" projects={projects} value={value.projectId} onChange={(projectId) => {
        const customerId = projects.find((p) => p.id === projectId)?.customerId
        onChange({ projectId, tagId: tagFor(projects, projectId, value.tagId), bill: value.bill && { ...value.bill, customerId: customerId ?? value.bill.customerId } })
      }} /></label>}
      <TagSelect value={value.tagId} onChange={(tagId) => onChange({ ...value, tagId })} />
      {canBill && customers.length > 0 && <label className="flex items-center gap-2 py-2 text-sm font-normal"><input type="checkbox" checked={!!value.bill} disabled={!!invoice} onChange={(e) => onChange({ ...value, bill: e.target.checked ? { id: null, customerId: owner ?? 0, markup: '' } : null })} /> Bill to a customer</label>}
      {canBill && value.bill && <>
        <label>Customer to bill<select className="input mt-1" disabled={owner !== undefined || !!invoice} value={value.bill.customerId || ''} onChange={(e) => onChange({ ...value, bill: { ...value.bill!, customerId: Number(e.target.value) } })}>
          <option value="">Choose a customer</option>
          {customers.filter((c) => c.isActive || c.id === value.bill!.customerId).map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
        </select></label>
        <label>Markup % (optional)<input className="input mt-1 text-right" inputMode="decimal" disabled={!!invoice} value={value.bill.markup} onChange={(e) => onChange({ ...value, bill: { ...value.bill!, markup: e.target.value } })} /></label>
        <p className="text-sm font-normal text-slate-600 sm:col-span-4 dark:text-slate-400">{invoice ? `On invoice ${invoice}, so it can't change here.` : amount !== null && `${formatMoney(amount)} will wait under Unbilled work until you invoice it.`}</p>
      </>}
    </div>
  )
}
