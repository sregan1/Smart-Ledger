import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, Outlet, useNavigate } from '@tanstack/react-router'
import { Archive, ArrowLeftRight, Banknote, BookOpen, CalendarCheck, ChartColumn, CreditCard, FileMinus, FileText, History, Home, Landmark, ListChecks, LogOut, Moon, NotebookPen, Package, Plus, Receipt, Settings, Store, Sun, Users, Wallet } from 'lucide-react'
import { api, unwrap } from '../api/client'
import { glossary } from '../help/glossary'
import { initialTheme, usePreference } from '../preferences'
import { accountsQuery, customersQuery, sessionQuery } from '../queries'
import { salesQuery } from '../sales'
import { vendorsQuery } from '../spending'
import { Button } from './ui'

const groups = [
  { title: '', items: [{ to: '/', label: 'Home', icon: Home }] },
  { title: 'Money in', items: [
    { to: '/invoices', label: 'Invoices', icon: FileText },
    { to: '/payments', label: 'Payments', icon: Banknote },
    { to: '/deposits', label: 'Deposits', icon: Landmark },
    { to: '/credit-memos', label: 'Credit memos', icon: FileMinus },
    { to: '/customers', label: 'Customers', icon: Users },
    { to: '/services', label: 'Services', icon: Package },
  ] },
  { title: 'Money out', items: [
    { to: '/expenses', label: 'Expenses', icon: Receipt },
    { to: '/transfers', label: 'Transfers', icon: ArrowLeftRight },
    { to: '/vendors', label: 'Vendors', icon: Store },
  ] },
  { title: 'Your books', items: [
    { to: '/bank', label: 'Bank activity', icon: CreditCard },
    { to: '/reconcile', label: 'Reconcile', icon: ListChecks },
    { to: '/month-end', label: 'Month-end checklist', icon: CalendarCheck },
    { to: '/reports', label: 'Reports', icon: ChartColumn },
    { to: '/accounts', label: 'Chart of accounts', icon: Wallet },
    { to: '/journal', label: 'Journal entries', icon: NotebookPen },
    { to: '/history', label: 'History', icon: History },
    { to: '/backups', label: 'Backups', icon: Archive },
  ] },
  { title: '', items: [
    { to: '/glossary', label: 'Glossary', icon: BookOpen },
    { to: '/settings', label: 'Settings', icon: Settings },
  ] },
] as const
const nav = groups.flatMap((g) => [...g.items])

export function Shell() {
  const session = useQuery(sessionQuery)
  const client = useQueryClient()
  const [theme, setTheme] = usePreference('theme', initialTheme())

  const toggleTheme = () => {
    const next = theme === 'dark' ? 'light' : 'dark'
    document.documentElement.classList.toggle('dark', next === 'dark')
    setTheme(next)
  }

  async function signOut() {
    await unwrap(api.POST('/api/logout'))
    client.removeQueries({ predicate: (q) => q.queryKey[0] !== 'session' })
    await client.resetQueries(sessionQuery)
  }

  return (
    <div className="flex min-h-screen flex-col md:flex-row">
      <a href="#main" className="sr-only focus:not-sr-only focus:absolute focus:z-30 focus:bg-white focus:p-2 dark:focus:bg-slate-900">Skip to content</a>
      <nav aria-label="Main" className="print:hidden shrink-0 border-b border-slate-200 bg-white p-3 md:w-60 md:border-r md:border-b-0 dark:border-slate-800 dark:bg-slate-900">
        <p className="px-2 text-lg font-bold text-emerald-700 dark:text-emerald-400">Smart Ledger</p>
        <p className="mb-3 truncate px-2 text-xs text-slate-500 dark:text-slate-400">{session.data?.companyName}</p>
        <NewMenu />
        <div className="mt-3 flex flex-wrap gap-1 md:block md:space-y-3">
          {groups.map((g, i) => (
            <ul key={i} aria-label={g.title || undefined} className="contents md:block">
              {g.title && <li aria-hidden className="hidden px-2 pb-1 text-xs font-semibold text-slate-500 md:block dark:text-slate-400">{g.title}</li>}
              {g.items.map(({ to, label, icon: Icon }) => (
                <li key={to}>
                  <Link to={to} className="flex items-center gap-3 rounded-md px-2 py-1.5 text-sm hover:bg-slate-100 dark:hover:bg-slate-800"
                    activeProps={{ className: 'bg-emerald-100 font-semibold text-emerald-900 dark:bg-emerald-950 dark:text-emerald-200' }}>
                    <Icon size={17} /> {label}
                  </Link>
                </li>
              ))}
            </ul>
          ))}
        </div>
      </nav>
      <div className="min-w-0 flex-1">
        <div className="flex items-center gap-2 border-b border-slate-200 bg-white px-4 py-2 print:hidden dark:border-slate-800 dark:bg-slate-900">
          <Search />
          <Button variant="ghost" className="ml-auto" onClick={toggleTheme} aria-label={theme === 'dark' ? 'Use light theme' : 'Use dark theme'}>
            {theme === 'dark' ? <Sun size={17} /> : <Moon size={17} />}
          </Button>
          <Button variant="ghost" className="whitespace-nowrap" onClick={signOut}><LogOut size={17} /> Sign out</Button>
        </div>
        <main id="main" className="mx-auto max-w-5xl space-y-5 p-4 md:p-6"><Outlet /></main>
      </div>
    </div>
  )
}

function NewMenu() {
  const [open, setOpen] = useState(false)
  const navigate = useNavigate()
  return (
    <div className="relative" onBlur={(e) => { if (!e.currentTarget.contains(e.relatedTarget)) setOpen(false) }} onKeyDown={(e) => { if (e.key === 'Escape') setOpen(false) }}>
      <Button variant="primary" className="w-full" aria-expanded={open} onClick={() => setOpen(!open)}><Plus size={17} /> New</Button>
      {open && (
        <div className="absolute z-20 mt-1 w-full rounded-md border border-slate-200 bg-white p-1 shadow-lg dark:border-slate-700 dark:bg-slate-800">
          {([['Invoice', '/invoices/new'], ['Payment', '/payments/new'], ['Expense', '/expenses/new'], ['Deposit', '/deposits/new'], ['Credit memo', '/credit-memos/new']] as const).map(([label, to]) => (
            <button key={to} type="button" className="w-full rounded px-2 py-2 text-left text-sm hover:bg-slate-100 dark:hover:bg-slate-700"
              onClick={() => { setOpen(false); void navigate({ to }) }}>{label}</button>
          ))}
          {([['Transfer', '/transfers'], ['Customer', '/customers'], ['Vendor', '/vendors'], ['Service', '/services'], ['Journal entry', '/journal']] as const).map(([label, to]) => (
            <button key={to} type="button" className="w-full rounded px-2 py-2 text-left text-sm hover:bg-slate-100 dark:hover:bg-slate-700"
              onClick={() => { setOpen(false); void navigate({ to, search: { new: true } }) }}>{label}</button>
          ))}
        </div>
      )}
    </div>
  )
}

function Search() {
  const [text, setText] = useState('')
  const navigate = useNavigate()
  const accounts = useQuery(accountsQuery)
  const customers = useQuery(customersQuery)
  const invoices = useQuery(salesQuery('Invoice'))
  const vendors = useQuery(vendorsQuery)
  const q = text.trim().toLowerCase()
  const results = q === '' ? [] : [
    ...nav.filter((n) => n.label.toLowerCase().includes(q)).map((n) => ({ label: n.label, kind: 'Page', to: n.to })),
    ...(invoices.data ?? []).filter((i) => i.number.toLowerCase().includes(q)).map((i) => ({ label: `${i.number} · ${i.customerName}`, kind: 'Invoice', to: '/invoices/$id' as const, params: { id: String(i.id) } })),
    ...(customers.data ?? []).filter((c) => `${c.name} ${c.companyName}`.toLowerCase().includes(q)).map((c) => ({ label: c.name, kind: 'Customer', to: '/customers' as const })),
    ...(vendors.data ?? []).filter((v) => v.name.toLowerCase().includes(q)).map((v) => ({ label: v.name, kind: 'Vendor', to: '/vendors' as const })),
    ...(accounts.data ?? []).filter((a) => `${a.number} ${a.name}`.toLowerCase().includes(q)).map((a) => ({ label: a.name, kind: 'Account', to: '/accounts' as const })),
    ...glossary.filter((g) => `${g.term} ${g.plain}`.toLowerCase().includes(q)).map((g) => ({ label: g.term, kind: 'Glossary', to: '/glossary' as const })),
  ].slice(0, 8)

  return (
    <div className="relative w-full max-w-sm">
      <input className="input" type="search" placeholder="Search invoices, customers, and more" aria-label="Search" value={text}
        onChange={(e) => setText(e.target.value)} onKeyDown={(e) => { if (e.key === 'Escape') setText('') }} />
      {q !== '' && (
        <ul className="absolute z-20 mt-1 w-full rounded-md border border-slate-200 bg-white p-1 shadow-lg dark:border-slate-700 dark:bg-slate-800">
          {results.length === 0 && <li className="px-2 py-2 text-sm text-slate-500 dark:text-slate-400">Nothing found.</li>}
          {results.map((r) => (
            <li key={r.kind + r.label}>
              <button type="button" className="flex w-full justify-between rounded px-2 py-2 text-left text-sm hover:bg-slate-100 dark:hover:bg-slate-700"
                onClick={() => { setText(''); void navigate('params' in r ? { to: r.to, params: r.params } : { to: r.to }) }}>
                {r.label}<span className="text-xs text-slate-500 dark:text-slate-400">{r.kind}</span>
              </button>
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}
