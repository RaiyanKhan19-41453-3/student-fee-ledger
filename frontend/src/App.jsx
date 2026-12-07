import { Link, Route, Routes } from 'react-router-dom'
import { AppShell, Text } from '@mantine/core'
import AppHeader from './components/AppHeader.jsx'
import CashierNav from './components/CashierNav.jsx'
import StatusBanners from './components/StatusBanners.jsx'
import AdmissionPage from './pages/cashier/AdmissionPage.jsx'
import StudentsPage from './pages/cashier/StudentsPage.jsx'
import StudentDetailsPage from './pages/cashier/StudentDetailsPage.jsx'
import CollectionPage from './pages/cashier/CollectionPage.jsx'
import ReceiptPage from './pages/cashier/ReceiptPage.jsx'
import AdminPage from './pages/admin/AdminPage.jsx'

export default function App() {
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
          <Route path="/receipts/:receiptNo" element={<ReceiptPage />} />
          <Route path="/admin" element={<AdminPage />} />
          <Route path="*" element={<Text c="dimmed">Page not found. <Link to="/">Go to the cashier dashboard</Link>.</Text>} />
        </Routes>
      </AppShell.Main>
    </AppShell>
  )
}
