import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useNavigate, useSearch } from '@tanstack/react-router'
import type { ColumnDef } from '@tanstack/react-table'
import { api, unwrap, type Schemas } from '../api/client'
import { PageHeader, Tip } from '../components/help'
import { ImportDialog } from '../components/import'
import { DataTable } from '../components/table'
import { Button, Dialog, EmptyState, ErrorNote, Field, Loading } from '../components/ui'
import { formatRate, parseRate } from '../format'
import { pageHelp } from '../help/pages'
import { accountsQuery, servicesQuery } from '../queries'

type Service = Schemas['ServiceInfo']

export function Services() {
  const services = useQuery(servicesQuery)
  const search = useSearch({ from: '/services' })
  const navigate = useNavigate()
  const [editing, setEditing] = useState<Service | null>(null)
  const [importing, setImporting] = useState(false)
  const [showInactive, setShowInactive] = useState(false)
  const add = () => void navigate({ to: '/services', search: { new: true } })
  const close = () => { setEditing(null); void navigate({ to: '/services', search: {} }) }

  const columns = useMemo<ColumnDef<Service>[]>(() => [
    { accessorKey: 'name', header: 'Name', cell: ({ row: { original: s } }) => <span>{s.name}{!s.isActive && <span className="ml-2 text-xs text-slate-500 dark:text-slate-400">(inactive)</span>}<span className="block text-xs text-slate-500 dark:text-slate-400">{s.description}</span></span> },
    { accessorKey: 'rate', header: 'Rate', meta: { right: true }, cell: ({ row: { original: s } }) => formatRate(s.rate) },
    { accessorKey: 'incomeAccountName', header: 'Income account' },
    { id: 'tax', header: 'Sales tax', accessorFn: (s) => (s.taxable ? 'Taxable' : '') },
    { id: 'edit', header: '', enableSorting: false, meta: { right: true }, cell: ({ row: { original: s } }) => <Button variant="ghost" aria-label={`Edit ${s.name}`} onClick={() => setEditing(s)}>Edit</Button> },
  ], [])
  const rows = useMemo(() => (services.data ?? []).filter((s) => showInactive || s.isActive), [services.data, showInactive])

  return (
    <>
      <PageHeader title="Services" plain="What you sell, with your usual rates." help={pageHelp.services}
        actions={<><Button onClick={() => setImporting(true)}>Import list</Button><Button variant="primary" onClick={add}>New service</Button></>} />
      <ErrorNote error={services.error} />
      {services.isPending ? <Loading /> : services.data?.length === 0 ? (
        <EmptyState title="No services yet" action={<div className="flex gap-2"><Button variant="primary" onClick={add}>Add your first service</Button><Button onClick={() => setImporting(true)}>Import from QuickBooks</Button></div>}>
          A service is something you bill for, such as "Consulting" at your hourly rate.  Picking one on an invoice fills in the description, rate, and income account.
        </EmptyState>
      ) : <>
        <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={showInactive} onChange={(e) => setShowInactive(e.target.checked)} /> Show inactive</label>
        <DataTable data={rows} columns={columns} label="Services" />
      </>}
      {(search.new || editing) && <ServiceForm key={editing?.id ?? 'new'} service={editing} onClose={close} />}
      {importing && <ImportDialog kind="Services" onClose={() => setImporting(false)} />}
    </>
  )
}

function ServiceForm({ service, onClose }: { service: Service | null; onClose: () => void }) {
  const client = useQueryClient()
  const accounts = useQuery(accountsQuery)
  const income = (accounts.data ?? []).filter((a) => (a.type === 'Income' || a.type === 'OtherIncome') && (a.isActive || a.id === service?.incomeAccountId))
  const [name, setName] = useState(service?.name ?? '')
  const [description, setDescription] = useState(service?.description ?? '')
  const [rate, setRate] = useState(service ? String(service.rate) : '')
  const [account, setAccount] = useState(service?.incomeAccountId ?? 0)
  const [taxable, setTaxable] = useState(service?.taxable ?? false)
  const [isActive, setActive] = useState(service?.isActive ?? true)
  const chosen = account || income.find((a) => a.name === 'Consulting Income')?.id || income[0]?.id || 0

  const save = useMutation({
    mutationFn: async () => {
      const value = parseRate(rate)
      if (Number.isNaN(value)) throw new Error("The rate isn't a number.  Use digits, such as 150 or 187.50.")
      const body = { name, description, rate: value, incomeAccountId: chosen, taxable, isActive }
      return service
        ? unwrap(api.PUT('/api/services/{id}', { params: { path: { id: service.id } }, body }))
        : unwrap(api.POST('/api/services', { body }))
    },
    onSuccess: async () => { await client.invalidateQueries(); onClose() },
  })

  return (
    <Dialog title={service ? `Edit ${service.name}` : 'New service'} onClose={onClose}>
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <Field label="Name">{(id) => <input id={id} className="input" required autoFocus value={name} onChange={(e) => setName(e.target.value)} />}</Field>
        <Field label="Description on the invoice">{(id) => <input id={id} className="input" value={description} onChange={(e) => setDescription(e.target.value)} />}</Field>
        <Field label="Rate" hint="Your usual price per hour or per unit.  You can change it on any invoice.">
          {(id) => <input id={id} className="input text-right" inputMode="decimal" value={rate} onChange={(e) => setRate(e.target.value)} />}
        </Field>
        <Field label="Income account" hint="Where the money earned is counted on your reports.">
          {(id) => <select id={id} className="input" value={chosen} onChange={(e) => setAccount(Number(e.target.value))}>{income.map((a) => <option key={a.id} value={a.id}>{a.number} {a.name}</option>)}</select>}
        </Field>
        <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={taxable} onChange={(e) => setTaxable(e.target.checked)} /> Charge sales tax
          <Tip>Many places don't tax consulting services.  Ask your accountant if you're unsure.</Tip></label>
        {service && <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={isActive} onChange={(e) => setActive(e.target.checked)} /> Active</label>}
        <ErrorNote error={save.error} />
        <div className="flex justify-end gap-2"><Button onClick={onClose}>Cancel</Button><Button type="submit" variant="primary" disabled={save.isPending}>Save</Button></div>
      </form>
    </Dialog>
  )
}
