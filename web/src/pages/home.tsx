import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { ChevronRight, Circle, CircleCheck } from 'lucide-react'
import { api, unwrap } from '../api/client'
import { MonthsChart } from '../components/chart'
import { GlossaryTip, PageHeader } from '../components/help'
import { ErrorNote, Loading } from '../components/ui'
import { linkButton } from '../components/styles'
import { formatDate, formatMoney, today } from '../format'
import { guides } from '../guided/saved'
import { pageHelp } from '../help/pages'
import { usePreference } from '../preferences'
import { backupsQuery, companyQuery, customersQuery, servicesQuery, sessionQuery } from '../queries'
import { loansQuery } from '../loans'
import { salesQuery } from '../sales'
import { taskText } from '../tasks'
import { moveNextQuery, stepNames } from './move'
import { startQuery } from './start'

export function Home() {
  const session = useQuery(sessionQuery)
  const overview = useQuery({ queryKey: ['overview', today()], queryFn: () => unwrap(api.GET('/api/overview', { params: { query: { today: today() } } })) })
  const o = overview.data
  return (
    <>
      <PageHeader title="Home" plain="Where things stand, and what to do next." help={pageHelp.home} />
      <nav aria-label="Walk me through it" className="flex flex-wrap items-center gap-2"><span className="mr-1 text-sm font-medium">Walk me through it:</span>{guides.map((g) => <Link key={g.to} to={g.to} className={linkButton}>{g.name}</Link>)}</nav>
      {session.data?.isPractice ? <Exercises /> : <Moving />}
      <ErrorNote error={overview.error} />
      {overview.isPending && <Loading />}
      {o && <>
        <section aria-label="At a glance" className="grid gap-3 sm:grid-cols-3">
          <Tile to="/bank" label="Cash in the bank" value={o.cash} note={o.waiting ? `Plus ${formatMoney(o.waiting)} in checks to deposit` : 'As recorded in your books'} />
          <Tile to="/invoices" label="Customers owe you" value={o.owed} note={o.overdueCount ? `${formatMoney(o.overdue)} is overdue` : o.unpaidCount ? 'Nothing is overdue' : 'No unpaid invoices'} alert={o.overdueCount > 0} />
          <Tile to="/reports/$kind" label="Profit this year" value={(Math.round(o.yearIncome * 100) - Math.round(o.yearSpending * 100)) / 100} note={`${formatMoney(o.yearIncome)} in, ${formatMoney(o.yearSpending)} out`} />
        </section>
        <Tasks tasks={o.tasks} />
        <div className="grid items-start gap-5 lg:grid-cols-[2fr_1fr]">
          <section className="card">
            <div className="mb-2 flex flex-wrap items-baseline justify-between gap-2"><h2 className="font-semibold">Last six months<GlossaryTip term={o.cashBasis ? 'Cash basis' : 'Accrual basis'} /></h2><Link to="/reports/$kind" params={{ kind: 'ProfitAndLoss' }} className="text-sm underline underline-offset-2">Profit & Loss</Link></div>
            {o.months.every((m) => m.income === 0 && m.spending === 0) ? <p className="text-sm text-slate-600 dark:text-slate-400">Your income and spending will show here once you've recorded some.</p> : <MonthsChart months={o.months} />}
          </section>
          <section className="card space-y-2 text-sm">
            <h2 className="font-semibold">Accounts</h2>
            <ul className="space-y-1.5">{o.places.map((p) => <li key={p.accountId} className="flex justify-between gap-3"><span>{p.name}{p.isCard && <span className="text-slate-500 dark:text-slate-400"> (you owe)</span>}</span><span className="tabular-nums">{formatMoney(p.balance)}</span></li>)}</ul>
          </section>
        </div>
      </>}
      {session.data?.isPractice === false && <GettingStarted />}
    </>
  )
}

function Moving() {
  const next = useQuery(moveNextQuery).data?.next
  if (!next) return null
  return <Link to="/move" className="card flex items-center gap-3 px-5 py-3 text-sm hover:border-emerald-600"><span><b>Moving from QuickBooks.</b>  Next: {stepNames[next].toLowerCase().replace('quickbooks', 'QuickBooks')}.</span><ChevronRight size={16} className="ml-auto shrink-0 text-slate-400" /></Link>
}

function Tile({ to, label, value, note, alert }: { to: '/bank' | '/invoices' | '/reports/$kind'; label: string; value: number; note: string; alert?: boolean }) {
  const inside = <><span className="block text-sm text-slate-600 dark:text-slate-400">{label}</span><span className="block text-2xl font-semibold">{formatMoney(value)}</span><span className={`block text-sm ${alert ? 'font-medium text-red-700 dark:text-red-400' : 'text-slate-600 dark:text-slate-400'}`}>{note}</span></>
  const look = 'card block p-4 hover:border-emerald-600'
  return to === '/reports/$kind' ? <Link to={to} params={{ kind: 'ProfitAndLoss' }} className={look}>{inside}</Link> : <Link to={to} className={look}>{inside}</Link>
}

function Tasks({ tasks }: { tasks: { kind: keyof typeof taskText; count: number; amount: number; names: string[] }[] }) {
  return (
    <section className="card p-0">
      <div className="flex items-baseline justify-between px-5 pt-4 pb-2"><h2 className="font-semibold">Needs your attention</h2><Link to="/month-end" className="text-sm underline underline-offset-2">Month-end checklist</Link></div>
      {tasks.length === 0 ? <p className="flex items-center gap-2 px-5 pb-4 text-sm"><CircleCheck size={18} className="text-emerald-600" /> You're all caught up.</p> : (
        <ul className="divide-y divide-slate-100 dark:divide-slate-800">{tasks.map((t) => (
          <li key={t.kind}><Link to={taskText[t.kind].to} className="flex items-center gap-3 px-5 py-2.5 text-sm hover:bg-slate-50 dark:hover:bg-slate-800/50">
            <span><span className="font-medium">{taskText[t.kind].todo(t)}</span><span className="block text-slate-600 dark:text-slate-400">{taskText[t.kind].why}</span></span><ChevronRight size={16} className="ml-auto shrink-0 text-slate-400" />
          </Link></li>
        ))}</ul>
      )}
    </section>
  )
}

function GettingStarted() {
  const company = useQuery(companyQuery)
  const backups = useQuery(backupsQuery)
  const customers = useQuery(customersQuery)
  const services = useQuery(servicesQuery)
  const invoices = useQuery(salesQuery('Invoice'))
  const start = useQuery(startQuery)
  const [reviewed] = usePreference('reviewedAccounts', 'no')
  const [hidden, setHidden] = usePreference('gettingStarted', 'show')
  const c = company.data
  const steps = [
    { done: true, label: 'Create your company', to: '/settings', why: 'Done during setup.' },
    { done: !!c?.address, label: 'Add your address and contact details', to: '/settings', why: 'These print on invoices.' },
    { done: !!c?.hasLogo, label: 'Upload your logo', to: '/settings', why: 'It will appear at the top of each invoice.' },
    { done: reviewed === 'yes', label: 'Look over your accounts', to: '/accounts', why: 'Rename any so they make sense to you.' },
    { done: !!start.data?.isStarted, label: 'Move from QuickBooks', to: '/move', why: 'Step by step, over as many days as you need.  A brand-new business can skip this.' },
    { done: !!customers.data?.length, label: 'Add your customers', to: '/customers', why: 'Type them in, or import your QuickBooks list.' },
    { done: !!services.data?.length, label: 'Add the services you sell', to: '/services', why: 'With your usual rates.' },
    { done: !!invoices.data?.length, label: 'Create your first invoice', to: '/invoices/new', why: 'You can void it if you were just trying it out.' },
    { done: !!backups.data?.some((b) => b.kind === 'Manual'), label: 'Make and download a backup', to: '/backups', why: 'Practice now, before you need it.' },
  ] as const
  if (hidden === 'hide' || steps.every((s) => s.done)) return null
  return (
    <section className="card">
      <div className="mb-3 flex justify-between"><h2 className="font-semibold">Getting started</h2><button type="button" className="text-sm underline underline-offset-2" onClick={() => setHidden('hide')}>Hide this list</button></div>
      <Steps steps={steps} />
    </section>
  )
}

/** Things to try in the practice company.  They match the sample data in PracticeCompany. */
function Exercises() {
  const practice = useQuery({ queryKey: ['practice'], queryFn: () => unwrap(api.GET('/api/practice')) })
  const invoices = useQuery(salesQuery('Invoice'))
  const loans = useQuery(loansQuery)
  const p = practice.data
  if (!p) return <ErrorNote error={practice.error} />
  return (
    <section className="card">
      <h2 className="mb-3 font-semibold">Things to try</h2>
      <Steps steps={[
        { done: p.linesToSort === 0, label: 'Sort the new bank lines', to: '/bank', why: 'The $6,000.00 pays Summit Dental Group\'s invoice.  The other two are a bank fee and lunch.' },
        { done: p.isReconciled, label: 'Reconcile Checking', to: '/reconcile', why: `Do this after sorting the bank lines.  The statement dated ${formatDate(p.statementDate)} ends at ${formatMoney(p.statementBalance)}.` },
        { done: !!invoices.data?.some((i) => i.customerName === 'Riverside Arts Alliance' && i.balance === 0), label: 'Record a payment', to: '/payments/new', why: 'Riverside Arts Alliance sends a check for the $750.00 it still owes.' },
        { done: !!invoices.data?.some((i) => i.customerName === 'Cedar & Stone Architects' && i.date > p.statementDate && i.status !== 'NotSent'), label: 'Finish an invoice', to: '/invoices', why: 'Open the newest one for Cedar & Stone Architects, look at its PDF, and mark it as sent.' },
        { done: p.isWorkBilled, label: 'Bill your hours', to: '/unbilled', why: 'You worked 6 hours for Cedar & Stone Architects last month, at $150.00 an hour.  Turn them into a $900.00 invoice.' },
        { done: p.isEstimateAnswered, label: 'Answer an estimate', to: '/estimates', why: 'Riverside Arts Alliance said yes to the volunteer program.  Mark it as accepted, then set up its project.' },
        { done: p.isBudgetFixed, label: 'Fix the budget', to: '/budgets', why: 'Software costs $120.00 a month, but only $100.00 was planned.  Open Computer and Software, and change each month that has a budget.' },
        { done: p.isBillPaid, label: 'Pay a bill', to: '/bills', why: 'Tidewater Printing is owed $450.00 for brochures.  Open the bill, choose Pay this bill, and compare Profit & Loss on both bases before and after.' },
        { done: !!loans.data?.loans.length, label: 'Take out a loan', to: '/loans', why: 'Say you borrowed $10,000.00 at 6%, to pay back $500.00 a month.  Add it, with the money going to Checking, then record a payment.  Only $50.00 of it is a cost.' },
        { done: p.isWrittenOff, label: 'Record depreciation', to: '/equipment', why: 'The office furniture is used up a little each year.  Choose Record it beside the year that\'s over.' },
      ]} />
    </section>
  )
}

function Steps({ steps }: { steps: readonly { done: boolean; label: string; to: '/settings' | '/accounts' | '/move' | '/customers' | '/services' | '/invoices/new' | '/backups' | '/bank' | '/reconcile' | '/payments/new' | '/invoices' | '/unbilled' | '/estimates' | '/budgets' | '/bills' | '/equipment' | '/loans'; why: string }[] }) {
  return (
    <ul className="space-y-3">
      {steps.map((s) => (
        <li key={s.label} className="flex gap-3">
          {s.done ? <CircleCheck className="shrink-0 text-emerald-600" aria-label="Done" /> : <Circle className="shrink-0 text-slate-400" aria-label="Not done" />}
          <div>
            <Link to={s.to} className="font-medium underline-offset-2 hover:underline">{s.label}</Link>
            <p className="text-sm text-slate-500 dark:text-slate-400">{s.why}</p>
          </div>
        </li>
      ))}
    </ul>
  )
}
