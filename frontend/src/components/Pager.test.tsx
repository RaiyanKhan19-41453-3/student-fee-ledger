// @vitest-environment jsdom
import { MantineProvider } from '@mantine/core'
import { fireEvent, render, screen } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import Pager from './Pager'

const wrap = (ui: React.ReactNode) => render(<MantineProvider>{ui}</MantineProvider>)

describe('Pager', () => {
  it('renders nothing when there is a single page', () => {
    wrap(<Pager page={1} pageCount={1} total={5} from={1} to={5} setPage={vi.fn()} />)
    // MantineProvider injects style nodes into the container; assert on the
    // pager UI itself: no buttons, no range text.
    expect(screen.queryByRole('button')).toBeNull()
    expect(screen.queryByText(/of 5/)).toBeNull()
  })

  it('shows the range and navigates with Previous/Next', () => {
    const setPage = vi.fn()
    wrap(<Pager page={2} pageCount={5} total={42} from={21} to={30} setPage={setPage} />)

    expect(screen.getByText('21-30 of 42')).toBeInTheDocument()
    expect(screen.getByText('Page 2 / 5')).toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: 'Next' }))
    expect(setPage).toHaveBeenCalledWith(3)
    fireEvent.click(screen.getByRole('button', { name: 'Previous' }))
    expect(setPage).toHaveBeenCalledWith(1)
  })
})
