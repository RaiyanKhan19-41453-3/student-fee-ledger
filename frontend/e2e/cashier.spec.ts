import { expect, test } from '@playwright/test'

const API = process.env.E2E_API_URL || 'http://localhost:8080'

interface Branch { id: string; code: string; name: string }
interface Program { id: string; name: string; courses: { id: string; name: string; feeAmount: number }[] }

async function api<T>(path: string, options: { method?: string; body?: unknown } = {}): Promise<{ status: number; data: T }> {
  const res = await fetch(API + path, {
    method: options.method ?? 'GET',
    headers: { 'Content-Type': 'application/json' },
    body: options.body === undefined ? undefined : JSON.stringify(options.body),
  })
  const text = await res.text()
  let data: unknown = null
  try { data = text ? JSON.parse(text) : null } catch { data = text }
  return { status: res.status, data: data as T }
}

let branch: Branch
let program: Program
const courseName = 'E2E Course'

test.beforeAll(async () => {
  // Branch codes are 2 digits and unique; retry until a free one is found.
  for (let i = 0; i < 80; i++) {
    const code = String(10 + ((Date.now() + i) % 80))
    const r = await api<Branch>('/branches', { method: 'POST', body: { code, name: `E2E Branch ${Date.now()}-${i}` } })
    if (r.status === 201) { branch = r.data; break }
    if (r.status !== 409) throw new Error('branch: ' + JSON.stringify(r))
  }
  if (!branch) throw new Error('no free branch code')

  const p = await api<Program>('/programs', {
    method: 'POST',
    body: { name: `E2E Program ${Date.now()}`, courses: [{ name: courseName, feeAmount: 1000 }] },
  })
  if (p.status !== 201) throw new Error('program: ' + JSON.stringify(p))
  program = p.data
})

test('cashier flow: admission → payment → reversal → collection → receipt', async ({ page }) => {
  const mobile = '017' + String(Date.now()).slice(-8)

  await page.goto('/')
  // The E2E stack persists between runs: explicitly select THIS run's branch.
  const branchSelect = page.locator('header').getByRole('textbox')
  await branchSelect.click()
  await page.getByRole('option', { name: new RegExp(`^${branch.code} - `) }).click()
  await expect(branchSelect).toHaveValue(new RegExp(branch.code))

  await page.getByLabel('Student name').fill('E2E Student')
  await page.getByLabel('Mobile').fill(mobile)
  await page.getByRole('textbox', { name: 'Program' }).click()
  await page.getByRole('option', { name: program.name }).click()
  await page.getByRole('button', { name: new RegExp(courseName) }).click()
  await page.getByRole('button', { name: 'Save admission' }).click()

  await expect(page.getByText('Admission saved.')).toBeVisible()
  await expect(page.getByText('Preview - E2E Student')).toBeVisible()

  const found = await api<{ id: string }[]>('/students?search=' + mobile)
  const studentId = found.data[0].id
  await page.goto('/students/' + studentId)

  await page.getByLabel('Amount (whole Taka)').fill('200')
  await page.getByRole('button', { name: 'Take money' }).click()
  await expect(page.getByText('Payment recorded.')).toBeVisible()

  await page.getByRole('button', { name: 'Reverse' }).click()
  await page.getByLabel('Reason for reversal (required)').fill('E2E mistake')
  await page.getByRole('button', { name: 'Confirm reversal' }).click()
  await expect(page.getByText('Payment reversed.')).toBeVisible()
  await expect(page.getByText('REVERSED').first()).toBeVisible()

  const detail = await api<{ payments: { receiptNo: string }[] }>('/students/' + studentId)
  const receiptNo = detail.data.payments[0].receiptNo

  await page.goto('/collection')
  await page.getByRole('button', { name: 'Load report' }).click()
  await expect(page.getByText(/Asia\/Dhaka/)).toBeVisible()
  await page.getByRole('link', { name: receiptNo }).first().click()

  await expect(page.getByText('Receipt no')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Print receipt' })).toBeVisible()
})

test('admin flow: draft courses, create program, change fee', async ({ page }) => {
  const programName = `E2E Admin ${Date.now()}`
  const adminCourse = `Admin Course ${Date.now()}`

  await page.goto('/admin')
  await page.getByLabel('Program name').fill(programName)
  await page.getByRole('button', { name: 'Add course' }).click()
  await page.getByLabel('Course name').fill(adminCourse)
  await page.getByLabel('Fee (Taka)').fill('300')
  await page.getByRole('button', { name: 'Create program' }).click()

  await expect(page.getByText('Program created.')).toBeVisible()
  await expect(page.getByText(programName)).toBeVisible()
  await expect(page.getByText(new RegExp(`${adminCourse}: TK 300`, 'i'))).toBeVisible()

  await page.getByRole('textbox', { name: 'Course' }).click()
  await page.getByRole('option', { name: new RegExp(adminCourse) }).click()
  await page.getByLabel('New fee').fill('350')
  await page.getByRole('button', { name: 'Update' }).click()

  await expect(page.getByText(/Fee updated/)).toBeVisible()
  await expect(page.getByText(new RegExp(`${adminCourse}: TK 350`, 'i'))).toBeVisible()
})
