import { useEffect, useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import type { ColumnDef } from '@tanstack/react-table'
import { api, unwrap, type Schemas } from '../api/client'
import { PageHeader, Tip } from '../components/help'
import { DataTable } from '../components/table'
import { Button, Dialog, ErrorNote, Field, Loading } from '../components/ui'
import { pageHelp } from '../help/pages'
import { usePreference } from '../preferences'
import { accountsQuery } from '../queries'
import { taxLinesQuery, TaxLineSelect } from '../tax'

type Account = Schemas['AccountInfo']

export const accountTypes: Record<Schemas['AccountType'], string> = {
  Bank: 'Bank', AccountsReceivable: 'Accounts receivable', OtherCurrentAsset: 'Other current asset', FixedAsset: 'Equipment and property',
  CreditCard: 'Credit card', AccountsPayable: 'Accounts payable', CurrentLiability: 'Owed within a year', LongTermLiability: 'Owed over more than a year',
  Equity: "Owners' equity", Income: 'Income', CostOfServices: 'Cost of services', Expense: 'Expense', OtherIncome: 'Other income', OtherExpense: 'Other expense',
}

export function Accounts() {
  const accounts = useQuery(accountsQuery)
  const [editing, setEditing] = useState<Account | 'new' | null>(null)
  const [showInactive, setShowInactive] = useState(false)
  const [reviewed, setReviewed] = usePreference('reviewedAccounts', 'no')
  useEffect(() => { if (reviewed !== 'yes') setReviewed('yes') }, [reviewed, setReviewed])

  const columns = useMemo<ColumnDef<Account>[]>(() => [
    { accessorKey: 'number', header: 'Number' },
    { accessorKey: 'name', header: 'Name', cell: ({ row: { original: a } }) => <span>{a.name}{!a.isActive && <span className="ml-2 text-xs text-slate-500 dark:text-slate-400">(inactive)</span>}<span className="block text-xs text-slate-500 dark:text-slate-400">{a.description}</span></span> },
    { id: 'type', header: 'Type', accessorFn: (a) => accountTypes[a.type] },
    { id: 'edit', header: '', enableSorting: false, meta: { right: true }, cell: ({ row: { original: a } }) => <Button variant="ghost" aria-label={`Edit ${a.name}`} onClick={() => setEditing(a)}>Edit</Button> },
  ], [])

  const rows = useMemo(() => (accounts.data ?? []).filter((a) => showInactive || a.isActive), [accounts.data, showInactive])

  return (
    <>
      <PageHeader title="Chart of accounts" term="Chart of accounts" plain="The buckets your money is tracked in." help={pageHelp.accounts}
        actions={<><Link to="/tax-lines"><Button>Tax lines</Button></Link><Button variant="primary" onClick={() => setEditing('new')}>New account</Button></>} />
      <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={showInactive} onChange={(e) => setShowInactive(e.target.checked)} /> Show inactive accounts</label>
      <ErrorNote error={accounts.error} />
      {accounts.isPending ? <Loading /> : <DataTable data={rows} columns={columns} label="Accounts" />}
      {editing && <AccountForm account={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
    </>
  )
}

function AccountForm({ account, onClose }: { account: Account | null; onClose: () => void }) {
  const client = useQueryClient()
  const [form, setForm] = useState<Schemas['AccountInput']>(account
    ? { number: account.number, name: account.name, type: account.type, description: account.description, isActive: account.isActive, taxLine: account.taxLine }
    : { number: '', name: '', type: 'Expense', description: '', isActive: true })
  const lines = useQuery(taxLinesQuery)
  const fixed = account !== null && account.role !== 'None'

  const save = useMutation({
    mutationFn: () => account
      ? unwrap(api.PUT('/api/accounts/{id}', { params: { path: { id: account.id } }, body: form }))
      : unwrap(api.POST('/api/accounts', { body: form })),
    onSuccess: async () => { await client.invalidateQueries(); onClose() },
  })

  return (
    <Dialog title={account ? `Edit ${account.name}` : 'New account'} onClose={onClose}>
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <Field label="Name">{(id) => <input id={id} className="input" required autoFocus value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} />}</Field>
        <Field label="Type" hint={fixed ? "Smart Ledger relies on this account, so its type can't change." : 'Decides which report the account appears on.'}>
          {(id) => (
            <select id={id} className="input" disabled={fixed} value={form.type} onChange={(e) => setForm({ ...form, type: e.target.value as Schemas['AccountType'], taxLine: null })}>
              {Object.entries(accountTypes).filter(([key]) => key !== 'AccountsReceivable' || form.type === key).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
            </select>
          )}
        </Field>
        <Field label="Number (optional)">{(id) => <input id={id} className="input" value={form.number} onChange={(e) => setForm({ ...form, number: e.target.value })} />}</Field>
        <Field label="What goes in it">{(id) => <input id={id} className="input" value={form.description} onChange={(e) => setForm({ ...form, description: e.target.value })} />}</Field>
        {lines.data && <TaxLineSelect type={form.type} value={form.taxLine ?? null} lines={lines.data} onChange={(taxLine) => setForm({ ...form, taxLine })} />}
        {account && !fixed && (
          <label className="flex items-center gap-2 text-sm">
            <input type="checkbox" checked={form.isActive} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} /> Active
            <Tip>Turn this off to hide the account from new entries.  Past reports keep it.</Tip>
          </label>
        )}
        <ErrorNote error={save.error} />
        <div className="flex justify-end gap-2">
          <Button onClick={onClose}>Cancel</Button>
          <Button type="submit" variant="primary" disabled={save.isPending}>Save</Button>
        </div>
      </form>
    </Dialog>
  )
}
