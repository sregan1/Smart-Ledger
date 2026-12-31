import { queryOptions } from '@tanstack/react-query'
import { api, unwrap, type Schemas } from './api/client'

export type SaleKind = 'Invoice' | 'CreditMemo'
export type Sale = Schemas['SaleInfo']
export type SalesInput = Schemas['SalesInput']

const id = (value: number) => ({ params: { path: { id: value } } })

/** Invoices and credit memos work the same way at two addresses. */
export const saleCalls = {
  Invoice: {
    list: (customerId?: number) => unwrap(api.GET('/api/invoices', { params: { query: { customerId } } })),
    get: (n: number) => unwrap(api.GET('/api/invoices/{id}', id(n))),
    next: () => unwrap(api.GET('/api/invoices/next-number')),
    preview: (body: SalesInput) => unwrap(api.POST('/api/invoices/preview', { body })),
    create: (body: SalesInput) => unwrap(api.POST('/api/invoices', { body })),
    update: (n: number, body: SalesInput) => unwrap(api.PUT('/api/invoices/{id}', { ...id(n), body })),
    void: (n: number, body: Schemas['VoidRequest']) => unwrap(api.POST('/api/invoices/{id}/void', { ...id(n), body })),
  },
  CreditMemo: {
    list: (customerId?: number) => unwrap(api.GET('/api/credit-memos', { params: { query: { customerId } } })),
    get: (n: number) => unwrap(api.GET('/api/credit-memos/{id}', id(n))),
    next: () => unwrap(api.GET('/api/credit-memos/next-number')),
    preview: (body: SalesInput) => unwrap(api.POST('/api/credit-memos/preview', { body })),
    create: (body: SalesInput) => unwrap(api.POST('/api/credit-memos', { body })),
    update: (n: number, body: SalesInput) => unwrap(api.PUT('/api/credit-memos/{id}', { ...id(n), body })),
    void: (n: number, body: Schemas['VoidRequest']) => unwrap(api.POST('/api/credit-memos/{id}/void', { ...id(n), body })),
  },
}

export const saleKinds = {
  Invoice: { name: 'invoice', title: 'Invoice', list: '/invoices', create: '/invoices/new', view: '/invoices/$id', edit: '/invoices/$id/edit', api: '/api/invoices' },
  CreditMemo: { name: 'credit memo', title: 'Credit memo', list: '/credit-memos', create: '/credit-memos/new', view: '/credit-memos/$id', edit: '/credit-memos/$id/edit', api: '/api/credit-memos' },
} as const

export const salesQuery = (kind: SaleKind, customerId?: number) =>
  queryOptions({ queryKey: ['sales', kind, customerId ?? 'all'], queryFn: () => saleCalls[kind].list(customerId) })
export const saleQuery = (kind: SaleKind, n: number) => queryOptions({ queryKey: ['sale', kind, n], queryFn: () => saleCalls[kind].get(n) })

export const emailsQuery = (kind: SaleKind, n: number) => queryOptions({
  queryKey: ['emails', kind, n],
  queryFn: () => unwrap(kind === 'Invoice' ? api.GET('/api/invoices/{id}/emails', id(n)) : api.GET('/api/credit-memos/{id}/emails', id(n))),
})

export const statusText: Record<Schemas['SalesStatus'], string> = {
  NotSent: 'Not sent', Sent: 'Sent', PartlyPaid: 'Partly paid', Paid: 'Paid', Overdue: 'Overdue', Void: 'Void', Unused: 'Unused', PartlyUsed: 'Partly used', Used: 'Used',
}
