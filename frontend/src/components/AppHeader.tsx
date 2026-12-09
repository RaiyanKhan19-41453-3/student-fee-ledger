import { useEffect } from 'react'
import { Link, useLocation } from 'react-router-dom'
import { Badge, Button, Group, Select, Text, ThemeIcon, Title } from '@mantine/core'
import { IconArrowLeft, IconBuildingBank, IconSettings, IconWallet } from '@tabler/icons-react'
import { useLedger } from '../context/LedgerContext'
import { useBranches } from '../hooks/queries'
import { reconcileBranch } from '../lib/branch'
import { useLiveUpdates } from '../lib/live'

/**
 * Top bar. The branch selector is a cashier concept, so it is not shown on
 * the admin area at all.
 */
export default function AppHeader() {
  const { branch, selectBranch } = useLedger()
  const branchesQ = useBranches()
  const branches = branchesQ.data ?? []
  const { pathname } = useLocation()
  const isAdmin = pathname.startsWith('/admin')
  const live = useLiveUpdates(isAdmin ? undefined : branch?.id)

  // Keep the remembered branch valid (DB reset, removed branch, empty list),
  // but ONLY after a successful load: a temporary server outage must not wipe
  // the cashier's selection. The rule itself is unit-tested in lib/branch.ts.
  useEffect(() => {
    const decision = reconcileBranch(branch, branches, branchesQ.isSuccess)
    if (decision.action === 'clear') selectBranch(null)
    else if (decision.action === 'select') selectBranch(decision.branch)
  }, [branchesQ.isSuccess, branches, branch, selectBranch])

  return (
    <Group h="100%" px="md" justify="space-between" wrap="nowrap">
      <Group gap="sm" wrap="nowrap">
        <ThemeIcon size={40} radius="md" variant="gradient" gradient={{ from: 'indigo', to: 'cyan' }}>
          <IconWallet size={22} />
        </ThemeIcon>
        <div>
          <Title order={4} lh={1.1}>Student Fee &amp; Due Ledger</Title>
          <Text size="xs" c="dimmed" visibleFrom="sm">Multi-branch fee collection</Text>
        </div>
      </Group>
      {isAdmin ? (
        <Button component={Link} to="/" variant="light" leftSection={<IconArrowLeft size={16} />}>
          Cashier dashboard
        </Button>
      ) : (
        <Group gap="sm" wrap="nowrap">
          {branchesQ.isError
            ? <Text c="red" size="sm">Cannot load branches</Text>
            : <Select data={branches.map(b => ({ value: b.id, label: `${b.code} - ${b.name}` }))}
                value={branch?.id ?? null} placeholder="Select branch" w={240}
                leftSection={<IconBuildingBank size={16} />} searchable
                onChange={(v: string | null) => selectBranch(branches.find(x => x.id === v) ?? null)} />}
          {branch && <Badge variant="light" color={live === 'live' ? 'green' : live === 'connecting' ? 'yellow' : 'gray'}>
            {live === 'live' ? 'Live' : live === 'connecting' ? 'Connecting' : 'Offline'}
          </Badge>}
          <Button component={Link} to="/admin" variant="subtle" leftSection={<IconSettings size={16} />}>
            Admin
          </Button>
        </Group>
      )}
    </Group>
  )
}
