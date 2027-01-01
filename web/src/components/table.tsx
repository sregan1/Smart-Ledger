import { useState } from 'react'
import { flexRender, getCoreRowModel, getSortedRowModel, useReactTable, type ColumnDef, type SortingState } from '@tanstack/react-table'
import { ArrowDown, ArrowUp } from 'lucide-react'

declare module '@tanstack/react-table' {
  // eslint-disable-next-line @typescript-eslint/no-unused-vars
  interface ColumnMeta<TData, TValue> { right?: boolean }
}

/** Names for columns whose heading is left blank because what's in them speaks for itself, unless you can't see it. */
const unseen: Record<string, string> = { edit: 'Actions', actions: 'Actions', pay: 'Actions', files: 'Attachments' }

export function DataTable<T>({ data, columns, label }: { data: T[]; columns: ColumnDef<T>[]; label: string }) {
  const [sorting, setSorting] = useState<SortingState>([])
  const table = useReactTable({ data, columns, state: { sorting }, onSortingChange: setSorting, getCoreRowModel: getCoreRowModel(), getSortedRowModel: getSortedRowModel() })
  return (
    <div className="card relative overflow-x-auto p-0">
      <table className="w-full text-sm" aria-label={label}>
        <thead className="border-b border-slate-200 text-left dark:border-slate-800">
          {table.getHeaderGroups().map((group) => (
            <tr key={group.id}>{group.headers.map((h) => {
              const sorted = h.column.getIsSorted(), isBlank = h.column.columnDef.header === ''
              return (
                <th key={h.id} className={`px-4 py-2 font-semibold ${h.column.columnDef.meta?.right ? 'text-right' : ''}`}
                  aria-sort={sorted === 'asc' ? 'ascending' : sorted === 'desc' ? 'descending' : undefined}>
                  {isBlank ? <span className="sr-only">{unseen[h.column.id] ?? 'Status'}</span> : h.column.getCanSort()
                    ? <button type="button" className="inline-flex items-center gap-1" onClick={h.column.getToggleSortingHandler()}>
                        {flexRender(h.column.columnDef.header, h.getContext())}
                        {sorted === 'asc' && <ArrowUp size={13} />}{sorted === 'desc' && <ArrowDown size={13} />}
                      </button>
                    : flexRender(h.column.columnDef.header, h.getContext())}
                </th>
              )
            })}</tr>
          ))}
        </thead>
        <tbody>
          {table.getRowModel().rows.map((row) => (
            <tr key={row.id} className="border-b border-slate-100 last:border-0 dark:border-slate-800">
              {row.getVisibleCells().map((cell) => (
                <td key={cell.id} className={`px-4 py-2 ${cell.column.columnDef.meta?.right ? 'text-right tabular-nums' : ''}`}>
                  {flexRender(cell.column.columnDef.cell, cell.getContext())}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
