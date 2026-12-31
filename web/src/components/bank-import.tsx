import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { api, unwrap, type Schemas } from '../api/client'
import type { BankAccount } from '../bank'
import { formatDate, formatMoney } from '../format'
import { readText } from './import'
import { Button, Dialog, ErrorNote, SuccessNote } from './ui'

type Columns = Schemas['CsvColumns']
type Key = Exclude<keyof Columns, 'flipSign'>
const fields: { key: Key; label: string }[] = [
  { key: 'date', label: 'Date' }, { key: 'description', label: 'Description' }, { key: 'amount', label: 'Amount' },
  { key: 'moneyIn', label: 'or, money in' }, { key: 'moneyOut', label: 'and money out' }, { key: 'checkNumber', label: 'Check number (optional)' },
]

export function BankImport({ account, onClose, onDone }: { account: BankAccount; onClose: () => void; onDone: () => void }) {
  const client = useQueryClient()
  const [file, setFile] = useState({ fileName: '', text: '' })
  const run = useMutation({
    mutationFn: (body: Schemas['BankImportRequest']) => unwrap(api.POST('/api/bank/accounts/{id}/import', { params: { path: { id: account.id } }, body })),
    onSuccess: (r) => { if (r.applied) { void client.invalidateQueries(); onDone() } },
  })
  const r = run.data
  const remap = (patch: Partial<Columns>) => run.mutate({ ...file, columns: { ...r!.columns!, ...patch }, apply: false })
  const left = r ? r.adding - r.sorted : 0
  const out = r?.lines.filter((l) => l.amount < 0).length ?? 0

  return (
    <Dialog title={`Import into ${account.name}`} wide onClose={onClose}>
      <div className="space-y-4 text-sm">
        {r?.applied ? <>
          <SuccessNote>{left === 0 ? 'Nothing is left to review.' : `${left === 1 ? 'One line is' : `${left} lines are`} ready to review.`}{r.sorted > 0 && `  Your automatic rules added ${r.sorted === 1 ? 'one' : r.sorted}.`}{r.skipping > 0 && `  Skipped ${r.skipping} you didn't need.`}</SuccessNote>
          <div className="flex justify-end"><Button variant="primary" onClick={onClose}>{left === 0 ? 'Done' : 'Review them'}</Button></div>
        </> : <>
          <p>On your bank's website, look for <b>Download</b> or <b>Export</b>, and choose QFX (Quicken), QBO (QuickBooks), OFX, or CSV.  Make sure it's for <b>{account.name}</b>.</p>
          <input type="file" accept=".csv,.ofx,.qfx,.qbo,.txt" aria-label="Choose a bank file" onChange={async (e) => {
            const chosen = e.target.files?.[0]
            e.target.value = ''
            if (!chosen) return
            const next = { fileName: chosen.name, text: await readText(chosen) }
            setFile(next)
            run.mutate({ ...next, columns: null, apply: false })
          }} />
          {file.fileName && <p>Looking at <b>{file.fileName}</b></p>}
          <ErrorNote error={run.error} />
          {r && <>
            {r.accountEnding && <p>This file is for the account ending in <b>{r.accountEnding}</b>.  Is that {account.name}?</p>}
            {r.isCsv && r.columns && <details open={r.lines.length === 0}>
              <summary className="cursor-pointer font-medium">Which column is which</summary>
              <p className="my-2 text-slate-600 dark:text-slate-400">Smart Ledger will remember this for next time.</p>
              <div className="grid gap-2 sm:grid-cols-2">
                {fields.map((f) => (
                  <label key={f.key} className="flex items-center justify-between gap-2"><span>{f.label}</span>
                    <select className="input max-w-48" value={r.columns![f.key] ?? -1} onChange={(e) => {
                      const column = Number(e.target.value) < 0 ? null : Number(e.target.value)
                      // One signed amount, or two separate columns, but never both.
                      remap({ [f.key]: column, ...(column !== null && f.key === 'amount' ? { moneyIn: null, moneyOut: null } : column !== null && f.key.startsWith('money') ? { amount: null } : {}) })
                    }}>
                      <option value={-1}>Not in file</option>
                      {r.headers.map((h, i) => h && <option key={i} value={i}>{h}</option>)}
                    </select>
                  </label>
                ))}
              </div>
              {r.columns.amount !== null && <label className="mt-3 flex items-center gap-2"><input type="checkbox" checked={r.columns.flipSign} onChange={(e) => remap({ flipSign: e.target.checked })} /> Money in and money out are the wrong way around</label>}
            </details>}
            {r.lines.length > 0 && <>
              <p className="font-medium" role="status">{r.adding} new, {r.skipping} skipped.  {out} money out, {r.lines.length - out} money in.</p>
              <p className="text-slate-600 dark:text-slate-400">{account.isCard ? 'Purchases should be negative, and payments to the card positive.' : 'Money you spent should be negative, and money you received positive.'}</p>
              <div className="max-h-64 overflow-auto rounded border border-slate-200 dark:border-slate-800">
                <table className="w-full" aria-label="Preview">
                  <thead className="text-left"><tr><th className="px-2 py-1">Date</th><th className="px-2 py-1">Description</th><th className="px-2 py-1 text-right">Amount</th><th className="px-2 py-1">Note</th></tr></thead>
                  <tbody>{r.lines.map((l) => (
                    <tr key={l.row} className={`border-t border-slate-100 dark:border-slate-800 ${l.isNew ? '' : 'text-slate-500 dark:text-slate-400'}`}>
                      <td className="px-2 py-1 whitespace-nowrap">{formatDate(l.date)}</td><td className="px-2 py-1">{l.description}</td>
                      <td className="px-2 py-1 text-right tabular-nums">{formatMoney(l.amount)}</td><td className="px-2 py-1">{l.isNew ? l.note : `Skip: ${l.note}`}</td>
                    </tr>
                  ))}</tbody>
                </table>
              </div>
            </>}
            {r.problems.length > 0 && <details><summary className="cursor-pointer font-medium">{r.problems.length === 1 ? 'One row' : `${r.problems.length} rows`} can't be used</summary>
              <ul className="mt-2 list-disc pl-5">{r.problems.map((p, i) => <li key={i}>Row {p.row}, {p.text}: {p.reason}</li>)}</ul></details>}
          </>}
          <div className="flex justify-end gap-2">
            <Button onClick={onClose}>Cancel</Button>
            <Button variant="primary" disabled={!r || r.adding === 0 || run.isPending} onClick={() => run.mutate({ ...file, columns: r!.columns, apply: true })}>Import {r?.adding || ''}</Button>
          </div>
        </>}
      </div>
    </Dialog>
  )
}
