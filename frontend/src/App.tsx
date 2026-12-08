import { useEffect } from 'react'
import { Link, Route, Routes, useNavigate } from 'react-router-dom'
import { AppShell, Text } from '@mantine/core'
import AppHeader from './components/AppHeader'
import CashierNav from './components/CashierNav'
import StatusBanners from './components/StatusBanners'
import AdmissionPage from './pages/cashier/AdmissionPage'
import StudentsPage from './pages/cashier/StudentsPage'
import StudentDetailsPage from './pages/cashier/StudentDetailsPage'
import CollectionPage from './pages/cashier/CollectionPage'
import DashboardPage from './pages/cashier/DashboardPage'
import AdminDashboardPage from './pages/admin/AdminDashboardPage'
import ReceiptPage from './pages/cashier/ReceiptPage'
import AdminPage from './pages/admin/AdminPage'
import { pathForShortcut } from './lib/shortcuts'

export default function App() {
  const navigate = useNavigate()

  // Alt+1..5 navigation; the mapping itself is data and unit-tested.
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (!e.altKey) return
      const path = pathForShortcut(e.key)
      if (path) { e.preventDefault(); navigate(path) }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [navigate])

  return (
    <AppShell header={{ height: 60 }} padding="md">
      <AppShell.Header><AppHeader /></AppShell.Header>
      <AppShell.Main>
        <StatusBanners />
        <CashierNav />
        <Routes>
          <Route path="/" element={<AdmissionPage />} />
          <Route path="/students" element={<StudentsPage />} />
          <Route path="/students/:studentId" element={<StudentDetailsPage />} />
          <Route path="/collection" element={<CollectionPage />} />
          <Route path="/dashboard" element={<DashboardPage />} />
          <Route path="/admin/dashboard" element={<AdminDashboardPage />} />
          <Route path="/receipts/:receiptNo" element={<ReceiptPage />} />
          <Route path="/admin" element={<AdminPage />} />
          <Route path="*" element={<Text c="dimmed">Page not found. <Link to="/">Go to the cashier dashboard</Link>.</Text>} />
        </Routes>
      </AppShell.Main>
    </AppShell>
  )
}
