import { useLocation, useNavigate } from 'react-router-dom'
import { Tabs } from '@mantine/core'

/** Cashier navigation only; the admin area has its own header and no tabs. */
export default function CashierNav() {
  const { pathname } = useLocation()
  const navigate = useNavigate()
  if (pathname.startsWith('/admin')) return null

  const active = pathname === '/' ? '/'
    : pathname.startsWith('/dashboard') ? '/dashboard'
    : pathname.startsWith('/students') ? '/students'
    : pathname.startsWith('/collection') ? '/collection'
    : null

  return (
    <Tabs value={active} onChange={(v: string | null) => { if (v) navigate(v) }} variant="pills" radius="md" mb="md">
      <Tabs.List>
        <Tabs.Tab value="/">Admission</Tabs.Tab>
        <Tabs.Tab value="/students">Students</Tabs.Tab>
        <Tabs.Tab value="/collection">Daily collection</Tabs.Tab>
        <Tabs.Tab value="/dashboard">Dashboard</Tabs.Tab>
      </Tabs.List>
    </Tabs>
  )
}
