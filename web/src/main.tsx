import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { MutationCache, QueryCache, QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { App } from './App'
import { whenSignedOut } from './api/client'
import { initialTheme } from './preferences'
import './index.css'

document.documentElement.classList.toggle('dark', initialTheme() === 'dark')

const client = new QueryClient({
  queryCache: new QueryCache(),
  mutationCache: new MutationCache(),
  defaultOptions: { queries: { retry: false } },
})
// When a sign-in expires, drop everything that was loaded and show the sign-in screen.
whenSignedOut(() => {
  client.removeQueries({ predicate: (q) => q.queryKey[0] !== 'session' })
  void client.resetQueries({ queryKey: ['session'] })
})

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={client}>
      <App />
    </QueryClientProvider>
  </StrictMode>,
)
