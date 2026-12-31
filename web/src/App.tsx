import { useQuery } from '@tanstack/react-query'
import { createRootRoute, createRoute, createRouter, RouterProvider, useParams } from '@tanstack/react-router'
import { Shell } from './components/shell'
import { ErrorNote, Loading } from './components/ui'
import { Accounts } from './pages/accounts'
import { SignIn, Setup } from './pages/auth'
import { Backups } from './pages/backups'
import { Customers } from './pages/customers'
import { EmailConnected, EmailSettings } from './pages/email-settings'
import { SaleEditor } from './pages/sales-editor'
import { SalesList } from './pages/sales-list'
import { SaleView } from './pages/sales-view'
import { Services } from './pages/services'
import { Glossary, History } from './pages/reference'
import { Home } from './pages/home'
import { Journal } from './pages/journal'
import { Settings } from './pages/settings'
import { TrialBalance } from './pages/trial-balance'
import { sessionQuery } from './queries'
import type { SaleKind } from './sales'

const root = createRootRoute({ component: Shell, notFoundComponent: () => <p>That page doesn't exist.  Choose one from the menu.</p> })
const page = <P extends string>(path: P, component: () => React.ReactNode) => createRoute({ getParentRoute: () => root, path, component })

/** A page whose "new" form can be opened from the menu. */
const formPage = <P extends string>(path: P, component: () => React.ReactNode) => createRoute({
  getParentRoute: () => root, path, component,
  validateSearch: (s: Record<string, unknown>): { new?: boolean } => (s.new ? { new: true } : {}),
})

function SaleById({ kind, edit }: { kind: SaleKind; edit?: boolean }) {
  const id = Number(useParams({ strict: false }).id)
  // The key gives each document a fresh page, so nothing carries over from the last one.
  return edit ? <SaleEditor key={id} kind={kind} id={id} /> : <SaleView key={id} kind={kind} id={id} />
}

const router = createRouter({
  routeTree: root.addChildren([
    page('/', Home),
    page('/invoices', () => <SalesList key="Invoice" kind="Invoice" />),
    page('/invoices/new', () => <SaleEditor key="Invoice" kind="Invoice" />),
    page('/invoices/$id', () => <SaleById kind="Invoice" />),
    page('/invoices/$id/edit', () => <SaleById kind="Invoice" edit />),
    page('/credit-memos', () => <SalesList key="CreditMemo" kind="CreditMemo" />),
    page('/credit-memos/new', () => <SaleEditor key="CreditMemo" kind="CreditMemo" />),
    page('/credit-memos/$id', () => <SaleById kind="CreditMemo" />),
    page('/credit-memos/$id/edit', () => <SaleById kind="CreditMemo" edit />),
    page('/accounts', Accounts),
    formPage('/customers', Customers),
    formPage('/services', Services),
    formPage('/journal', Journal),
    page('/trial-balance', TrialBalance),
    page('/backups', Backups),
    page('/history', History),
    page('/glossary', Glossary),
    page('/settings', Settings),
    page('/settings/email', EmailSettings),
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
