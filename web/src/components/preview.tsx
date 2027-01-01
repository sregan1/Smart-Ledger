import type { Schemas } from '../api/client'
import { formatMoney } from '../format'

/** "What will this do?"  Plain English first, with debits and credits one click further. */
export function EffectPreview({ lines, note, title = 'When you save:' }: { lines: Schemas['EffectLine'][]; note?: string; title?: string }) {
  return (
    <div role="status" className="rounded-lg border border-sky-300 bg-sky-50 p-4 text-sm dark:border-sky-900 dark:bg-sky-950/40">
      <p className="mb-2 font-semibold">{title}</p>
      <ul className="list-disc space-y-1 pl-5">{lines.map((l, i) => <li key={i}>{l.explanation}</li>)}</ul>
      {note && <p className="mt-2">{note}</p>}
      <details className="mt-3">
        <summary className="cursor-pointer font-medium">Show debits and credits</summary>
        <table className="mt-2 w-full">
          <thead><tr className="text-left text-xs uppercase"><th>Account</th><th className="text-right">Debit</th><th className="text-right">Credit</th></tr></thead>
          <tbody>{lines.map((l, i) => (
            <tr key={i}>
              <td>{l.accountName}</td>
              <td className="text-right tabular-nums">{l.debit ? formatMoney(l.debit) : ''}</td>
              <td className="text-right tabular-nums">{l.credit ? formatMoney(l.credit) : ''}</td>
            </tr>
          ))}</tbody>
        </table>
      </details>
    </div>
  )
}
