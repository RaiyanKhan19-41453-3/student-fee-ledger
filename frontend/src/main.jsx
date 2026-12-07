import React from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter } from 'react-router-dom'
import { MantineProvider, createTheme } from '@mantine/core'
import '@mantine/core/styles.css'
import App from './App.jsx'
import { LedgerProvider } from './context/LedgerContext.jsx'
import './styles.css'

const theme = createTheme({ primaryColor: 'blue', defaultRadius: 'md' })

// A render failure must never leave a blank page.
class ErrorBoundary extends React.Component {
  constructor(props) {
    super(props)
    this.state = { error: null }
  }
  static getDerivedStateFromError(error) { return { error } }
  componentDidCatch(error) { console.error(error) }
  render() {
    if (!this.state.error) return this.props.children
    return (
      <div style={{ padding: 24, fontFamily: 'sans-serif' }}>
        <h2>Something went wrong on this screen.</h2>
        <p>Your work is saved on the server. Please reload the page to continue.</p>
        <pre style={{ whiteSpace: 'pre-wrap', color: '#b00' }}>{String(this.state.error.message || this.state.error)}</pre>
        <button onClick={() => location.reload()}>Reload</button>
      </div>
    )
  }
}

createRoot(document.getElementById('root')).render(
  <React.StrictMode>
    <MantineProvider theme={theme} defaultColorScheme="light">
      <ErrorBoundary>
        <BrowserRouter>
          <LedgerProvider><App /></LedgerProvider>
        </BrowserRouter>
      </ErrorBoundary>
    </MantineProvider>
  </React.StrictMode>
)
