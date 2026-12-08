import React, { type ReactNode } from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter } from 'react-router-dom'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { Badge, Button, MantineProvider, Paper, Table, createTheme } from '@mantine/core'
import '@mantine/core/styles.css'
import App from './App'
import { LedgerProvider } from './context/LedgerContext'
import { ApiError } from './lib/api'
import './styles.css'

const FONT = 'system-ui, -apple-system, "Segoe UI", Roboto, "Helvetica Neue", Arial, sans-serif'
const theme = createTheme({
  primaryColor: 'indigo',
  defaultRadius: 'lg',
  fontFamily: FONT,
  headings: { fontFamily: FONT, fontWeight: '700' },
  components: {
    Paper: Paper.extend({ defaultProps: { withBorder: true, radius: 'lg', shadow: 'xs' } }),
    Button: Button.extend({ defaultProps: { radius: 'md' } }),
    Badge: Badge.extend({ defaultProps: { variant: 'light' } }),
    Table: Table.extend({ defaultProps: { verticalSpacing: 'sm', horizontalSpacing: 'md' } }),
  },
})

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      // Do not retry client errors (400/404/409/422); retry server/network ones twice.
      retry: (count, error) =>
        !(error instanceof ApiError && error.status !== undefined && error.status < 500) && count < 2,
    },
  },
})

interface BoundaryProps { children: ReactNode }
interface BoundaryState { error: Error | null }

// A render failure must never leave a blank page.
class ErrorBoundary extends React.Component<BoundaryProps, BoundaryState> {
  state: BoundaryState = { error: null }

  static getDerivedStateFromError(error: Error): BoundaryState {
    return { error }
  }

  componentDidCatch(error: Error): void {
    console.error(error)
  }

  render(): ReactNode {
    if (!this.state.error) return this.props.children
    return (
      <div style={{ padding: 24, fontFamily: 'sans-serif' }}>
        <h2>Something went wrong on this screen.</h2>
        <p>Your work is saved on the server. Please reload the page to continue.</p>
        <pre style={{ whiteSpace: 'pre-wrap', color: '#b00' }}>{String(this.state.error.message)}</pre>
        <button onClick={() => location.reload()}>Reload</button>
      </div>
    )
  }
}

createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <MantineProvider theme={theme} defaultColorScheme="light">
      <ErrorBoundary>
        <QueryClientProvider client={queryClient}>
          <BrowserRouter>
            <LedgerProvider><App /></LedgerProvider>
          </BrowserRouter>
        </QueryClientProvider>
      </ErrorBoundary>
    </MantineProvider>
  </React.StrictMode>
)
