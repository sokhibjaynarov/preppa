import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import type { CookDetail, UpdateCookRequest } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { cookDetail, plans } from '../../test/fixtures.ts'
import { json, mockApi, renderApp, type ApiRoute } from '../../test/renderApp.tsx'

/** A card whose cook the test can change behind the panel's back. */
function setup(initial: CookDetail, extra: (server: { cook: CookDetail }) => ApiRoute[]) {
  const server = { cook: initial }
  const api = mockApi([
    ...extra(server),
    { path: '/api/admin/cooks/5', respond: () => json(server.cook) },
    { path: '/api/admin/plans', respond: () => json(plans) },
  ])
  renderApp('/cooks/5', 'owner')
  return api
}

const form = () => screen.findByRole('form', { name: t('cook.edit.title') })
const notes = (within_: HTMLElement) => within(within_).getByRole('textbox', { name: new RegExp(t('cook.edit.notes')) })
const statusField = (within_: HTMLElement) => within(within_).getByRole('combobox', { name: new RegExp(t('cook.edit.status')) })

async function pickStatus(label: string) {
  fireEvent.click(statusField(await form()))
  fireEvent.click(await screen.findByRole('option', { name: label }))
}

async function pickPlan(label: string) {
  fireEvent.click(within(await form()).getByRole('combobox', { name: new RegExp(t('cook.edit.plan')) }))
  fireEvent.click(await screen.findByRole('option', { name: label }))
}

const save = async () => fireEvent.click(within(await form()).getByRole('button', { name: t('cook.edit.save') }))

/** The save as the server checks it: refused while the form expects another status or plan than the cook has. */
function checkedSave(server: { cook: CookDetail }): ApiRoute {
  return {
    method: 'PUT',
    path: '/api/admin/cooks/5',
    respond: ({ body }) => {
      const request = body as UpdateCookRequest
      if (request.expectedStatus !== undefined && request.expectedStatus !== server.cook.status) {
        return json({ title: 'status_changed', status: 409 }, 409)
      }
      if (request.expectedPlanId !== undefined && request.expectedPlanId !== server.cook.planId) {
        return json({ title: 'plan_changed', status: 409 }, 409)
      }
      return json((server.cook = { ...server.cook, notes: request.notes ?? server.cook.notes }))
    },
  }
}

describe('cook edit after the cook changed elsewhere', () => {
  it('shows the block in the open form and saves notes without touching the status', async () => {
    const { calls } = setup(cookDetail({ status: 'active' }), (server) => [
      {
        method: 'POST',
        path: '/api/admin/cooks/5/block',
        respond: () => json((server.cook = cookDetail({ status: 'suspended' }))),
      },
      { method: 'PUT', path: '/api/admin/cooks/5', respond: () => json(server.cook) },
    ])
    fireEvent.change(notes(await form()), { target: { value: 'Yozilgan izoh' } })

    fireEvent.click(screen.getByRole('button', { name: t('cook.block') }))
    const dialog = await screen.findByRole('dialog')
    fireEvent.change(within(dialog).getByRole('textbox', { name: new RegExp(t('cook.reason')) }), { target: { value: 'sabab' } })
    fireEvent.click(within(dialog).getByRole('button', { name: t('cook.block.submit') }))

    await waitFor(async () => expect(statusField(await form())).toHaveTextContent(t('status.suspended')))
    expect(notes(await form())).toHaveValue('Yozilgan izoh')
    fireEvent.click(within(await form()).getByRole('button', { name: t('cook.edit.save') }))

    await waitFor(() => expect(calls.find((call) => call.method === 'PUT')?.body).toEqual({ notes: 'Yozilgan izoh' }))
  })

  it('on 409 shows the new status, keeps the typed text and saves nothing twice', async () => {
    const { calls } = setup(cookDetail({ status: 'active' }), (server) => [
      {
        method: 'PUT',
        path: '/api/admin/cooks/5',
        respond: () => {
          server.cook = cookDetail({ status: 'suspended' })
          return json({ title: 'status_changed', status: 409 }, 409)
        },
      },
    ])
    fireEvent.change(notes(await form()), { target: { value: 'Yozilgan izoh' } })
    await pickStatus(t('status.past_due'))
    fireEvent.click(within(await form()).getByRole('button', { name: t('cook.edit.save') }))

    expect(await screen.findByText(t('cook.edit.statusMoved', { status: t('status.suspended') }))).toBeInTheDocument()
    expect(statusField(await form())).toHaveTextContent(t('status.suspended'))
    expect(notes(await form())).toHaveValue('Yozilgan izoh')
    expect(calls.find((call) => call.method === 'PUT')?.body).toEqual({
      status: 'past_due',
      expectedStatus: 'active',
      notes: 'Yozilgan izoh',
    })
  })

  it.each([
    {
      field: 'status',
      pick: () => pickStatus(t('status.active')),
      // A payment made the cook active after the form was read.
      changed: cookDetail({ status: 'active' }),
      words: t('cook.edit.statusMoved', { status: t('status.active') }),
    },
    {
      field: 'plan',
      pick: () => pickPlan('Pro'),
      changed: cookDetail({ planId: 2, planName: 'Pro' }),
      words: t('cook.edit.planMoved', { plan: 'Pro' }),
    },
  ])('a save refused because the cook already has the picked $field says so, and the next one goes through', async ({ pick, changed, words }) => {
    let server: { cook: CookDetail } | undefined
    const { calls } = setup(cookDetail(), (shared) => {
      server = shared
      return [checkedSave(shared)]
    })
    await pick()
    fireEvent.change(notes(await form()), { target: { value: 'Muhim izoh' } })
    server!.cook = changed
    await save()

    // Nothing was saved, and the form says why.
    expect(await screen.findByText(words)).toBeInTheDocument()
    expect(notes(await form())).toHaveValue('Muhim izoh')
    await save()

    expect(await screen.findByText(t('cook.edit.saved'))).toBeInTheDocument()
    expect(calls.filter((call) => call.method === 'PUT').at(-1)?.body).toEqual({ notes: 'Muhim izoh' })
    expect(server!.cook.notes).toBe('Muhim izoh')
  })

  it('a picked status that the cook got in the meantime is not sent any more', async () => {
    const { calls } = setup(cookDetail({ status: 'active' }), (server) => [
      { method: 'POST', path: '/api/admin/cooks/5/block', respond: () => json((server.cook = { ...server.cook, status: 'suspended' })) },
      checkedSave(server),
    ])
    await pickStatus(t('status.suspended'))
    fireEvent.change(notes(await form()), { target: { value: 'Muhim izoh' } })
    fireEvent.click(screen.getByRole('button', { name: t('cook.block') }))
    const dialog = await screen.findByRole('dialog')
    fireEvent.change(within(dialog).getByRole('textbox', { name: new RegExp(t('cook.reason')) }), { target: { value: 'sabab' } })
    fireEvent.click(within(dialog).getByRole('button', { name: t('cook.block.submit') }))
    await screen.findByRole('button', { name: t('cook.unblock') })

    // It is what the admin wanted: there is nothing to say.
    expect(screen.queryByText(t('cook.edit.statusMoved', { status: t('status.suspended') }))).not.toBeInTheDocument()
    await save()

    await waitFor(() => expect(calls.filter((call) => call.method === 'PUT').map((call) => call.body)).toEqual([{ notes: 'Muhim izoh' }]))
    expect(await screen.findByText(t('cook.edit.saved'))).toBeInTheDocument()
  })

  it('a refused save is told also when the card could not be read again', async () => {
    let isReadable = true
    const { calls } = setup(cookDetail(), (server) => [
      {
        method: 'PUT',
        path: '/api/admin/cooks/5',
        respond: () => {
          isReadable = false
          server.cook = cookDetail({ status: 'active' })
          return json({ title: 'status_changed', status: 409 }, 409)
        },
      },
      { path: '/api/admin/cooks/5', respond: () => (isReadable ? json(server.cook) : json({}, 500)) },
    ])
    await pickStatus(t('status.past_due'))
    await save()

    expect(await screen.findByText(t('cook.edit.failed'))).toBeInTheDocument()
    expect(calls.filter((call) => call.method === 'PUT')).toHaveLength(1)
  })

  it('sends the plan with the plan it replaced, and counts the plans’ cooks again', async () => {
    const { calls } = setup(cookDetail({ planId: 1 }), (server) => [
      { method: 'PUT', path: '/api/admin/cooks/5', respond: () => json(server.cook) },
    ])
    fireEvent.click(within(await form()).getByRole('combobox', { name: new RegExp(t('cook.edit.plan')) }))
    fireEvent.click(await screen.findByRole('option', { name: 'Pro' }))
    fireEvent.click(within(await form()).getByRole('button', { name: t('cook.edit.save') }))

    await waitFor(() => expect(calls.find((call) => call.method === 'PUT')?.body).toEqual({ planId: 2, expectedPlanId: 1 }))
    await waitFor(() => expect(calls.filter((call) => call.url === '/api/admin/plans')).toHaveLength(2))
  })

  it('extends the trial only from the end it shows, and says when it moved', async () => {
    const { calls } = setup(cookDetail({ status: 'trial', trialEndsAt: '2026-12-10T19:00:00Z' }), (server) => [
      {
        method: 'POST',
        path: '/api/admin/cooks/5/extend-trial',
        respond: () => {
          server.cook = cookDetail({ status: 'trial', trialEndsAt: '2026-12-17T19:00:00Z' })
          return json({ title: 'trial_changed', status: 409 }, 409)
        },
      },
    ])
    fireEvent.click(await screen.findByRole('button', { name: t('cook.trial.submit') }))

    expect(await screen.findByText(t('cook.trial.moved'))).toBeInTheDocument()
    expect(calls.find((call) => call.method === 'POST')?.body).toEqual({ days: 7, expectedTrialEndsAt: '2026-12-10T19:00:00Z' })
  })
})
