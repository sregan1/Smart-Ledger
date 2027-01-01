import { Fragment } from 'react'
import { useQuery } from '@tanstack/react-query'
import { createRootRoute, createRoute, createRouter, RouterProvider, useParams } from '@tanstack/react-router'
import { Shell } from './components/shell'
import { ErrorNote, Loading } from './components/ui'
import { BankGuide } from './guided/bank'
import { BillGuide } from './guided/bill'
import { CardGuide } from './guided/card'
import { CloseGuide } from './guided/close'
import { Guides } from './guided/list'
import { PaidGuide } from './guided/paid'
import { YearGuide } from './guided/year'
import { Accounts } from './pages/accounts'
import { SignIn, Setup } from './pages/auth'
import { Backups } from './pages/backups'
import { Bank, BankRules } from './pages/bank'
import { BankConnection } from './pages/bank-connection'
import { Customers } from './pages/customers'
import { DepositEditor, Deposits, DepositView } from './pages/deposits'
import { EmailConnected, EmailSettings } from './pages/email-settings'
import { EstimateList, EstimateView } from './pages/estimates'
import { ExpenseEditor, Expenses, ExpenseView } from './pages/expenses'
import { PaymentEditor, Payments, PaymentView } from './pages/payments'
import { ProjectView, Projects } from './pages/projects'
import { BillEditor, BillPaymentEditor, BillPaymentView, Bills, BillView, PayBill } from './pages/bills'
import { LoanEdit, LoanList, LoanNew, LoanView } from './pages/loans'
import { EquipmentAdd, EquipmentEdit, EquipmentList, EquipmentView, WriteOffPage } from './pages/equipment'
import { Payroll, PayRunEditor, PayRunView } from './pages/payroll'
import { RecurringExpenseEditor, RecurringExpenses, RecurringExpenseView } from './pages/recurring-expenses'
import { RecurringList, RecurringNew, RecurringView } from './pages/recurring'
import { Statements } from './pages/statements'
import { Reminders } from './pages/reminders'
import { RefundView } from './pages/refund'
import { LedgerView, ReportPage, Reports } from './pages/reports'
import { Receipts } from './pages/receipts'
import { Reconcile, ReconcileWork } from './pages/reconcile'
import { InvoiceNew, SaleEditor } from './pages/sales-editor'
import { Accountant } from './pages/accountant'
import { CleanUp } from './pages/clean-up'
import { SalesList } from './pages/sales-list'
import { SaleView } from './pages/sales-view'
import { Services } from './pages/services'
import { Glossary, History } from './pages/reference'
import { Home } from './pages/home'
import { MonthEnd } from './pages/month-end'
import { Move } from './pages/move'
import { Budgets } from './pages/budgets'
import { QuickBooks } from './pages/quickbooks'
import { TaxLines } from './pages/tax-lines'
import { Journal } from './pages/journal'
import { LookPage } from './pages/look'
import { Settings } from './pages/settings'
import { Start } from './pages/start'
import { Time } from './pages/time'
import { Transfers } from './pages/transfers'
import { Unbilled } from './pages/unbilled'
import { Vendors } from './pages/vendors'
import { sessionQuery } from './queries'

const root = createRootRoute({ component: Shell, notFoundComponent: () => <p>That page doesn't exist.  Choose one from the menu.</p> })
const page = <P extends string>(path: P, component: () => React.ReactNode) => createRoute({ getParentRoute: () => root, path, component })

/** A page whose "new" form can be opened from the menu, or that can start on one customer or saved report. */
const formPage = <P extends string>(path: P, component: () => React.ReactNode) => createRoute({
  getParentRoute: () => root, path, component,
  validateSearch: (s: Record<string, unknown>): { new?: boolean; customer?: number; project?: number; adjusting?: boolean; saved?: number; tag?: number; fee?: number; amount?: number } => ({ ...(Number(s.fee) > 0 && Number(s.amount) > 0 ? { fee: Number(s.fee), amount: Number(s.amount) } : {}), ...(s.tag !== undefined && Number(s.tag) >= 0 ? { tag: Number(s.tag) } : {}), ...(Number(s.saved) > 0 ? { saved: Number(s.saved) } : {}), ...(s.new ? { new: true } : {}), ...(s.adjusting ? { adjusting: true } : {}), ...(Number(s.customer) > 0 ? { customer: Number(s.customer) } : {}), ...(Number(s.project) > 0 ? { project: Number(s.project) } : {}) }),
})

/** A page about one saved thing.  The key keeps one from showing another's details. */
const byId = <P extends string>(path: P, render: (id: number) => React.ReactNode) => page(path, function ById() {
  const id = Number(useParams({ strict: false }).id)
  return <Fragment key={id}>{render(id)}</Fragment>
})

const router = createRouter({
  routeTree: root.addChildren([
    page('/', Home),
    page('/guide', Guides),
    page('/guide/bill', BillGuide),
    page('/guide/paid', PaidGuide),
    page('/guide/bank', BankGuide),
    page('/guide/card', CardGuide),
    page('/guide/close', CloseGuide),
    page('/guide/year', YearGuide),
    page('/invoices', () => <SalesList key="Invoice" kind="Invoice" />),
    formPage('/invoices/new', InvoiceNew),
    byId('/invoices/$id', (id) => <SaleView kind="Invoice" id={id} />),
    byId('/invoices/$id/edit', (id) => <SaleEditor kind="Invoice" id={id} />),
    page('/sales-receipts/new', () => <SaleEditor key="SalesReceipt" kind="SalesReceipt" />),
    page('/credit-memos', () => <SalesList key="CreditMemo" kind="CreditMemo" />),
    page('/credit-memos/new', () => <SaleEditor key="CreditMemo" kind="CreditMemo" />),
    byId('/credit-memos/$id', (id) => <SaleView kind="CreditMemo" id={id} />),
    byId('/credit-memos/$id/edit', (id) => <SaleEditor kind="CreditMemo" id={id} />),
    page('/reminders', Reminders),
    page('/statements', Statements),
    page('/recurring', RecurringList),
    formPage('/recurring/new', RecurringNew),
    byId('/recurring/$id', (id) => <RecurringView id={id} />),
    byId('/recurring/$id/edit', (id) => <SaleEditor kind="Recurring" id={id} />),
    page('/estimates', EstimateList),
    page('/estimates/new', () => <SaleEditor key="Estimate" kind="Estimate" />),
    byId('/estimates/$id', (id) => <EstimateView id={id} />),
    byId('/estimates/$id/edit', (id) => <SaleEditor kind="Estimate" id={id} />),
    page('/payments', Payments),
    page('/payments/new', () => <PaymentEditor />),
    byId('/invoices/$id/pay', (id) => <PaymentEditor invoice={id} />),
    byId('/payments/$id', (id) => <PaymentView id={id} />),
    byId('/payments/$id/edit', (id) => <PaymentEditor id={id} />),
    byId('/refunds/$id', (id) => <RefundView id={id} />),
    page('/deposits', Deposits),
    page('/deposits/new', () => <DepositEditor />),
    byId('/deposits/$id', (id) => <DepositView id={id} />),
    byId('/deposits/$id/edit', (id) => <DepositEditor id={id} />),
    page('/expenses', Expenses),
    page('/expenses/new', () => <ExpenseEditor />),
    page('/receipts', Receipts),
    byId('/expenses/$id', (id) => <ExpenseView id={id} />),
    byId('/expenses/$id/edit', (id) => <ExpenseEditor id={id} />),
    page('/bank', Bank),
    page('/bank/rules', BankRules),
    page('/clean-up', CleanUp),
    page('/accountant', Accountant),
    page('/bank/connection', BankConnection),
    page('/month-end', MonthEnd),
    page('/reconcile', Reconcile),
    byId('/reconcile/$id', (id) => <ReconcileWork id={id} />),
    page('/bills', Bills),
    page('/bills/new', () => <BillEditor key="bill" />),
    page('/bills/credit', () => <BillEditor key="credit" isCredit />),
    byId('/bills/$id', (id) => <BillView id={id} />),
    byId('/bills/$id/edit', (id) => <BillEditor id={id} />),
    byId('/bills/$id/pay', (id) => <PayBill id={id} />),
    byId('/bill-payments/$id', (id) => <BillPaymentView id={id} />),
    byId('/bill-payments/$id/edit', (id) => <BillPaymentEditor id={id} />),
    page('/equipment', EquipmentList),
    page('/equipment/add/$source/$account', EquipmentAdd),
    page('/equipment/year/$year', WriteOffPage),
    byId('/equipment/$id', (id) => <EquipmentView id={id} />),
    byId('/equipment/$id/edit', (id) => <EquipmentEdit id={id} />),
    page('/loans', LoanList),
    page('/loans/new', LoanNew),
    byId('/loans/$id', (id) => <LoanView id={id} />),
    byId('/loans/$id/edit', (id) => <LoanEdit id={id} />),
    page('/payroll', Payroll),
    page('/payroll/new', () => <PayRunEditor />),
    byId('/payroll/$id', (id) => <PayRunView id={id} />),
    byId('/payroll/$id/edit', (id) => <PayRunEditor id={id} />),
    page('/recurring-expenses', RecurringExpenses),
    page('/recurring-expenses/new', () => <RecurringExpenseEditor />),
    byId('/recurring-expenses/$id', (id) => <RecurringExpenseView id={id} />),
    byId('/recurring-expenses/$id/edit', (id) => <RecurringExpenseEditor id={id} />),
    formPage('/transfers', Transfers),
    formPage('/vendors', Vendors),
    page('/accounts', Accounts),
    page('/tax-lines', TaxLines),
    page('/budgets', Budgets),
    formPage('/customers', Customers),
    formPage('/services', Services),
    formPage('/journal', Journal),
    formPage('/time', Time),
    formPage('/unbilled', Unbilled),
    formPage('/projects', Projects),
    byId('/projects/$id', (id) => <ProjectView id={id} />),
    page('/reports', Reports),
    formPage('/reports/$kind', ReportPage),
    formPage('/reports/ledger/$account/$from/$to/$basis', LedgerView),
    page('/backups', Backups),
    page('/history', History),
    page('/glossary', Glossary),
    page('/start', Start),
    page('/quickbooks', QuickBooks),
    page('/move', Move),
    page('/settings', Settings),
    page('/settings/email', EmailSettings),
    page('/settings/look', LookPage),
    page('/email-connected', EmailConnected),
  ]),
})

declare module '@tanstack/react-router' {
  interface Register { router: typeof router }
}

export function App() {
  const session = useQuery(sessionQuery)
  if (session.isPending) return <div className="p-8"><Loading /></div>
  if (session.isError) return <div className="mx-auto max-w-md p-8"><ErrorNote error={session.error} /></div>
  if (session.data.setupNeeded) return <Setup />
  if (!session.data.userName) return <SignIn />
  return <RouterProvider router={router} />
}
