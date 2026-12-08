import { fireEvent, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { en } from '../i18n/en.ts'
import { LANGUAGE_STORAGE_KEY, reloadSavedLanguage } from '../i18n/language.ts'
import { ru } from '../i18n/ru.ts'
import { uz } from '../i18n/uz.ts'
import { dashboard } from '../test/fixtures.ts'
import { json, mockApi, renderApp } from '../test/renderApp.tsx'

const routes = [{ path: '/api/admin/dashboard', respond: () => json(dashboard) }]

function pick(current: string, next: string) {
  fireEvent.click(screen.getByRole('combobox', { name: new RegExp(current) }))
  fireEvent.click(screen.getByRole('option', { name: next }))
}

describe('language switcher', () => {
  afterEach(() => vi.restoreAllMocks())

  it('offers each language in its own name and re-renders the whole panel in the choice', async () => {
    vi.spyOn(navigator, 'language', 'get').mockReturnValue('uz')
    mockApi(routes)
    renderApp('/')

    expect(await screen.findByRole('link', { name: uz['nav.cooks'] })).toBeInTheDocument()
    fireEvent.click(screen.getByRole('combobox', { name: new RegExp(uz['language.label']) }))
    for (const name of ['O‘zbekcha', 'Русский', 'English']) expect(screen.getByRole('option', { name })).toBeInTheDocument()
    fireEvent.click(screen.getByRole('option', { name: 'English' }))

    expect(await screen.findByRole('link', { name: en['nav.cooks'] })).toBeInTheDocument()
    expect(await screen.findByText(en['attention.title'])).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: uz['nav.cooks'] })).not.toBeInTheDocument()
    expect(localStorage.getItem(LANGUAGE_STORAGE_KEY)).toBe('en')
    expect(document.documentElement.lang).toBe('en')

    pick(en['language.label'], 'Русский')
    expect(await screen.findByRole('link', { name: ru['nav.cooks'] })).toBeInTheDocument()
    expect(localStorage.getItem(LANGUAGE_STORAGE_KEY)).toBe('ru')
  })

  it('starts in the saved language, whatever the browser says', async () => {
    vi.spyOn(navigator, 'language', 'get').mockReturnValue('ru-RU')
    localStorage.setItem(LANGUAGE_STORAGE_KEY, 'en')
    reloadSavedLanguage()
    mockApi(routes)
    renderApp('/')

    expect(await screen.findByRole('link', { name: en['nav.cooks'] })).toBeInTheDocument()
  })

  it('an English browser with nothing saved gets Uzbek', async () => {
    vi.spyOn(navigator, 'language', 'get').mockReturnValue('en-US')
    mockApi(routes)
    renderApp('/')

    expect(await screen.findByRole('link', { name: uz['nav.cooks'] })).toBeInTheDocument()
    await waitFor(() => expect(document.documentElement.lang).toBe('uz'))
  })
})
