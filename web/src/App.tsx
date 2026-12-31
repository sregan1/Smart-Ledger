import { useQuery } from '@tanstack/react-query'
import { createRootRoute, createRoute, createRouter, RouterProvider } from '@tanstack/react-router'
import { Shell } from './components/shell'
import { ErrorNote, Loading } from './components/ui'
import { Accounts } from './pages/accounts'
import { SignIn, Setup } from './pages/auth'
import { Backups } from './pages/backups'
import { Customers } from './pages/customers'
import { Services } from './pages/services'
import { Glossary, History } from './pages/reference'
import { Home } from './pages/home'
import { Journal } from './pages/journal'
import { Settings } from './pages/settings'
import { TrialBalance } from './pages/trial-balance'
import { sessionQuery } from './queries'

const root = createRootRoute({ component: Shell, notFoundComponent: () => <p>That page doesn't exist.  Choose one from the menu.</p> })
const page = <P extends string>(path: P, component: () => React.ReactNode) => createRoute({ getParentRoute: () => root, path, component })

/** A page whose "new" form can be opened from the menu. */
const formPage = <P extends string>(path: P, component: () => React.ReactNode) => createRoute({
  getParentRoute: () => root, path, component,
  validateSearch: (s: Record<string, unknown>): { new?: boolean } => (s.new ? { new: true } : {}),
})

const router = createRouter({
  routeTree: root.addChildren([
    page('/', Home),
    page('/accounts', Accounts),
    formPage('/customers', Customers),
    formPage('/services', Services),
    formPage('/journal', Journal),
    page('/trial-balance', TrialBalance),
    page('/backups', Backups),
    page('/history', History),
    page('/glossary', Glossary),
    page('/settings', Settings),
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
