import { useEffect } from 'react'
import { Link, useLocation } from 'react-router-dom'
import { Button, Group, Select, Text, Title } from '@mantine/core'
import { IconWallet } from '@tabler/icons-react'
import { useLedger } from '../context/LedgerContext'
import { useBranches } from '../hooks/queries'
import { reconcileBranch } from '../lib/branch'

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

  // Keep the remembered branch valid (DB reset, removed branch, empty list),
  // but ONLY after a successful load: a temporary server outage must not wipe
  // the cashier's selection. The rule itself is unit-tested in lib/branch.ts.
  useEffect(() => {
    const decision = reconcileBranch(branch, branches, branchesQ.isSuccess)
    if (decision.action === 'clear') selectBranch(null)
    else if (decision.action === 'select') selectBranch(decision.branch)
  }, [branchesQ.isSuccess, branches, branch, selectBranch])

  return (
    <Group h="100%" px="md" justify="space-between">
      <Group>
        <IconWallet size={22} color="var(--mantine-color-blue-6)" />
        <Title order={4}>Student Fee &amp; Due Ledger</Title>
      </Group>
      {isAdmin ? (
        <Button component={Link} to="/" variant="light">← Cashier dashboard</Button>
      ) : (
        <Group>
          <Text size="sm" c="dimmed">Cashier branch</Text>
          {branchesQ.isError
            ? <Text c="red" size="sm">Cannot load branches</Text>
            : <Select data={branches.map(b => ({ value: b.id, label: `${b.code} — ${b.name}` }))}
                value={branch?.id ?? null} placeholder="Select branch" w={260}
                onChange={(v: string | null) => selectBranch(branches.find(x => x.id === v) ?? null)} />}
          <Button component={Link} to="/admin" variant="light">Admin</Button>
        </Group>
      )}
    </Group>
  )
}
