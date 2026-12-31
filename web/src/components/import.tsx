import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { api, unwrap, type Schemas } from '../api/client'
import { Button, Dialog, ErrorNote, SuccessNote } from './ui'

/** QuickBooks often saves CSV files in the older Windows encoding, which would garble accented names. */
export async function readText(file: File) {
  const bytes = await file.arrayBuffer()
  try { return new TextDecoder('utf-8', { fatal: true }).decode(bytes) } catch { return new TextDecoder('windows-1252').decode(bytes) }
}

const howTo = {
  Customers: 'In QuickBooks Desktop, open the Customer Center, choose Excel, then Export Customer List, and save as a CSV file.',
  Services: 'In QuickBooks Desktop, open Lists, then Item List, choose Excel at the bottom, then Export All Items, and save as a CSV file.',
  Vendors: 'In QuickBooks Desktop, open the Vendor Center, choose Excel, then Export Vendor List, and save as a CSV file.',
}

export function ImportDialog({ kind, onClose }: { kind: Schemas['ImportKind']; onClose: () => void }) {
  const client = useQueryClient()
  const [csv, setCsv] = useState('')
  const what = kind.toLowerCase()

  const run = useMutation({
    mutationFn: (request: { csv: string; mapping: Record<string, number> | null; apply: boolean }) =>
      unwrap(api.POST('/api/import/{kind}', { params: { path: { kind } }, body: request })),
    onSuccess: (result) => { if (result.applied) void client.invalidateQueries() },
  })
  const result = run.data
  const counted = (n: number) => `${n} ${n === 1 ? what.slice(0, -1) : what}`

  const remap = (key: string, column: number) => {
    const mapping: Record<string, number> = { ...(result!.mapping as Record<string, number>) }
    if (column < 0) delete mapping[key]; else mapping[key] = column
    run.mutate({ csv, mapping, apply: false })
  }

  return (
    <Dialog title={`Import ${what}`} wide onClose={onClose}>
      <div className="space-y-4 text-sm">
        {result?.applied ? <>
          <SuccessNote>Imported {counted(result.importing)}.{result.skipping > 0 && `  Skipped ${result.skipping}.`}</SuccessNote>
          <div className="flex justify-end"><Button variant="primary" onClick={onClose}>Done</Button></div>
        </> : <>
          <p>{howTo[kind]}  A spreadsheet saved as CSV works too.  Importing only adds new {what}; it never changes ones you already have.{kind === 'Customers' && '  Balances are not imported; unpaid invoices are entered separately.'}</p>
          <input type="file" accept=".csv,text/csv" aria-label="Choose a CSV file" onChange={async (e) => {
            const file = e.target.files?.[0]
            e.target.value = ''
            if (!file) return
            const text = await readText(file)
            setCsv(text)
            run.mutate({ csv: text, mapping: null, apply: false })
          }} />
          <ErrorNote error={run.error} />
          {result && <>
            <details open={result.rows.length === 0}>
              <summary className="cursor-pointer font-medium">Which column is which</summary>
              <div className="mt-2 grid gap-2 sm:grid-cols-2">
                {result.fields.map((f) => (
                  <label key={f.key} className="flex items-center justify-between gap-2">
                    <span>{f.label}{f.required && ' (required)'}</span>
                    <select className="input max-w-48" value={(result.mapping as Record<string, number>)[f.key] ?? -1} onChange={(e) => remap(f.key, Number(e.target.value))}>
                      <option value={-1}>Not in file</option>
                      {result.headers.map((h, i) => h && <option key={i} value={i}>{h}</option>)}
                    </select>
                  </label>
                ))}
              </div>
            </details>
            <p className="font-medium" role="status">{result.importing} will be imported, {result.skipping} will be skipped.</p>
            <div className="max-h-64 overflow-auto rounded border border-slate-200 dark:border-slate-800">
              <table className="w-full" aria-label="Preview">
                <thead className="text-left"><tr><th className="px-2 py-1">Row</th><th className="px-2 py-1">Name</th><th className="px-2 py-1">What happens</th></tr></thead>
                <tbody>{result.rows.map((r) => (
                  <tr key={r.line} className="border-t border-slate-100 dark:border-slate-800">
                    <td className="px-2 py-1">{r.line}</td>
                    <td className="px-2 py-1">{r.name}</td>
                    <td className="px-2 py-1">{r.willImport ? 'Import' : 'Skip'}{r.note && `: ${r.note}`}</td>
                  </tr>
                ))}</tbody>
              </table>
            </div>
          </>}
          <div className="flex justify-end gap-2">
            <Button onClick={onClose}>Cancel</Button>
            <Button variant="primary" disabled={!result || result.importing === 0 || run.isPending}
              onClick={() => run.mutate({ csv, mapping: result!.mapping as Record<string, number>, apply: true })}>
              Import {result?.importing || ''}
            </Button>
          </div>
        </>}
      </div>
    </Dialog>
  )
}
