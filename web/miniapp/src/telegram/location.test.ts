import { beforeEach, describe, expect, it, vi } from 'vitest'

const location = vi.hoisted(() => ({
  isSupported: vi.fn(() => true),
  isMounted: vi.fn(() => false),
  mount: vi.fn(async () => {}),
  requestLocation: vi.fn(async (): Promise<{ latitude: number; longitude: number } | null> => null),
}))
vi.mock('@tma.js/sdk-react', () => ({ locationManager: location }))

const { getCurrentLocation } = await import('./sdk.ts')

describe('"Hozirgi joylashuvim" (LocationManager)', () => {
  beforeEach(() => {
    location.isSupported.mockReturnValue(true)
    location.isMounted.mockReturnValue(false)
    location.mount.mockClear()
    location.requestLocation.mockReset()
  })

  it('is unsupported on clients without LocationManager (before Mini Apps 8.0, outside Telegram)', async () => {
    location.isSupported.mockReturnValue(false)

    await expect(getCurrentLocation()).resolves.toEqual({ kind: 'unsupported' })
    expect(location.requestLocation).not.toHaveBeenCalled()
  })

  it('is unsupported when the SDK throws (not in Telegram)', async () => {
    location.isSupported.mockImplementation(() => {
      throw new Error('not in Telegram')
    })

    await expect(getCurrentLocation()).resolves.toEqual({ kind: 'unsupported' })
  })

  it('is denied when the user refuses the permission', async () => {
    location.requestLocation.mockResolvedValue(null)

    await expect(getCurrentLocation()).resolves.toEqual({ kind: 'denied' })
    expect(location.mount).toHaveBeenCalledOnce()
  })

  it('returns the point the device gave', async () => {
    location.requestLocation.mockResolvedValue({ latitude: 41.311081, longitude: 69.240562 })

    await expect(getCurrentLocation()).resolves.toEqual({ kind: 'point', lat: 41.311081, lng: 69.240562 })
  })
})
