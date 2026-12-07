import { Alert } from '@mantine/core'
import { useLedger } from '../context/LedgerContext'

export default function StatusBanners() {
  const { err, notice } = useLedger()
  return <>
    <div aria-live="assertive">{err && <Alert color="red" mb="md">{err}</Alert>}</div>
    <div aria-live="polite">{notice && <Alert color="green" mb="md">{notice}</Alert>}</div>
  </>
}
