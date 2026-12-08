import { Alert, Button, SimpleGrid } from '@mantine/core'
import { Link } from 'react-router-dom'
import { IconChartBar } from '@tabler/icons-react'
import { friendlyMessage } from '../../lib/api'
import { useAllPrograms } from '../../hooks/queries'
import PageHeader from '../../components/PageHeader'
import BranchForm from './components/BranchForm'
import ProgramForm from './components/ProgramForm'
import CourseFeeForm from './components/CourseFeeForm'
import ProgramList from './components/ProgramList'

/** Admin area. Everything admin-specific lives under pages/admin/. */
export default function AdminPage() {
  const programsQ = useAllPrograms()
  const programs = programsQ.data ?? []

  return <>
    <PageHeader title="Admin setup" subtitle="Branches, programs and course fees.">
      <Button component={Link} to="/admin/dashboard" variant="light" leftSection={<IconChartBar size={16} />}>Dashboard</Button>
    </PageHeader>
    {programsQ.isError && <Alert color="red" mb="md">{friendlyMessage(programsQ.error)}</Alert>}
    <SimpleGrid cols={{ base: 1, md: 3 }}>
      <BranchForm />
      <ProgramForm />
      <CourseFeeForm programs={programs} />
    </SimpleGrid>
    <ProgramList />
  </>
}
