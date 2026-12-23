import { screen } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { LANGUAGE_STORAGE_KEY, reloadSavedLanguage } from '../i18n/language.ts'
import { mockApi, renderApp } from '../test/renderApp.tsx'

vi.mock('./audit/AuditPage.tsx', () => ({
  AuditPage: () => {
    throw new Error('broken page')
  },
}))

describe('the page-level error', () => {
  it.each([
    ['uz', 'Qayta yuklash'],
    ['ru', 'Перезагрузить'],
    ['en', 'Reload'],
  ])('offers a reload button in the panel language (%s)', async (language, label) => {
    localStorage.setItem(LANGUAGE_STORAGE_KEY, language)
    reloadSavedLanguage()
    vi.spyOn(console, 'error').mockImplementation(() => undefined)
    mockApi([])

    renderApp('/audit', 'owner')

    expect(await screen.findByRole('button', { name: label })).toBeInTheDocument()
    expect(screen.getByRole('navigation')).toBeInTheDocument()
  })
})
