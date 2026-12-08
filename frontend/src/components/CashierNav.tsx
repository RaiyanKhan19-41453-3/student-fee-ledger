import { useLocation, useNavigate } from 'react-router-dom'
import { Tabs } from '@mantine/core'
import { IconCash, IconChartBar, IconSchool, IconUsers } from '@tabler/icons-react'

/** Cashier navigation only; the admin area has its own header and no tabs. */
export default function CashierNav() {
  const { pathname } = useLocation()
  const navigate = useNavigate()
  if (pathname.startsWith('/admin')) return null

  const active = pathname === '/' ? '/'
    : pathname.startsWith('/students') ? '/students'
    : pathname.startsWith('/collection') ? '/collection'
    : pathname.startsWith('/dashboard') ? '/dashboard'
    : null

  return (
    <Tabs value={active} onChange={(v: string | null) => { if (v) navigate(v) }} variant="pills" radius="md" mb="lg">
      <Tabs.List>
        <Tabs.Tab value="/" leftSection={<IconSchool size={16} />}>Admission</Tabs.Tab>
        <Tabs.Tab value="/students" leftSection={<IconUsers size={16} />}>Students</Tabs.Tab>
        <Tabs.Tab value="/collection" leftSection={<IconCash size={16} />}>Daily collection</Tabs.Tab>
        <Tabs.Tab value="/dashboard" leftSection={<IconChartBar size={16} />}>Dashboard</Tabs.Tab>
      </Tabs.List>
    </Tabs>
  )
}
