import { SimpleGrid, Title } from '@mantine/core'
import { useLedger } from '../../context/LedgerContext.jsx'
import BranchForm from './components/BranchForm.jsx'
import ProgramForm from './components/ProgramForm.jsx'
import CourseFeeForm from './components/CourseFeeForm.jsx'
import ProgramList from './components/ProgramList.jsx'

/** Admin area. Everything admin-specific lives under pages/admin/. */
export default function AdminPage() {
  const { programs } = useLedger()
  return <>
    <Title order={3} mb="md">Admin setup</Title>
    <SimpleGrid cols={{ base: 1, md: 3 }}>
      <BranchForm />
      <ProgramForm />
      <CourseFeeForm programs={programs} />
    </SimpleGrid>
    <ProgramList programs={programs} />
  </>
}
