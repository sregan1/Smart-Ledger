import { queryOptions } from '@tanstack/react-query'
import { api, unwrap, type Schemas } from './api/client'

const id = (value: number) => ({ params: { path: { id: value } } })

export const vendorsQuery = queryOptions({ queryKey: ['vendors'], queryFn: () => unwrap(api.GET('/api/vendors')) })
export const expensesQuery = queryOptions({ queryKey: ['expenses'], queryFn: () => unwrap(api.GET('/api/expenses')) })
export const expenseQuery = (n: number) => queryOptions({ queryKey: ['expense', n], queryFn: () => unwrap(api.GET('/api/expenses/{id}', id(n))) })
export const recurringExpensesQuery = queryOptions({ queryKey: ['recurring-expenses'], queryFn: () => unwrap(api.GET('/api/recurring-expenses')) })
export const recurringExpenseQuery = (n: number) => queryOptions({ queryKey: ['recurring-expenses', n], queryFn: () => unwrap(api.GET('/api/recurring-expenses/{id}', id(n))) })
export const payrollQuery = queryOptions({ queryKey: ['payroll'], queryFn: () => unwrap(api.GET('/api/payroll')) })
export const payRunQuery = (n: number) => queryOptions({ queryKey: ['payroll', n], queryFn: () => unwrap(api.GET('/api/payroll/{id}', id(n))) })
export const payStartQuery = queryOptions({ queryKey: ['payroll', 'start'], queryFn: () => unwrap(api.GET('/api/payroll/start')), gcTime: 0 })
export const transfersQuery = queryOptions({ queryKey: ['transfers'], queryFn: () => unwrap(api.GET('/api/transfers')) })
export const transferQuery = (n: number) => queryOptions({ queryKey: ['transfer', n], queryFn: () => unwrap(api.GET('/api/transfers/{id}', id(n))) })
export const filesQuery = (n: number) => queryOptions({ queryKey: ['files', n], queryFn: () => unwrap(api.GET('/api/transactions/{id}/files', id(n))) })

type Account = Schemas['AccountInfo']
export const isPaidFrom = (a: Account) => a.type === 'Bank' || a.type === 'CreditCard'

/** Categories for spending, most common first. */
export const categoryGroups = [
  { label: 'Spending', types: ['Expense', 'CostOfServices', 'OtherExpense'] },
  { label: 'Things you own', types: ['FixedAsset', 'OtherCurrentAsset'] },
  { label: 'Paying down what you owe', types: ['CurrentLiability', 'LongTermLiability', 'AccountsPayable'] },
  { label: "Owners' stake", types: ['Equity'] },
  { label: 'Income', types: ['Income', 'OtherIncome'] },
] as const
export const isCategory = (a: Account) => !isPaidFrom(a) && a.type !== 'AccountsReceivable' && a.role !== 'UndepositedFunds'
