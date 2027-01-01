import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useNavigate, useSearch } from '@tanstack/react-router'
import type { ColumnDef } from '@tanstack/react-table'
import { api, unwrap, type Schemas } from '../api/client'
import { PageHeader, Tip } from '../components/help'
import { ImportDialog } from '../components/import'
import { OwnFieldInputs, ownWords } from '../components/own-fields'
import { DataTable } from '../components/table'
import { Button, Dialog, EmptyState, ErrorNote, Field, Loading } from '../components/ui'
import { pageHelp } from '../help/pages'
import { customersQuery, termsQuery } from '../queries'

type Customer = Schemas['CustomerInfo']

export function Customers() {
  const customers = useQuery(customersQuery)
  const search = useSearch({ from: '/customers' })
  const navigate = useNavigate()
  const [editing, setEditing] = useState<Customer | null>(null)
  const [importing, setImporting] = useState(false)
  const [showInactive, setShowInactive] = useState(false)
  const [filter, setFilter] = useState('')
  const add = () => void navigate({ to: '/customers', search: { new: true } })
  const close = () => { setEditing(null); void navigate({ to: '/customers', search: {} }) }

  const columns = useMemo<ColumnDef<Customer>[]>(() => [
    { accessorKey: 'name', header: 'Name', cell: ({ row: { original: c } }) => <span>{c.name}{!c.isActive && <span className="ml-2 text-xs text-slate-500 dark:text-slate-400">(inactive)</span>}<span className="block text-xs text-slate-500 dark:text-slate-400">{c.contactName}</span></span> },
    { accessorKey: 'email', header: 'Email' },
    { accessorKey: 'phone', header: 'Phone' },
    { id: 'terms', header: 'Terms', accessorFn: (c) => c.termName ?? '' },
    { id: 'edit', header: '', enableSorting: false, meta: { right: true }, cell: ({ row: { original: c } }) => <Button variant="ghost" aria-label={`Edit ${c.name}`} onClick={() => setEditing(c)}>Edit</Button> },
  ], [])

  const q = filter.trim().toLowerCase()
  const rows = useMemo(() => (customers.data ?? []).filter((c) => (showInactive || c.isActive) && `${c.name} ${c.companyName} ${c.contactName} ${c.email} ${ownWords(c.own)}`.toLowerCase().includes(q)), [customers.data, showInactive, q])

  return (
    <>
      <PageHeader title="Customers" plain="The people and businesses you bill." help={pageHelp.customers}
        actions={<><Button onClick={() => setImporting(true)}>Import list</Button><Button variant="primary" onClick={add}>New customer</Button></>} />
      <ErrorNote error={customers.error} />
      {customers.isPending ? <Loading /> : customers.data?.length === 0 ? (
        <EmptyState title="No customers yet" action={<div className="flex gap-2"><Button variant="primary" onClick={add}>Add your first customer</Button><Button onClick={() => setImporting(true)}>Import from QuickBooks</Button></div>}>
          Add the clients you bill.  Invoices will fill in their details and payment terms for you.
        </EmptyState>
      ) : <>
        <div className="flex flex-wrap items-center gap-4">
          <input className="input max-w-xs" type="search" aria-label="Filter customers" placeholder="Filter customers" value={filter} onChange={(e) => setFilter(e.target.value)} />
          <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={showInactive} onChange={(e) => setShowInactive(e.target.checked)} /> Show inactive</label>
        </div>
        <DataTable data={rows} columns={columns} label="Customers" />
      </>}
      {(search.new || editing) && <CustomerForm key={editing?.id ?? 'new'} customer={editing} onClose={close} />}
      {importing && <ImportDialog kind="Customers" onClose={() => setImporting(false)} />}
    </>
  )
}

/** @param onSaved For a page that wants to use the customer right away. */
export function CustomerForm({ customer, onClose, onSaved }: { customer: Customer | null; onClose: () => void; onSaved?: (c: Customer) => void }) {
  const client = useQueryClient()
  const terms = useQuery(termsQuery)
  const [form, setForm] = useState<Schemas['CustomerInput']>(customer
    ? { name: customer.name, companyName: customer.companyName, contactName: customer.contactName, email: customer.email, phone: customer.phone, billingAddress: customer.billingAddress, notes: customer.notes, termId: customer.termId, isActive: customer.isActive, sendReminders: customer.sendReminders, own: customer.own }
    : { name: '', companyName: '', contactName: '', email: '', phone: '', billingAddress: '', notes: '', termId: 3, isActive: true, sendReminders: true, own: {} })
  const save = useMutation({
    mutationFn: () => customer
      ? unwrap(api.PUT('/api/customers/{id}', { params: { path: { id: customer.id } }, body: form }))
      : unwrap(api.POST('/api/customers', { body: form })),
    onSuccess: async (saved) => { await client.invalidateQueries(); onSaved?.(saved); onClose() },
  })
  const text = (key: 'name' | 'companyName' | 'contactName' | 'email' | 'phone', label: string, hint?: string) => (
    <Field label={label} hint={hint}>{(id) => <input id={id} className="input" required={key === 'name'} autoFocus={key === 'name'} value={form[key]} onChange={(e) => setForm({ ...form, [key]: e.target.value })} />}</Field>
  )
  return (
    <Dialog title={customer ? `Edit ${customer.name}` : 'New customer'} wide onClose={onClose}>
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <div className="grid gap-3 sm:grid-cols-2">
          {text('name', 'Customer name', 'How they appear in your lists.')}
          {text('companyName', 'Company')}
          {text('contactName', 'Contact person')}
          {text('email', 'Email', 'Where invoices will be sent.')}
          {text('phone', 'Phone')}
          <Field label="Payment terms" hint="How long they have to pay an invoice.">
            {(id) => (
              <select id={id} className="input" value={form.termId ?? ''} onChange={(e) => setForm({ ...form, termId: e.target.value ? Number(e.target.value) : null })}>
                <option value="">None</option>
                {terms.data?.map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}
              </select>
            )}
          </Field>
          <OwnFieldInputs on="Customer" value={form.own ?? {}} onChange={(own) => setForm({ ...form, own })} />
        </div>
        <Field label="Billing address">{(id) => <textarea id={id} className="input" rows={3} value={form.billingAddress} onChange={(e) => setForm({ ...form, billingAddress: e.target.value })} />}</Field>
        <Field label="Notes (only you see these)">{(id) => <textarea id={id} className="input" rows={2} value={form.notes} onChange={(e) => setForm({ ...form, notes: e.target.value })} />}</Field>
        <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={form.sendReminders} onChange={(e) => setForm({ ...form, sendReminders: e.target.checked })} /> Suggest a reminder when they pay late
          <Tip>Nothing is sent until you choose to send it.</Tip></label>
        {customer && (
          <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={form.isActive} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} /> Active
            <Tip>Turn this off for a former client.  Their history is kept.</Tip></label>
        )}
        <ErrorNote error={save.error} />
        <div className="flex justify-end gap-2"><Button onClick={onClose}>Cancel</Button><Button type="submit" variant="primary" disabled={save.isPending}>Save</Button></div>
      </form>
    </Dialog>
  )
}
