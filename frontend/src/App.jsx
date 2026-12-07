import { Link, Route, Routes, useLocation, useNavigate } from 'react-router-dom'
import { Alert, AppShell, Button, Group, Select, Tabs, Text, Title } from '@mantine/core'
import { IconWallet } from '@tabler/icons-react'
import { useLedger } from './context.jsx'
import AdmissionPage from './pages/AdmissionPage.jsx'
import StudentsPage from './pages/StudentsPage.jsx'
import StudentDetailsPage from './pages/StudentDetailsPage.jsx'
import CollectionPage from './pages/CollectionPage.jsx'
import AdminPage from './pages/AdminPage.jsx'

export default function App() {
  const { branch, branches, selectBranch, err, notice } = useLedger()
  const { pathname } = useLocation()
  const navigate = useNavigate()
  const isAdmin = pathname.startsWith('/admin')
  const activeTab = pathname === '/' ? '/'
    : pathname.startsWith('/students') ? '/students'
    : pathname.startsWith('/collection') ? '/collection'
    : null

  return (
    <AppShell header={{ height: 60 }} padding="md">
      <AppShell.Header>
        <Group h="100%" px="md" justify="space-between">
          <Group>
            <IconWallet size={22} color="var(--mantine-color-blue-6)" />
            <Title order={4}>Student Fee & Due Ledger</Title>
          </Group>
          <Group>
            <Text size="sm" c="dimmed">Cashier branch</Text>
            <Select data={branches.map(b => ({ value: b.id, label: `${b.code} — ${b.name}` }))}
              value={branch?.id || null} placeholder="Select branch" w={260}
              onChange={v => selectBranch(branches.find(x => x.id === v) || null)} />
            <Button component={Link} to="/admin" variant={isAdmin ? 'filled' : 'light'}>Admin</Button>
          </Group>
        </Group>
      </AppShell.Header>

      <AppShell.Main>
        {err && <Alert color="red" mb="md">{err}</Alert>}
        {notice && <Alert color="green" mb="md">{notice}</Alert>}

        {!isAdmin && (
          <Tabs value={activeTab} onChange={navigate} variant="pills" radius="md" mb="md">
            <Tabs.List>
              <Tabs.Tab value="/">Admission</Tabs.Tab>
              <Tabs.Tab value="/students">Students</Tabs.Tab>
              <Tabs.Tab value="/collection">Daily collection</Tabs.Tab>
            </Tabs.List>
          </Tabs>
        )}

        <Routes>
          <Route path="/" element={<AdmissionPage />} />
          <Route path="/students" element={<StudentsPage />} />
          <Route path="/students/:studentId" element={<StudentDetailsPage />} />
          <Route path="/collection" element={<CollectionPage />} />
          <Route path="/admin" element={<AdminPage />} />
          <Route path="*" element={<Text c="dimmed">Page not found. <Link to="/">Go to the cashier dashboard</Link>.</Text>} />
        </Routes>
      </AppShell.Main>
    </AppShell>
  )
}
