import { Alert } from '@mantine/core'
import { useLedger } from '../context/LedgerContext.jsx'

export default function StatusBanners() {
  const { err, notice } = useLedger()
  return <>
    {err && <Alert color="red" mb="md">{err}</Alert>}
    {notice && <Alert color="green" mb="md">{notice}</Alert>}
  </>
}
