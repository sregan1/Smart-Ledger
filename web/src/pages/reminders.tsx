import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { api, unwrap, type Schemas } from '../api/client'
import { Warnings } from '../components/email'
import { PageHeader } from '../components/help'
import { ReminderDialog } from '../components/reminder'
import { Button, EmptyState, ErrorNote, Loading, SuccessNote } from '../components/ui'
import { formatDate, formatDateTime, formatMoney } from '../format'
import { pageHelp } from '../help/pages'
import { remindersQuery } from '../sales'

type Due = Schemas['ReminderDue']

export function Reminders() {
  const due = useQuery(remindersQuery)
  const client = useQueryClient()
  const [open, setOpen] = useState<Due | null>(null)
  const [sentTo, setSentTo] = useState('')
  const skip = useMutation({
    mutationFn: (d: Due) => unwrap(api.POST('/api/reminders/{invoiceId}/skip', { params: { path: { invoiceId: d.invoiceId } }, body: { days: d.stageDays } })),
    onSuccess: () => client.invalidateQueries(),
  })
  return (
    <>
      <Link to="/invoices" className="text-sm underline underline-offset-2">All invoices</Link>
      <PageHeader title="Reminders" plain="Friendly nudges for invoices that are late." help={pageHelp.reminders} actions={<Link to="/settings/email"><Button>Change wording</Button></Link>} />
      <ErrorNote error={due.error ?? skip.error} />
      {sentTo && <SuccessNote>Reminder sent to {sentTo}.</SuccessNote>}
      {due.isPending ? <Loading /> : due.data?.length === 0 ? <EmptyState title="No reminders to send">When an invoice you sent is late, a reminder shows up here, already written.</EmptyState> : (
        <ul className="space-y-3">
          {due.data?.map((d) => (
            <li key={d.invoiceId} className="card space-y-3">
              <div className="flex flex-wrap items-center gap-3">
                <div className="mr-auto">
                  <p className="font-semibold">{d.customerName}, {formatMoney(d.balance)}</p>
                  <p className="text-sm text-slate-600 dark:text-slate-400"><Link className="underline underline-offset-2" to="/invoices/$id" params={{ id: String(d.invoiceId) }}>Invoice {d.number}</Link> was due {formatDate(d.dueDate)}, {d.daysLate === 1 ? 'one day' : `${d.daysLate} days`} ago.{d.lastReminder && `  Last reminder: ${formatDateTime(d.lastReminder)}.`}</p>
                </div>
                <Button variant="ghost" disabled={skip.isPending} onClick={() => skip.mutate(d)} aria-label={`Skip the reminder for invoice ${d.number}`}>Skip</Button>
                <Button variant="primary" onClick={() => { setSentTo(''); setOpen(d) }}>Read and send</Button>
              </div>
              <Warnings items={d.warnings} />
            </li>
          ))}
        </ul>
      )}
      {open && <ReminderDialog id={open.invoiceId} number={open.number} onClose={() => setOpen(null)} onSent={(to) => { setOpen(null); setSentTo(to) }} />}
    </>
  )
}
