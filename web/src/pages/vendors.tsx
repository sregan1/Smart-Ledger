import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate, useSearch } from '@tanstack/react-router'
import type { ColumnDef } from '@tanstack/react-table'
import { api, unwrap, type Schemas } from '../api/client'
import { PageHeader, Tip } from '../components/help'
import { ImportDialog } from '../components/import'
import { CategorySelect } from '../components/pickers'
import { DataTable } from '../components/table'
import { Button, Dialog, EmptyState, ErrorNote, Field, Loading } from '../components/ui'
import { pageHelp } from '../help/pages'
import { accountsQuery } from '../queries'
import { vendorsQuery } from '../spending'

type Vendor = Schemas['VendorInfo']

export function Vendors() {
  const vendors = useQuery(vendorsQuery)
  const search = useSearch({ from: '/vendors' })
  const navigate = useNavigate()
  const [editing, setEditing] = useState<Vendor | null>(null)
  const [importing, setImporting] = useState(false)
  const [showInactive, setShowInactive] = useState(false)
  const add = () => void navigate({ to: '/vendors', search: { new: true } })
  const columns = useMemo<ColumnDef<Vendor>[]>(() => [
    { accessorKey: 'name', header: 'Name', cell: ({ row: { original: v } }) => <>{v.name}{!v.isActive && <span className="ml-2 text-xs text-slate-500 dark:text-slate-400">(inactive)</span>}</> },
    { id: 'category', header: 'Usual category', accessorFn: (v) => v.accountName ?? '' },
    { accessorKey: 'phone', header: 'Phone' },
    { id: '1099', header: '1099', accessorFn: (v) => (v.is1099 ? 'Yes' : '') },
    { id: 'edit', header: '', enableSorting: false, meta: { right: true }, cell: ({ row: { original: v } }) => <Button variant="ghost" aria-label={`Edit ${v.name}`} onClick={() => setEditing(v)}>Edit</Button> },
  ], [])
  const rows = useMemo(() => (vendors.data ?? []).filter((v) => showInactive || v.isActive), [vendors.data, showInactive])
  return (
    <>
      <PageHeader title="Vendors" plain="The people and businesses you pay." help={pageHelp.vendors} actions={<><Button onClick={() => setImporting(true)}>Import list</Button><Button variant="primary" onClick={add}>New vendor</Button></>} />
      <ErrorNote error={vendors.error} />
      {vendors.isPending ? <Loading /> : vendors.data?.length === 0 ? (
        <EmptyState title="No vendors yet" action={<div className="flex gap-2"><Button variant="primary" onClick={add}>Add a vendor</Button><Button onClick={() => setImporting(true)}>Import from QuickBooks</Button></div>}>
          Add the ones you pay often.  Give each a usual category, and expenses will fill it in for you.
        </EmptyState>
      ) : <>
        <div className="flex flex-wrap items-center gap-x-6 text-sm">
          <label className="flex items-center gap-2"><input type="checkbox" checked={showInactive} onChange={(e) => setShowInactive(e.target.checked)} /> Show inactive</label>
          {vendors.data?.some((v) => v.is1099) && <Link to="/reports/$kind" params={{ kind: 'Form1099' }} className="py-2 underline underline-offset-2">1099 totals</Link>}
        </div>
        <DataTable data={rows} columns={columns} label="Vendors" />
      </>}
      {(search.new || editing) && <VendorForm key={editing?.id ?? 'new'} vendor={editing} onClose={() => { setEditing(null); void navigate({ to: '/vendors', search: {} }) }} />}
      {importing && <ImportDialog kind="Vendors" onClose={() => setImporting(false)} />}
    </>
  )
}

export function VendorForm({ vendor, startName = '', onClose, onSaved }: { vendor: Vendor | null; startName?: string; onClose: () => void; onSaved?: (vendor: Vendor) => void }) {
  const client = useQueryClient()
  const accounts = useQuery(accountsQuery)
  const [form, setForm] = useState<Schemas['VendorInput']>(vendor
    ? { name: vendor.name, email: vendor.email, phone: vendor.phone, address: vendor.address, notes: vendor.notes, accountId: vendor.accountId, is1099: vendor.is1099, isActive: vendor.isActive }
    : { name: startName, email: '', phone: '', address: '', notes: '', accountId: null, is1099: false, isActive: true })
  const save = useMutation({
    mutationFn: () => unwrap(vendor ? api.PUT('/api/vendors/{id}', { params: { path: { id: vendor.id } }, body: form }) : api.POST('/api/vendors', { body: form })),
    onSuccess: async (saved) => { await client.invalidateQueries(); onSaved?.(saved); onClose() },
  })
  const text = (key: 'name' | 'email' | 'phone', label: string) => (
    <Field label={label}>{(id) => <input id={id} className="input" required={key === 'name'} autoFocus={key === 'name'} value={form[key]} onChange={(e) => setForm({ ...form, [key]: e.target.value })} />}</Field>
  )
  return (
    <Dialog title={vendor ? `Edit ${vendor.name}` : 'New vendor'} wide onClose={onClose}>
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); e.stopPropagation(); save.mutate() }}>
        <div className="grid gap-3 sm:grid-cols-2">
          {text('name', 'Vendor name')}
          <Field label="Usual category" hint="Filled in when you record an expense.">{(id) => <CategorySelect id={id} accounts={accounts.data ?? []} value={form.accountId ?? null} empty="None" onChange={(accountId) => setForm({ ...form, accountId: accountId || null })} />}</Field>
          {text('email', 'Email')}{text('phone', 'Phone')}
        </div>
        <Field label="Address">{(id) => <textarea id={id} className="input" rows={3} value={form.address} onChange={(e) => setForm({ ...form, address: e.target.value })} />}</Field>
        <Field label="Notes">{(id) => <textarea id={id} className="input" rows={2} value={form.notes} onChange={(e) => setForm({ ...form, notes: e.target.value })} />}</Field>
        <div className="flex flex-wrap gap-6 text-sm">
          <label className="flex items-center gap-2"><input type="checkbox" checked={form.is1099} onChange={(e) => setForm({ ...form, is1099: e.target.checked })} /> May need a 1099
            <Tip>A tax form for some people you pay, often contractors who aren't corporations.  Ask your accountant which vendors need one.</Tip></label>
          {vendor && <label className="flex items-center gap-2"><input type="checkbox" checked={form.isActive} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} /> Active</label>}
        </div>
        <ErrorNote error={save.error} />
        <div className="flex justify-end gap-2"><Button onClick={onClose}>Cancel</Button><Button type="submit" variant="primary" disabled={save.isPending}>Save</Button></div>
      </form>
    </Dialog>
  )
}
