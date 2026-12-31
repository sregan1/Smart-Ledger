import { queryOptions } from '@tanstack/react-query'
import { api, unwrap, type Schemas } from './api/client'
import { toCents } from './format'

const id = (value: number) => ({ params: { path: { id: value } } })

export const paymentsQuery = (customerId?: number) => queryOptions({
  queryKey: ['payments', customerId ?? 'all'], queryFn: () => unwrap(api.GET('/api/payments', { params: { query: { customerId } } })),
})
export const paymentQuery = (n: number) => queryOptions({ queryKey: ['payment', n], queryFn: () => unwrap(api.GET('/api/payments/{id}', id(n))) })
export const depositsQuery = queryOptions({ queryKey: ['deposits'], queryFn: () => unwrap(api.GET('/api/deposits')) })
export const depositQuery = (n: number) => queryOptions({ queryKey: ['deposit', n], queryFn: () => unwrap(api.GET('/api/deposits/{id}', id(n))) })
export const availableQuery = (depositId?: number) => queryOptions({
  queryKey: ['deposits-available', depositId ?? 'new'], queryFn: () => unwrap(api.GET('/api/deposits/available', { params: { query: { depositId } } })),
})

export const methodText: Record<Schemas['PaymentMethod'], string> = { Check: 'Check', Ach: 'ACH', Wire: 'Wire', Card: 'Card', Cash: 'Cash', Other: 'Other' }
/** What is written on the payment itself, such as "Check 1042". */
export const describePayment = (p: { method: Schemas['PaymentMethod']; reference: string }) => `${methodText[p.method]} ${p.reference}`.trim()

/** A customer's unpaid invoices, oldest due first.  `extra` adds back what the payment being edited already covers. */
export const openInvoices = (invoices: Schemas['SaleSummary'][], customerId: number, extra: (invoiceId: number) => number = () => 0) => invoices.filter((i) => i.customerId === customerId)
  .map((i) => ({ ...i, owed: toCents(i.balance) + extra(i.id) })).filter((i) => i.owed > 0 && i.status !== 'Void').sort((a, b) => a.dueDate.localeCompare(b.dueDate) || a.id - b.id)

export function spreadOldestFirst(open: { id: number; owed: number }[], cents: number) {
  const result: Record<number, string> = {}
  if (Number.isNaN(cents)) return result
  for (const i of open) {
    const part = Math.min(cents, i.owed)
    if (part <= 0) break
    result[i.id] = (part / 100).toFixed(2)
    cents -= part
  }
  return result
}
