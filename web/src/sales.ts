import { queryOptions } from '@tanstack/react-query'
import { api, unwrap, type Schemas } from './api/client'
import type { Paid } from './components/paid'
import { addDays, formatDate, today } from './format'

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
export type DocKind = SaleKind | 'Estimate' | 'Recurring' | 'SalesReceipt'
/** The kinds that can be emailed. */
export type MailKind = Exclude<DocKind, 'Recurring' | 'SalesReceipt'>
/** When a recurring invoice repeats. */
export type Repeat = Pick<Schemas['RecurringInput'], 'every' | 'lastDate' | 'isActive'>
export type Editable = Pick<Sale, 'id' | 'version' | 'number' | 'date' | 'dueDate' | 'termName' | 'customerId' | 'billTo' | 'message' | 'taxPercent' | 'tax' | 'lines' | 'showTime' | 'estimateId' | 'estimateNumber' | 'poNumber' | 'payLink' | 'own'> & { applied: unknown[]; repeat?: Repeat; receipt?: Sale['receipt'] }

export const docKinds = {
  ...saleKinds,
  Estimate: { name: 'estimate', title: 'Estimate', list: '/estimates', create: '/estimates/new', view: '/estimates/$id', edit: '/estimates/$id/edit', api: '/api/estimates' },
  Recurring: { name: 'recurring invoice', title: 'Recurring invoice', list: '/recurring', create: '/recurring/new', view: '/recurring/$id', edit: '/recurring/$id/edit', api: '/api/recurring' },
  // Once saved, it's an invoice that came with its payment.
  SalesReceipt: { name: 'sales receipt', title: 'Sales receipt', list: '/invoices', create: '/sales-receipts/new', view: '/invoices/$id', edit: '/invoices/$id/edit', api: '/api/invoices' },
} as const

const editable = (e: EstimateInfo): Editable => ({
  id: e.summary.id, version: e.version, number: e.summary.number, date: e.summary.date, dueDate: e.summary.expiresOn, termName: '', customerId: e.summary.customerId, billTo: e.billTo, message: e.message,
  taxPercent: e.taxPercent, tax: e.tax, poNumber: e.poNumber, own: e.own, payLink: null, showTime: false, estimateId: null, estimateNumber: '', applied: [],
  lines: e.lines.map((l) => ({ ...l, projectId: null, projectName: '', isFee: false, timeIds: [], costIds: [], estimateLine: null, tagId: null, tagName: '' })),
})

export type RecurringInfo = Schemas['RecurringInfo']
const editableRecurring = (r: RecurringInfo): Editable => ({
  id: r.summary.id, version: r.version, number: r.summary.name, date: r.firstDate, dueDate: addDays(r.firstDate, r.dueDays), termName: r.termName, customerId: r.summary.customerId, billTo: r.billTo, message: r.message,
  taxPercent: r.taxPercent, tax: 0, poNumber: r.poNumber, own: r.own, payLink: r.payLink, showTime: false, estimateId: null, estimateNumber: '', applied: [], repeat: { every: r.summary.every, lastDate: r.lastDate, isActive: r.summary.isActive },
  lines: r.lines.map((l) => ({ ...l, amount: 0, projectName: '', isFee: false, timeIds: [], costIds: [], estimateLine: null, tagName: '' })),
})
/** The form's version of a saved one, for changing just the schedule. */
export const recurringBody = (r: RecurringInfo, change: Partial<Repeat>): Schemas['RecurringInput'] => {
  const e = editableRecurring(r)
  return { ...e.repeat!, ...change, invoice: { ...e, overrideReason: null, tax: null } }
}

/** What the editor needs from each kind. */
export const docCalls: Record<DocKind, { get: (n: number) => Promise<Editable>; next: () => Promise<Schemas['NextNumber']>; create: (body: SalesInput, repeat: Repeat, paid: Paid) => Promise<Editable>; update: (n: number, body: SalesInput, repeat: Repeat, paid: Paid) => Promise<Editable> }> = {
  Recurring: {
    get: async (n) => editableRecurring(await unwrap(api.GET('/api/recurring/{id}', id(n)))),
    next: async () => ({ number: '' }),
    create: async (invoice, repeat) => editableRecurring(await unwrap(api.POST('/api/recurring', { body: { ...repeat, invoice } }))),
    update: async (n, invoice, repeat) => editableRecurring(await unwrap(api.PUT('/api/recurring/{id}', { ...id(n), body: { ...repeat, invoice } }))),
  },
  Invoice: saleCalls.Invoice,
  SalesReceipt: {
    ...saleCalls.Invoice,
    create: (sale, _, paid) => unwrap(api.POST('/api/sales-receipts', { body: { sale, ...paid } })),
    update: (n, sale, _, paid) => unwrap(api.PUT('/api/sales-receipts/{id}', { ...id(n), body: { sale, ...paid } })),
  },
  CreditMemo: saleCalls.CreditMemo,
  Estimate: {
    get: async (n) => editable(await unwrap(api.GET('/api/estimates/{id}', id(n)))),
    next: () => unwrap(api.GET('/api/estimates/next-number')),
    create: async (body) => editable(await unwrap(api.POST('/api/estimates', { body }))),
    update: async (n, body) => editable(await unwrap(api.PUT('/api/estimates/{id}', { ...id(n), body }))),
  },
}

export const receiptCalls = {
  preview: (sale: SalesInput, paid: Paid) => unwrap(api.POST('/api/sales-receipts/preview', { body: { sale, ...paid } })),
  pdf: (sale: SalesInput, paid: Paid) => unwrap(api.POST('/api/sales-receipts/preview-pdf', { body: { sale, ...paid } })),
  void: (n: number, body: Schemas['VoidRequest']) => unwrap(api.POST('/api/sales-receipts/{id}/void', { ...id(n), body })),
}

/** Draws the PDF of what's in the form, before anything is saved.  Give the id when changing a saved one. */
export const previewPdf: Record<MailKind, (body: SalesInput, n?: number) => Promise<Schemas['PdfPreview']>> = {
  Invoice: (body, n) => unwrap(api.POST('/api/invoices/preview-pdf', { body, params: { query: { id: n } } })),
  CreditMemo: (body, n) => unwrap(api.POST('/api/credit-memos/preview-pdf', { body, params: { query: { id: n } } })),
  Estimate: (body) => unwrap(api.POST('/api/estimates/preview-pdf', { body })),
}

/** Lines worked out somewhere else, to be checked in the editor before saving. */
export interface SaleStart { customerId: number; lines: Schemas['SalesLineInput'][]; showTime?: boolean; estimateId?: number; taxPercent?: number; tax?: number | null; name?: string; date?: string; dueDate?: string; termName?: string; poNumber?: string; own?: Record<string, string> }

/** Name and address for the invoice, without repeating the name if the address already starts with it. */
export function billToFor(c: Schemas['CustomerInfo']) {
  const name = c.companyName || c.name
  const first = c.billingAddress.split('\n')[0].trim().toLowerCase()
  return (first === name.toLowerCase() || first === c.name.toLowerCase() ? [c.billingAddress] : [name, c.billingAddress]).filter(Boolean).join('\n')
}

/** Where income goes when nothing says otherwise. */
export const usualIncome = (accounts: Schemas['AccountInfo'][]) => {
  const income = accounts.filter((a) => a.isActive && (a.type === 'Income' || a.type === 'OtherIncome'))
  return (income.find((a) => a.name === 'Consulting Income') ?? income[0])?.id ?? 0
}

/** An invoice for paying another one late.  It's dated today, and due right away. */
export const lateFee = (of: Sale, amount: number, accounts: Schemas['AccountInfo'][]): SaleStart => ({
  customerId: of.customerId, date: today(), dueDate: today(), termName: '', taxPercent: 0, poNumber: of.poNumber,
  lines: [{
    serviceId: null, description: `Late fee on invoice ${of.number}, which was due ${formatDate(of.dueDate)}`, quantity: 1, rate: amount, taxable: false, projectId: null, tagId: null, isFee: false, timeIds: [], costIds: [], estimateLine: null,
    accountId: accounts.find((a) => a.isActive && (a.type === 'Income' || a.type === 'OtherIncome') && /late fee|finance charge/i.test(a.name))?.id ?? usualIncome(accounts),
  }],
})

export const recurringQuery = queryOptions({ queryKey: ['recurring'], queryFn: () => unwrap(api.GET('/api/recurring')) })
export const recurringOneQuery = (n: number) => queryOptions({ queryKey: ['recurring', n], queryFn: () => unwrap(api.GET('/api/recurring/{id}', id(n))) })
export const remindersQuery = queryOptions({ queryKey: ['reminders'], queryFn: () => unwrap(api.GET('/api/reminders')) })
export const everyText: Record<Schemas['Every'], string> = { Week: 'Every week', Month: 'Every month', Quarter: 'Every three months', Year: 'Every year' }

export const estimatesQuery = queryOptions({ queryKey: ['estimates'], queryFn: () => unwrap(api.GET('/api/estimates')) })
export const estimateQuery = (n: number) => queryOptions({ queryKey: ['estimate', n], queryFn: () => unwrap(api.GET('/api/estimates/{id}', id(n))) })
export const estimateStatus: Record<Schemas['EstimateStatus'], string> = { Draft: 'Not sent', Sent: 'Waiting for an answer', Accepted: 'Accepted', Declined: 'Declined', Expired: 'Expired', Invoiced: 'Invoiced' }

export const salesQuery = (kind: SaleKind, customerId?: number) =>
  queryOptions({ queryKey: ['sales', kind, customerId ?? 'all'], queryFn: () => saleCalls[kind].list(customerId) })
export const saleQuery = (kind: SaleKind, n: number) => queryOptions({ queryKey: ['sale', kind, n], queryFn: () => saleCalls[kind].get(n) })

/** Emailing works the same way for each kind of document. */
export const emailCalls: Record<MailKind, { draft: (n: number) => Promise<Schemas['EmailDraft']>; send: (n: number, body: Schemas['EmailRequest']) => Promise<unknown>; history: (n: number) => Promise<Schemas['EmailInfo'][]> }> = {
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
export const emailsQuery = (kind: MailKind, n: number) => queryOptions({ queryKey: ['emails', kind, n], queryFn: () => emailCalls[kind].history(n) })

export const statusText: Record<Schemas['SalesStatus'], string> = {
  NotSent: 'Not sent', Sent: 'Sent', PartlyPaid: 'Partly paid', Paid: 'Paid', Overdue: 'Overdue', Void: 'Void', Unused: 'Unused', PartlyUsed: 'Partly used', Used: 'Used', WrittenOff: 'Written off',
}
