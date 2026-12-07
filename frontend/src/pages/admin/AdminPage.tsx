import { Alert, SimpleGrid, Title } from '@mantine/core'
import { friendlyMessage } from '../../lib/api'
import { usePrograms } from '../../hooks/queries'
import BranchForm from './components/BranchForm'
import ProgramForm from './components/ProgramForm'
import CourseFeeForm from './components/CourseFeeForm'
import ProgramList from './components/ProgramList'

/** Admin area. Everything admin-specific lives under pages/admin/. */
export default function AdminPage() {
  const programsQ = usePrograms()
  const programs = programsQ.data ?? []

  return <>
    <Title order={3} mb="md">Admin setup</Title>
    {programsQ.isError && <Alert color="red" mb="md">{friendlyMessage(programsQ.error)}</Alert>}
    <SimpleGrid cols={{ base: 1, md: 3 }}>
      <BranchForm />
      <ProgramForm />
      <CourseFeeForm programs={programs} />
    </SimpleGrid>
    <ProgramList programs={programs} />
  </>
}
