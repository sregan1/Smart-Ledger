import { useEffect, useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, Outlet, useLocation, useNavigate } from '@tanstack/react-router'
import { Archive, ArrowLeftRight, Banknote, BookOpen, Briefcase, CalendarCheck, CalendarSync, FileClock, HandCoins, Laptop, ChartColumn, ClipboardList, Clock, CreditCard, FileMinus, FileText, GraduationCap, Mails, History, Home, Hourglass, Landmark, ListChecks, LogOut, Moon, NotebookPen, Package, Paperclip, Percent, Plus, Receipt, Repeat, Settings, Store, Sun, Users, Target, Wallet } from 'lucide-react'
import { api, unwrap } from '../api/client'
import { BackToGuide } from '../guided/list'
import { formatDateTime } from '../format'
import { forgetGuides, guides } from '../guided/saved'
import { glossary } from '../help/glossary'
import { initialTheme, usePreference } from '../preferences'
import { projectsQuery } from '../projects'
import { accountsQuery, customersQuery, sessionQuery, updatesQuery } from '../queries'
import { estimatesQuery, salesQuery } from '../sales'
import { vendorsQuery } from '../spending'
import { TimerBox } from './timer'
import { ownWords } from './own-fields'
import { Button, Dialog, ErrorNote } from './ui'

const groups = [
  { title: '', items: [{ to: '/', label: 'Home', icon: Home }] },
  { title: 'Work', items: [
    { to: '/estimates', label: 'Estimates', icon: ClipboardList },
    { to: '/time', label: 'Time', icon: Clock },
    { to: '/projects', label: 'Projects', icon: Briefcase },
    { to: '/unbilled', label: 'Unbilled work', icon: Hourglass },
  ] },
  { title: 'Money in', items: [
    { to: '/invoices', label: 'Invoices', icon: FileText },
    { to: '/recurring', label: 'Recurring invoices', icon: Repeat },
    { to: '/payments', label: 'Payments', icon: Banknote },
    { to: '/deposits', label: 'Deposits', icon: Landmark },
    { to: '/credit-memos', label: 'Credit memos', icon: FileMinus },
    { to: '/statements', label: 'Statements', icon: Mails },
    { to: '/customers', label: 'Customers', icon: Users },
    { to: '/services', label: 'Services', icon: Package },
  ] },
  { title: 'Money out', items: [
    { to: '/expenses', label: 'Expenses', icon: Receipt },
    { to: '/bills', label: 'Bills', icon: FileClock },
    { to: '/recurring-expenses', label: 'Recurring expenses', icon: CalendarSync },
    { to: '/receipts', label: 'Receipts', icon: Paperclip },
    { to: '/payroll', label: 'Payroll', icon: HandCoins },
    { to: '/transfers', label: 'Transfers', icon: ArrowLeftRight },
    { to: '/vendors', label: 'Vendors', icon: Store },
  ] },
  { title: 'Your books', items: [
    { to: '/bank', label: 'Bank activity', icon: CreditCard },
    { to: '/reconcile', label: 'Reconcile', icon: ListChecks },
    { to: '/month-end', label: 'Month-end checklist', icon: CalendarCheck },
    { to: '/reports', label: 'Reports', icon: ChartColumn },
    { to: '/budgets', label: 'Budget', icon: Target },
    { to: '/equipment', label: 'Equipment', icon: Laptop },
    { to: '/loans', label: 'Loans', icon: Percent },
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
  const newer = useQuery({ ...updatesQuery, enabled: session.data?.isPractice === false }).data?.newer
  const client = useQueryClient()
  const [theme, setTheme] = usePreference('theme', initialTheme())

  const toggleTheme = () => {
    const next = theme === 'dark' ? 'light' : 'dark'
    document.documentElement.classList.toggle('dark', next === 'dark')
    setTheme(next)
  }

  async function signOut() {
    await unwrap(api.POST('/api/logout'))
    forgetGuides()
    client.removeQueries({ predicate: (q) => q.queryKey[0] !== 'session' })
    await client.resetQueries(sessionQuery)
  }

  return (
    <div className="flex min-h-screen flex-col md:flex-row">
      <a href="#main" className="sr-only focus:not-sr-only focus:absolute focus:z-30 focus:bg-white focus:p-2 dark:focus:bg-slate-900">Skip to content</a>
      <nav aria-label="Main" className="print:hidden shrink-0 border-b border-slate-200 bg-white p-3 md:w-60 md:border-r md:border-b-0 dark:border-slate-800 dark:bg-slate-900">
        <p className="px-2 text-lg font-bold text-emerald-700 dark:text-emerald-400">Smart Ledger</p>
        <p className="truncate px-2 text-xs text-slate-500 dark:text-slate-400">{session.data?.companyName}</p>
        <p className="mb-3 px-2 text-xs text-slate-500 dark:text-slate-400">{session.data?.version && <Link to="/settings" className="hover:underline" title="Version and updates">Version {session.data.version}{session.data.builtAt && `, ${formatDateTime(session.data.builtAt)}`}</Link>}</p>
        {newer && <p className="mb-3 px-2 text-xs"><Link to="/settings" hash="updates" className="font-medium text-emerald-700 underline underline-offset-2 dark:text-emerald-400">Version {newer} is ready</Link></p>}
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
              {i === groups.length - 1 && session.data?.practiceUrl && <li><a href={session.data.practiceUrl} target="smart-ledger-practice" className="flex items-center gap-3 rounded-md px-2 py-1.5 text-sm hover:bg-slate-100 dark:hover:bg-slate-800"><GraduationCap size={17} /> Practice company<span className="sr-only"> (opens in a new tab)</span></a></li>}
            </ul>
          ))}
        </div>
      </nav>
      <div className="min-w-0 flex-1">
        <header>
        {session.data?.isPractice && <PracticeBanner />}
        <div className="flex items-center gap-2 border-b border-slate-200 bg-white px-4 py-2 print:hidden dark:border-slate-800 dark:bg-slate-900">
          <Search />
          <span className="ml-auto" />
          <TimerBox />
          <Button variant="ghost" onClick={toggleTheme} aria-label={theme === 'dark' ? 'Use light theme' : 'Use dark theme'}>
            {theme === 'dark' ? <Sun size={17} /> : <Moon size={17} />}
          </Button>
          {!session.data?.isPractice && <span className="hidden max-w-40 truncate text-sm text-slate-600 sm:inline dark:text-slate-400"><span className="sr-only">Signed in as </span>{session.data?.userName}</span>}
          {!session.data?.isPractice && <Button variant="ghost" className="whitespace-nowrap" onClick={signOut}><LogOut size={17} /> Sign out</Button>}
        </div>
        <BackToGuide />
        </header>
        <PageNews />
        <main id="main" tabIndex={-1} className="mx-auto outline-none max-w-5xl space-y-5 p-4 md:p-6"><Outlet /></main>
      </div>
    </div>
  )
}

/** Names the browser tab after the page, and tells people who can't see it that the page changed. */
function PageNews() {
  const { pathname } = useLocation()
  const [title, setTitle] = useState('')
  const last = useRef(pathname)
  useEffect(() => {
    const main = document.getElementById('main')!
    const read = () => { const h = main.querySelector('h1'), name = [...(h?.childNodes ?? [])].filter((n) => n.nodeType === Node.TEXT_NODE).map((n) => n.textContent).join('').trim(); if (name) { setTitle(name); document.title = `${name} - Smart Ledger` } }
    read()
    const watch = new MutationObserver(read)
    watch.observe(main, { childList: true, subtree: true, characterData: true })
    return () => watch.disconnect()
  }, [])
  useEffect(() => {
    if (last.current === pathname) return
    last.current = pathname
    // From the menu, carry on in the page.  A page that already put you in a field is left alone.
    const main = document.getElementById('main')!
    if (!main.contains(document.activeElement) && !document.querySelector('dialog[open]')) main.focus({ preventScroll: true })
  }, [pathname])
  return <p role="status" className="sr-only">{title}</p>
}

function PracticeBanner() {
  const client = useQueryClient()
  const [asking, setAsking] = useState(false)
  const reset = useMutation({ mutationFn: () => unwrap(api.POST('/api/practice/start-over')), onSuccess: async () => { setAsking(false); await client.invalidateQueries() } })
  return (
    <div className="flex flex-wrap items-center gap-x-3 gap-y-1 bg-amber-200 px-4 py-2 text-sm text-amber-950 print:hidden">
      <p><b>Practice company.</b>  None of this is real, so try anything.  Don't enter private details: there's no sign-in here.</p>
      <button type="button" className="ml-auto font-semibold underline underline-offset-2" onClick={() => { reset.reset(); setAsking(true) }}>Start over</button>
      {asking && (
        <Dialog title="Start the practice company over?" onClose={() => setAsking(false)}>
          <div className="space-y-4 text-sm text-slate-900 dark:text-slate-100">
            <p>Everything you've done here will be replaced with fresh sample data.  Your own books aren't touched.</p>
            <ErrorNote error={reset.error} />
            <div className="flex justify-end gap-2"><Button onClick={() => setAsking(false)}>Cancel</Button><Button variant="primary" disabled={reset.isPending} onClick={() => reset.mutate()}>{reset.isPending ? 'Starting over…' : 'Start over'}</Button></div>
          </div>
        </Dialog>
      )}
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
          <button type="button" className="w-full rounded border-b border-slate-200 px-2 py-2 text-left text-sm font-medium hover:bg-slate-100 dark:border-slate-700 dark:hover:bg-slate-700" onClick={() => { setOpen(false); void navigate({ to: '/guide' }) }}>Walk me through it…</button>
          {([['Invoice', '/invoices/new'], ['Sales receipt', '/sales-receipts/new'], ['Payment', '/payments/new'], ['Expense', '/expenses/new'], ['Bill to pay later', '/bills/new'], ['Deposit', '/deposits/new'], ['Credit memo', '/credit-memos/new'], ['Estimate', '/estimates/new'], ['Recurring invoice', '/recurring/new']] as const).map(([label, to]) => (
            <button key={to} type="button" className="w-full rounded px-2 py-2 text-left text-sm hover:bg-slate-100 dark:hover:bg-slate-700"
              onClick={() => { setOpen(false); void navigate({ to, search: {} }) }}>{label}</button>
          ))}
          {([['Pay run', '/payroll/new'], ['Transfer', '/transfers'], ['Time', '/time'], ['Project', '/projects'], ['Customer', '/customers'], ['Vendor', '/vendors'], ['Service', '/services'], ['Journal entry', '/journal']] as const).map(([label, to]) => (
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
  const estimates = useQuery(estimatesQuery)
  const vendors = useQuery(vendorsQuery)
  const projects = useQuery(projectsQuery)
  const q = text.trim().toLowerCase()
  const results = q === '' ? [] : [
    ...guides.filter((g) => `${g.name} ${g.plain}`.toLowerCase().includes(q)).map((g) => ({ label: g.name, kind: 'Guide', to: g.to })),
    ...nav.filter((n) => n.label.toLowerCase().includes(q)).map((n) => ({ label: n.label, kind: 'Page', to: n.to })),
    ...(invoices.data ?? []).filter((i) => `${i.number} ${i.poNumber} ${i.ownWords}`.toLowerCase().includes(q)).map((i) => ({ label: `${i.number} · ${i.customerName}`, kind: i.isReceipt ? 'Sales receipt' : 'Invoice', to: '/invoices/$id' as const, params: { id: String(i.id) } })),
    ...(estimates.data ?? []).filter((e) => `${e.number} ${e.ownWords}`.toLowerCase().includes(q)).map((e) => ({ label: `${e.number} · ${e.customerName}`, kind: 'Estimate', to: '/estimates/$id' as const, params: { id: String(e.id) } })),
    ...(customers.data ?? []).filter((c) => `${c.name} ${c.companyName} ${ownWords(c.own)}`.toLowerCase().includes(q)).map((c) => ({ label: c.name, kind: 'Customer', to: '/customers' as const })),
    ...(projects.data ?? []).filter((x) => `${x.name} ${x.customerName} ${ownWords(x.own)}`.toLowerCase().includes(q)).map((x) => ({ label: `${x.name} · ${x.customerName}`, kind: 'Project', to: '/projects/$id' as const, params: { id: String(x.id) } })),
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
