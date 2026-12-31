import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useNavigate, useSearch } from '@tanstack/react-router'
import type { ColumnDef } from '@tanstack/react-table'
import { api, unwrap, type Schemas } from '../api/client'
import { PageHeader } from '../components/help'
import { useClosedPeriod } from '../components/override'
import { EffectPreview } from '../components/preview'
import { DataTable } from '../components/table'
import { Button, Dialog, EmptyState, ErrorNote, Field, Loading } from '../components/ui'
import { VoidDialog } from '../components/void'
import { formatDate, formatMoney, parseAmount, today } from '../format'
import { pageHelp } from '../help/pages'
import { accountsQuery } from '../queries'
import { isPaidFrom, transfersQuery } from '../spending'

type Transfer = Schemas['TransferInfo']

export function Transfers() {
  const transfers = useQuery(transfersQuery)
  const search = useSearch({ from: '/transfers' })
  const navigate = useNavigate()
  const [editing, setEditing] = useState<Transfer | null>(null)
  const [voiding, setVoiding] = useState<Transfer | null>(null)
  const add = () => void navigate({ to: '/transfers', search: { new: true } })
  const columns = useMemo<ColumnDef<Transfer>[]>(() => [
    { accessorKey: 'date', header: 'Date', cell: ({ row: { original: t } }) => formatDate(t.date) },
    { accessorKey: 'fromName', header: 'From' },
    { accessorKey: 'toName', header: 'To' },
    { accessorKey: 'memo', header: 'Note' },
    { accessorKey: 'amount', header: 'Amount', meta: { right: true }, cell: ({ row: { original: t } }) => <span className={t.isVoid ? 'line-through' : ''}>{formatMoney(t.amount)}</span> },
    { id: 'actions', header: '', enableSorting: false, meta: { right: true }, cell: ({ row: { original: t } }) => t.isVoid ? 'Void' : <><Button variant="ghost" onClick={() => setEditing(t)}>Edit</Button><Button variant="ghost" onClick={() => setVoiding(t)}>Void</Button></> },
  ], [])
  const create = <Button variant="primary" onClick={add}>New transfer</Button>
  return (
    <>
      <PageHeader title="Transfers" plain="Moving money between your own accounts, and paying off credit cards." help={pageHelp.transfers} actions={create} />
      <ErrorNote error={transfers.error} />
      {transfers.isPending ? <Loading /> : transfers.data?.length === 0
        ? <EmptyState title="No transfers yet" action={create}>Use a transfer to pay your credit card, move money to savings, or take money out as an owner.  None of these are expenses.</EmptyState>
        : transfers.data && <DataTable data={transfers.data} columns={columns} label="Transfers" />}
      {(search.new || editing) && <TransferForm key={editing?.id ?? 'new'} transfer={editing} onClose={() => { setEditing(null); void navigate({ to: '/transfers', search: {} }) }} />}
      {voiding && <VoidDialog what="transfer" onClose={() => setVoiding(null)} run={(overrideReason) => unwrap(api.POST('/api/transfers/{id}/void', { params: { path: { id: voiding.id } }, body: { version: voiding.version, overrideReason } }))} />}
    </>
  )
}

function TransferForm({ transfer, onClose }: { transfer: Transfer | null; onClose: () => void }) {
  const client = useQueryClient()
  const accounts = useQuery(accountsQuery)
  const closed = useClosedPeriod()
  const [form, setForm] = useState({ date: transfer?.date ?? today(), from: transfer?.fromAccountId ?? 0, to: transfer?.toAccountId ?? 0, amount: transfer?.amount.toFixed(2) ?? '', reference: transfer?.reference ?? '', memo: transfer?.memo ?? '' })
  const body = (overrideReason: string | null): Schemas['TransferInput'] => {
    const amount = parseAmount(form.amount)
    if (Number.isNaN(amount)) throw new Error("The amount isn't a number.  Use digits, such as 500.00.")
    return { date: form.date, fromAccountId: form.from, toAccountId: form.to, amount, reference: form.reference, memo: form.memo, version: transfer?.version ?? 0, overrideReason }
  }
  const preview = useMutation({ mutationFn: async () => unwrap(api.POST('/api/transfers/preview', { body: body(null) })) })
  const save = useMutation({
    mutationFn: () => closed.run(async (reason) => unwrap(transfer ? api.PUT('/api/transfers/{id}', { params: { path: { id: transfer.id } }, body: body(reason) }) : api.POST('/api/transfers', { body: body(reason) })),
      () => { void client.invalidateQueries(); onClose() }),
  })
  const change = (patch: Partial<typeof form>) => { preview.reset(); save.reset(); setForm({ ...form, ...patch }) }
  const own = (accounts.data ?? []).filter((a) => a.isActive || a.id === form.from || a.id === form.to)
  const others = own.filter((a) => ['LongTermLiability', 'CurrentLiability', 'Equity', 'OtherCurrentAsset', 'FixedAsset'].includes(a.type) && !['UndepositedFunds', 'RetainedEarnings', 'OpeningBalanceEquity'].includes(a.role))
  const picker = (key: 'from' | 'to', label: string) => (
    <Field label={label}>{(id) => (
      <select id={id} className="input" required value={form[key] || ''} onChange={(e) => change({ [key]: Number(e.target.value) })}>
        <option value="">Choose an account</option>
        <optgroup label="Banks and cards">{own.filter(isPaidFrom).map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}</optgroup>
        <optgroup label="Owners, loans, and other">{others.map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}</optgroup>
      </select>
    )}</Field>
  )
  return (
    <Dialog title={transfer ? 'Edit transfer' : 'New transfer'} wide onClose={onClose}>
      <form className="space-y-4" onSubmit={(e) => { e.preventDefault(); save.mutate() }}>
        <div className="grid gap-3 sm:grid-cols-2">
          {picker('from', 'From')}{picker('to', 'To')}
          <Field label="Amount">{(id) => <input id={id} className="input text-right" inputMode="decimal" required value={form.amount} onChange={(e) => change({ amount: e.target.value })} />}</Field>
          <Field label="Date">{(id) => <input id={id} className="input" type="date" required value={form.date} onChange={(e) => change({ date: e.target.value })} />}</Field>
          <Field label="Reference (optional)">{(id) => <input id={id} className="input" maxLength={40} value={form.reference} onChange={(e) => change({ reference: e.target.value })} />}</Field>
          <Field label="Note (optional)">{(id) => <input id={id} className="input" value={form.memo} onChange={(e) => change({ memo: e.target.value })} />}</Field>
        </div>
        {preview.data && <EffectPreview lines={preview.data} />}
        <ErrorNote error={preview.error ?? save.error} />
        <div className="flex flex-wrap justify-end gap-2">
          <Button className="mr-auto" disabled={preview.isPending} onClick={() => preview.mutate()}>What will this do?</Button>
          <Button onClick={onClose}>Cancel</Button><Button type="submit" variant="primary" disabled={save.isPending}>Save transfer</Button>
        </div>
      </form>
      {closed.dialog}
    </Dialog>
  )
}
