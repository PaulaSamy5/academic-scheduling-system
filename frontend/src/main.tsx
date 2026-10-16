import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { BrowserRouter } from 'react-router-dom'
import App from './App'
import { TermProvider } from './state/TermContext'
import { AuthGate } from './state/AuthContext'
import LoginPage from './pages/LoginPage'
import { markScrollingElements } from './state/scrollingMark'
import './styles.css'

markScrollingElements()

const queryClient = new QueryClient({
  defaultOptions: { queries: { staleTime: 15_000, refetchOnWindowFocus: true, retry: 1 } },
})

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <BrowserRouter>
        <AuthGate signIn={(onSignedIn) => <LoginPage onSignedIn={onSignedIn} />}>
          <TermProvider>
            <App />
          </TermProvider>
        </AuthGate>
      </BrowserRouter>
    </QueryClientProvider>
  </StrictMode>,
)
