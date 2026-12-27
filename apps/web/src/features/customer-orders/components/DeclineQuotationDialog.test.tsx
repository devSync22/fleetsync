import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { ApiError } from '@/services/apiClient'
import { DeclineQuotationDialog } from './DeclineQuotationDialog'

function renderDialog(onDecline = vi.fn().mockResolvedValue(true), error: ApiError | null = null) {
  const onClose = vi.fn()
  render(
    <DeclineQuotationDialog open orderId="ORD-1049" total={27660} pending={false} error={error} onClose={onClose} onDecline={onDecline} />,
  )
  return { onDecline, onClose }
}

describe('DeclineQuotationDialog', () => {
  it.each([
    ['empty', ''],
    ['spaces-only', '   '],
  ])('blocks an %s reason in the browser, without calling the API', async (_, typed) => {
    const { onDecline, onClose } = renderDialog()
    if (typed) await userEvent.type(screen.getByLabelText('Reason'), typed)

    await userEvent.click(screen.getByRole('button', { name: 'Decline' }))

    expect(onDecline).not.toHaveBeenCalled()
    expect(onClose).not.toHaveBeenCalled()
    expect(screen.getByText('Tell the coordinator why you are declining.')).toBeInTheDocument()
    expect(screen.getByLabelText('Reason')).toHaveAttribute('aria-invalid', 'true')
  })

  it('clears the message once the customer types, then declines with the reason', async () => {
    const { onDecline, onClose } = renderDialog()
    await userEvent.click(screen.getByRole('button', { name: 'Decline' }))

    await userEvent.type(screen.getByLabelText('Reason'), 'Above our budget')
    expect(screen.queryByText('Tell the coordinator why you are declining.')).not.toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: 'Decline' }))

    expect(onDecline).toHaveBeenCalledWith('Above our budget')
    expect(onClose).toHaveBeenCalledOnce()
  })

  it('still shows the API’s field error under the box', () => {
    renderDialog(vi.fn(), new ApiError('Validation failed', 400, { errors: { reason: ['Keep the reason to 500 characters.'] } }))

    expect(screen.getByText('Keep the reason to 500 characters.')).toBeInTheDocument()
    expect(screen.queryByText('Couldn’t decline the quotation')).not.toBeInTheDocument()
  })
})
