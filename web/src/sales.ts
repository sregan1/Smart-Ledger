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

export type EstimateInfo = Schemas['EstimateInfo']
/** Everything the editor can write.  An estimate uses the same form as an invoice. */
export type DocKind = SaleKind | 'Estimate'
export type Editable = Pick<Sale, 'id' | 'version' | 'number' | 'date' | 'dueDate' | 'termName' | 'customerId' | 'billTo' | 'message' | 'taxPercent' | 'tax' | 'lines' | 'showTime' | 'estimateId' | 'estimateNumber'> & { applied: unknown[] }

export const docKinds = {
  ...saleKinds,
  Estimate: { name: 'estimate', title: 'Estimate', list: '/estimates', create: '/estimates/new', view: '/estimates/$id', edit: '/estimates/$id/edit', api: '/api/estimates' },
} as const

const editable = (e: EstimateInfo): Editable => ({
  id: e.summary.id, version: e.version, number: e.summary.number, date: e.summary.date, dueDate: e.summary.expiresOn, termName: '', customerId: e.summary.customerId, billTo: e.billTo, message: e.message,
  taxPercent: e.taxPercent, tax: e.tax, showTime: false, estimateId: null, estimateNumber: '', applied: [],
  lines: e.lines.map((l) => ({ ...l, projectId: null, projectName: '', isFee: false, timeIds: [], costIds: [], estimateLine: null })),
})

/** What the editor needs from each kind. */
export const docCalls: Record<DocKind, { get: (n: number) => Promise<Editable>; next: () => Promise<Schemas['NextNumber']>; create: (body: SalesInput) => Promise<Editable>; update: (n: number, body: SalesInput) => Promise<Editable> }> = {
  Invoice: saleCalls.Invoice,
  CreditMemo: saleCalls.CreditMemo,
  Estimate: {
    get: async (n) => editable(await unwrap(api.GET('/api/estimates/{id}', id(n)))),
    next: () => unwrap(api.GET('/api/estimates/next-number')),
    create: async (body) => editable(await unwrap(api.POST('/api/estimates', { body }))),
    update: async (n, body) => editable(await unwrap(api.PUT('/api/estimates/{id}', { ...id(n), body }))),
  },
}

export const estimatesQuery = queryOptions({ queryKey: ['estimates'], queryFn: () => unwrap(api.GET('/api/estimates')) })
export const estimateQuery = (n: number) => queryOptions({ queryKey: ['estimate', n], queryFn: () => unwrap(api.GET('/api/estimates/{id}', id(n))) })
export const estimateStatus: Record<Schemas['EstimateStatus'], string> = { Draft: 'Not sent', Sent: 'Waiting for an answer', Accepted: 'Accepted', Declined: 'Declined', Expired: 'Expired', Invoiced: 'Invoiced' }

export const salesQuery = (kind: SaleKind, customerId?: number) =>
  queryOptions({ queryKey: ['sales', kind, customerId ?? 'all'], queryFn: () => saleCalls[kind].list(customerId) })
export const saleQuery = (kind: SaleKind, n: number) => queryOptions({ queryKey: ['sale', kind, n], queryFn: () => saleCalls[kind].get(n) })

/** Emailing works the same way for each kind of document. */
export const emailCalls: Record<DocKind, { draft: (n: number) => Promise<Schemas['EmailDraft']>; send: (n: number, body: Schemas['EmailRequest']) => Promise<unknown>; history: (n: number) => Promise<Schemas['EmailInfo'][]> }> = {
  Invoice: {
    draft: (n) => unwrap(api.GET('/api/invoices/{id}/email', id(n))), send: (n, body) => unwrap(api.POST('/api/invoices/{id}/email', { ...id(n), body })), history: (n) => unwrap(api.GET('/api/invoices/{id}/emails', id(n))),
  },
  CreditMemo: {
    draft: (n) => unwrap(api.GET('/api/credit-memos/{id}/email', id(n))), send: (n, body) => unwrap(api.POST('/api/credit-memos/{id}/email', { ...id(n), body })), history: (n) => unwrap(api.GET('/api/credit-memos/{id}/emails', id(n))),
  },
  Estimate: {
    draft: (n) => unwrap(api.GET('/api/estimates/{id}/email', id(n))), send: (n, body) => unwrap(api.POST('/api/estimates/{id}/email', { ...id(n), body })), history: (n) => unwrap(api.GET('/api/estimates/{id}/emails', id(n))),
  },
}
export const emailsQuery = (kind: DocKind, n: number) => queryOptions({ queryKey: ['emails', kind, n], queryFn: () => emailCalls[kind].history(n) })

export const statusText: Record<Schemas['SalesStatus'], string> = {
  NotSent: 'Not sent', Sent: 'Sent', PartlyPaid: 'Partly paid', Paid: 'Paid', Overdue: 'Overdue', Void: 'Void', Unused: 'Unused', PartlyUsed: 'Partly used', Used: 'Used',
}
