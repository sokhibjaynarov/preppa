import { describe, expect, it } from 'vitest'
import {
  MAX_URL_LENGTH,
  googleDirectionsUrl,
  googleSearchUrl,
  yandexNaviUrl,
  yandexSearchUrl,
} from './mapLinks'

// Step 13 (decisions 5–7): only the documented link forms.
describe('map links', () => {
  it('Google directions: destination lat%2Clng (comma encoded, documented)', () => {
    expect(googleDirectionsUrl(41.3111, 69.2797)).toBe(
      'https://www.google.com/maps/dir/?api=1&destination=41.3111%2C69.2797',
    )
  })

  it('Yandex Navigator: build_route_on_map with lat_to and lon_to, no key (decision 5)', () => {
    expect(yandexNaviUrl(41.3111, 69.2797)).toBe('yandexnavi://build_route_on_map?lat_to=41.3111&lon_to=69.2797')
  })

  it('a point with a decimal point whatever the locale, no exponent', () => {
    expect(googleDirectionsUrl(-0.0000012, 0.1)).toBe(
      'https://www.google.com/maps/dir/?api=1&destination=-0.000001%2C0.1',
    )
    expect(yandexNaviUrl(41.12345678, 69.1)).toBe('yandexnavi://build_route_on_map?lat_to=41.123457&lon_to=69.1')
  })

  it.each([
    [Number.NaN, 69],
    [41, Number.POSITIVE_INFINITY],
    [91, 69],
    [41, -181],
    [null, 69],
    [41, undefined],
  ])('no link for a point that is not one (%s, %s)', (lat, lng) => {
    expect(googleDirectionsUrl(lat as number, lng as number)).toBeNull()
    expect(yandexNaviUrl(lat as number, lng as number)).toBeNull()
  })

  it('Google search: the text URL-encoded (Cyrillic, space, &, #, +, comma)', () => {
    expect(googleSearchUrl('Чиланзар 9, кв. 12 & #3 +a')).toBe(
      'https://www.google.com/maps/search/?api=1&query=' +
        '%D0%A7%D0%B8%D0%BB%D0%B0%D0%BD%D0%B7%D0%B0%D1%80%209%2C%20%D0%BA%D0%B2.%2012%20%26%20%233%20%2Ba',
    )
  })

  it("Yandex search: yandex.ru with ll at Tashkent's centre and z=12 (decision 6)", () => {
    expect(yandexSearchUrl("Mirzo Ulug'bek 1")).toBe(
      "https://yandex.ru/maps/?text=Mirzo%20Ulug'bek%201&ll=69.240562,41.311081&z=12",
    )
  })

  it('no search link for an empty text', () => {
    expect(googleSearchUrl('   ')).toBeNull()
    expect(yandexSearchUrl(null)).toBeNull()
  })

  it('a very long text is cut so the link stays within 2048 characters, never mid-character', () => {
    const long = 'Юнусобод '.repeat(400)
    for (const url of [googleSearchUrl(long)!, yandexSearchUrl(long)!]) {
      expect(url.length).toBeLessThanOrEqual(MAX_URL_LENGTH)
      expect(() => decodeURIComponent(url.split('?')[1].split('&').find((part) => /^(query|text)=/.test(part))!.split('=')[1])).not.toThrow()
    }
    expect(yandexSearchUrl(long)!.endsWith('&ll=69.240562,41.311081&z=12')).toBe(true)
  })
})
