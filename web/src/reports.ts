import { queryOptions } from '@tanstack/react-query'
import { api, unwrap, type Schemas } from './api/client'
import { addDays } from './format'

export type Kind = Schemas['ReportKind']
export type Report = Schemas['Report']
export type Compare = Schemas['ReportCompare']
export interface Options { from: string; to: string; cashBasis?: boolean; compare: Compare; accountId?: number; detail: boolean; hide?: string[]; /** Only what has this tag, or zero for what has none. */ tagId?: number; /** For a report you design. */ design?: Design; /** What to call one you designed. */ title?: string }
/** Leave out what isn't chosen. */
export type Design = Partial<Schemas['ReportDesign']>
export type Dates = Schemas['ReportDates']
export type Saved = Schemas['SavedReportInfo']
export const savedReportsQuery = queryOptions({ queryKey: ['saved-reports'], queryFn: () => unwrap(api.GET('/api/saved-reports')) })

export const reportList: { kind: Kind; name: string; about: string; term?: string; oneDay?: boolean; compare?: boolean; months?: boolean; detail?: string; noBasis?: boolean; now?: boolean; ever?: boolean; account?: boolean; tags?: boolean; design?: boolean }[] = [
  { kind: 'ProfitAndLoss', name: 'Profit & Loss', term: 'Profit & Loss', about: 'What you earned, what you spent, and what was left.', compare: true, months: true, tags: true },
  { kind: 'BalanceSheet', name: 'Balance Sheet', term: 'Balance Sheet', about: 'What the business has, what it owes, and the owners\' share, on one day.', oneDay: true, compare: true },
  { kind: 'CashFlow', name: 'Cash Flow', term: 'Cash flow', about: 'Why the money in the bank changed by more or less than your profit.', compare: true, months: true },
  { kind: 'Budget', name: 'Budget vs. Actual', term: 'Budget', about: 'What you planned, what happened, and what\'s left.' },
  { kind: 'Aging', name: 'Unpaid Invoices by Age', term: 'Aging', about: 'Who owes you money, and how late it is.', oneDay: true, detail: 'Show each invoice', noBasis: true },
  { kind: 'UnpaidBills', name: 'Unpaid Bills by Age', about: 'Who you owe, and how late it is.', oneDay: true, detail: 'Show each bill', noBasis: true },
  { kind: 'IncomeByCustomer', name: 'Income by Customer', about: 'Where your income comes from.', compare: true, months: true, detail: 'Show each entry' },
  { kind: 'ExpensesByVendor', name: 'Expenses by Vendor', about: 'Who you spend the most with.', compare: true, months: true, detail: 'Show each entry' },
  { kind: 'ProjectProfit', name: 'Profit by Project', about: 'Which customers and projects make you money, and what you earn for each hour.', detail: 'Show each category', ever: true },
  { kind: 'TimeByProject', name: 'Time by Project', about: 'Where your hours went.', detail: 'Show each entry', noBasis: true },
  { kind: 'UnbilledWork', name: 'Unbilled Work', about: 'What you\'ve done or bought for customers and not billed yet, as of now.', oneDay: true, now: true, detail: 'Show each item', noBasis: true },
  { kind: 'Estimates', name: 'Estimates', term: 'Estimate', about: 'What you\'ve offered, and what came of it.', noBasis: true },
  { kind: 'TaxSummary', name: 'Tax Summary', about: 'Your year arranged by line of the S corporation tax return, Form 1120-S.', compare: true },
  { kind: 'MissingReceipts', name: 'Charges Without a Receipt', about: 'Larger charges with no receipt attached.', noBasis: true },
  { kind: 'Payroll', name: 'Payroll Summary', about: 'Each payday by quarter, to check against your provider\'s totals.', noBasis: true },
  { kind: 'Form1099', name: '1099 Totals', about: 'What you paid each vendor who may need a 1099.', detail: 'Show each payment', noBasis: true },
  { kind: 'TrialBalance', name: 'Trial Balance', term: 'Trial balance', about: 'Every account\'s balance on one day.  Your accountant may ask for it.', oneDay: true, detail: 'Show adjusting entries separately' },
  { kind: 'YourOwn', name: 'Design Your Own', about: 'List or add up income and costs the way you want: by customer, vendor, project, category, or amount.', design: true, ever: true },
  { kind: 'GeneralLedger', name: 'General Ledger', term: 'General ledger', about: 'Every entry in every account.', account: true },
]

const query = (o: Options) => ({ To: o.to, From: o.from || undefined, CashBasis: o.cashBasis, Compare: o.compare, AccountId: o.accountId, Detail: o.detail, Hide: o.hide?.length ? o.hide : undefined, TagId: o.tagId, Title: o.title, ...(o.design && { Show: o.design.show, Group: o.design.group, Order: o.design.order, CustomerId: o.design.customerId ?? undefined, VendorId: o.design.vendorId ?? undefined, ProjectId: o.design.projectId ?? undefined, Least: o.design.least ?? undefined, Most: o.design.most ?? undefined, Words: o.design.words, Columns: o.design.columns?.length ? o.design.columns : undefined }) })
export const loadReport = (kind: Kind, o: Options) => unwrap(api.GET('/api/reports/{kind}', { params: { path: { kind }, query: query(o) } }))
export const fileUrl = (kind: Kind, o: Options, format: 'pdf' | 'excel') => {
  const search = new URLSearchParams()
  for (const [key, value] of Object.entries(query(o))) if (value !== undefined) for (const v of Array.isArray(value) ? value : [value]) search.append(key, String(v))
  return `/api/reports/${kind}/${format}?${search}`
}

/** Common date ranges, worked out from today and the start of the fiscal year. */
export function presets(today: string, yearStartMonth: number): { key: Dates; label: string; from: string; to: string }[] {
  const [y, m] = today.split('-').map(Number)
  const first = (year: number, month: number) => { const n = year * 12 + month - 1; return `${Math.floor(n / 12)}-${String((n % 12) + 1).padStart(2, '0')}-01` }
  const span = (key: Dates, label: string, year: number, month: number, length: number) => ({ key, label, from: first(year, month), to: addDays(first(year, month + length), -1) })
  const start = m >= yearStartMonth ? y : y - 1
  const quarter = m - ((m - yearStartMonth + 12) % 3)
  return [
    span('ThisMonth', 'This month', y, m, 1), span('LastMonth', 'Last month', y, m - 1, 1), span('ThisQuarter', 'This quarter', y, quarter, 3), span('LastQuarter', 'Last quarter', y, quarter - 3, 3),
    { key: 'ThisYearToDate', label: 'This year to date', from: first(start, yearStartMonth), to: today }, span('ThisYear', 'This year', start, yearStartMonth, 12), span('LastYear', 'Last year', start - 1, yearStartMonth, 12),
  ]
}

/** How a one-day report's date moves along. */
export const oneDayDates: { key: Dates; label: string }[] = [
  { key: 'ThisYearToDate', label: 'Today' }, { key: 'LastMonth', label: 'The end of last month' }, { key: 'LastQuarter', label: 'The end of last quarter' }, { key: 'LastYear', label: 'The end of last year' },
]
