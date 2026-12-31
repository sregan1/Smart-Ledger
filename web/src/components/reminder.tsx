import { api, unwrap } from '../api/client'
import { SendDialog } from './email'

/** Writes the reminder that fits how late the invoice is. */
export function ReminderDialog({ id, number, onClose, onSent }: { id: number; number: string; onClose: () => void; onSent: (to: string) => void }) {
  const path = { params: { path: { invoiceId: id } } }
  return (
    <SendDialog title={`Reminder for invoice ${number}`} about={['reminder', id]} onClose={onClose} onSent={onSent}
      load={async () => { const d = await unwrap(api.GET('/api/reminders/{invoiceId}', path)); return { email: d.email, warnings: d.about.warnings } }}
      send={(body) => unwrap(api.POST('/api/reminders/{invoiceId}', { ...path, body }))} />
  )
}
