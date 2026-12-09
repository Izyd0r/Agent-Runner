import { describe, expect, it, vi } from 'vitest'
import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import AccountModal, { type Me } from './AccountModal'
import { renderWithProviders } from './test/render'

const baseUser: Me = {
  id: 'user-jane',
  email: 'jane@agenthub.dev',
  displayName: 'Jane Doe',
  gitHubUsername: 'janedoe',
  roleTitle: 'Staff Engineer',
}

/**
 * Testy jednostkowe/komponentowe modalu ustawień konta (AccountModal) w Vitest + React Testing Library + MSW.
 * Co testują: edycję profilu użytkownika (wraz z aktualizacją cache React Query), zmianę adresu e-mail
 * z obsługą konfliktu 409 oraz walidację i zmianę hasła.
 * Po co są: gwarantują poprawną walidację formularzy Mantine i synchronizację stanu konta bez przeładowania strony.
 */
describe('AccountModal', () => {
  // Sprawdza aktualizację pól profilu i natychmiastowy zapis zmian w cache React Query pod kluczem ['me'].
  it('updates profile fields and writes updated user to React Query cache', async () => {
    const user = userEvent.setup()
    const { queryClient } = renderWithProviders(
      <AccountModal opened onClose={vi.fn()} user={baseUser} />,
      { authenticated: true },
    )

    const nameInput = screen.getByLabelText(/Display name/i)
    await user.clear(nameInput)
    await user.type(nameInput, 'Jane Updated')

    const titleInput = screen.getByLabelText(/Role \/ Title/i)
    await user.clear(titleInput)

    await user.click(screen.getByRole('button', { name: 'Save profile' }))

    expect(await screen.findByText('Profile saved')).toBeInTheDocument()
    expect(queryClient.getQueryData<Me>(['me'])).toMatchObject({
      displayName: 'Jane Updated',
      roleTitle: null,
    })
  })

  // Sprawdza wyświetlenie błędu 409 przy zajętym e-mailu oraz poprawną zmianę po podaniu wolnego adresu i hasła.
  it('validates duplicate email conflict (409) and updates email with valid password', async () => {
    const user = userEvent.setup()
    renderWithProviders(<AccountModal opened onClose={vi.fn()} user={baseUser} />, {
      authenticated: true,
    })

    await user.click(screen.getByRole('tab', { name: 'Email' }))

    const emailInput = screen.getByLabelText(/Email address/i)
    const pwInput = screen.getByLabelText(/Confirm with current password/i)

    await user.clear(emailInput)
    await user.type(emailInput, 'alex@agenthub.dev')
    await user.type(pwInput, 'password123')
    await user.click(screen.getByRole('button', { name: 'Update email' }))

    expect(await screen.findByText('That email address is already in use.')).toBeInTheDocument()

    await user.clear(emailInput)
    await user.type(emailInput, 'jane.new@agenthub.dev')
    await user.click(screen.getByRole('button', { name: 'Update email' }))

    expect(await screen.findByText('Email address updated')).toBeInTheDocument()
    await waitFor(() => expect(pwInput).toHaveValue(''))
  })

  // Sprawdza walidację zgodności haseł po stronie klienta oraz zapis nowego hasła po poprawieniu potwierdzenia.
  it('validates password confirmation mismatch and updates password', async () => {
    const user = userEvent.setup()
    renderWithProviders(<AccountModal opened onClose={vi.fn()} user={baseUser} />, {
      authenticated: true,
    })

    await user.click(screen.getByRole('tab', { name: 'Password' }))

    await user.type(screen.getByLabelText(/^Current password/i), 'password123')
    await user.type(screen.getByLabelText(/^New password/i), 'newsecret1')
    await user.type(screen.getByLabelText(/Confirm new password/i), 'different')
    await user.click(screen.getByRole('button', { name: 'Update password' }))

    expect(await screen.findByText('Passwords do not match')).toBeInTheDocument()

    const confirm = screen.getByLabelText(/Confirm new password/i)
    await user.clear(confirm)
    await user.type(confirm, 'newsecret1')
    await user.click(screen.getByRole('button', { name: 'Update password' }))

    expect(await screen.findByText('Password updated')).toBeInTheDocument()
  })
})
