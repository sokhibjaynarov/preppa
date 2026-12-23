import type { Map as MapLibreMap, Marker } from 'maplibre-gl'
import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import type { ApiClient } from '../api/client.ts'
import { t } from '../i18n/index.ts'
import { getCurrentLocation } from '../telegram/sdk.ts'
import { Icon } from '../ui/Icon.tsx'
import { Button } from '../ui/ui.tsx'
import { defaultCenter, loadMap, mapTiming } from './loadMap.ts'
import { useMapsConfig } from './mapsConfig.ts'
import { hasWebGL } from './webgl.ts'

export type MapPoint = { lat: number; lng: number }

type Props = {
  api: ApiClient
  /** The saved point; null until the user picks one. */
  value: MapPoint | null
  onChange: (point: MapPoint) => void
  /** Under the map: what to do on it. Without one it is the map of an address, where an order goes to. */
  hint?: string
  /** Shown instead of the map when it cannot work (no WebGL, style or tile error, 10 s): the bot fallback. */
  fallback: ReactNode
}

/**
 * The point of an address (SPEC "Manzillar va xarita"): "Hozirgi joylashuvim" (Telegram LocationManager) or a tap on
 * the map; the pin can be dragged. OSM attribution stays expanded. No geocoder: the text fields are the user's own.
 */
export function MapPicker({ api, value, onChange, hint = t('mapHint'), fallback }: Props) {
  const [broken, setFailed] = useState(() => !hasWebGL())
  const [locating, setLocating] = useState(false)
  const [locationRefused, setLocationRefused] = useState(false)
  const config = useMapsConfig(api, !broken)
  const failed = broken || config.isError
  const styleUrl = config.data?.styleUrl ?? null
  const container = useRef<HTMLDivElement>(null)
  const mapRef = useRef<MapLibreMap | null>(null)
  const pinRef = useRef<Marker | null>(null)
  const valueRef = useRef(value)
  const onChangeRef = useRef(onChange)
  useEffect(() => {
    valueRef.current = value
    onChangeRef.current = onChange
  })

  useEffect(() => {
    if (failed || styleUrl === null || !container.current) return
    const element = container.current
    let cancelled = false
    let loaded = false
    let map: MapLibreMap | null = null
    const fail = () => {
      if (!cancelled && !loaded) setFailed(true)
    }
    const timer = window.setTimeout(fail, mapTiming.loadTimeoutMs)

    loadMap().then((maplibre) => {
      if (cancelled) return
      const start = valueRef.current
      map = new maplibre.Map({
        container: element,
        style: styleUrl,
        center: [(start ?? defaultCenter).lng, (start ?? defaultCenter).lat],
        zoom: start ? 16 : 11,
        attributionControl: false,
      })
      // OpenStreetMap's licence asks for its credit to be shown: expanded, never collapsed into an "i".
      map.addControl(new maplibre.AttributionControl({ compact: false }))
      const pin = new maplibre.Marker({ draggable: true })
      if (start) pin.setLngLat([start.lng, start.lat]).addTo(map)
      pin.on('dragend', () => {
        const point = pin.getLngLat()
        onChangeRef.current({ lat: point.lat, lng: point.lng })
      })
      map.on('click', (event) => {
        pin.setLngLat(event.lngLat).addTo(map!)
        onChangeRef.current({ lat: event.lngLat.lat, lng: event.lngLat.lng })
      })
      map.on('load', () => {
        loaded = true
        window.clearTimeout(timer)
      })
      // Before the first load an error means the style or its tiles are unreachable; later a single tile may fail.
      map.on('error', fail)
      mapRef.current = map
      pinRef.current = pin
    }, fail)

    return () => {
      cancelled = true
      window.clearTimeout(timer)
      map?.remove()
      mapRef.current = null
      pinRef.current = null
    }
  }, [failed, styleUrl])

  // A point from outside the map ("Hozirgi joylashuvim", the bot fallback): move the pin there.
  useEffect(() => {
    const map = mapRef.current
    const pin = pinRef.current
    if (!map || !pin || !value) return
    const current = pin.getLngLat?.()
    if (current && current.lat === value.lat && current.lng === value.lng) return
    pin.setLngLat([value.lng, value.lat]).addTo(map)
    map.flyTo({ center: [value.lng, value.lat], zoom: 16 })
  }, [value])

  const locate = async () => {
    setLocating(true)
    setLocationRefused(false)
    const result = await getCurrentLocation()
    setLocating(false)
    if (result.kind === 'point') onChange({ lat: result.lat, lng: result.lng })
    else setLocationRefused(true)
  }

  return (
    <div className="grid gap-2">
      <Button onClick={() => void locate()} busy={locating}>
        <Icon name="location" size={18} />
        {t('mapCurrentLocation')}
      </Button>
      {locationRefused && <p className="text-sm text-tg-hint">{t('mapLocationRefused')}</p>}
      {failed ? (
        <>
          {value && <p className="text-sm font-semibold">{t('mapPointSet')}</p>}
          <p className="text-sm text-tg-hint">{t('mapUnavailable')}</p>
          {fallback}
        </>
      ) : (
        <>
          <div ref={container} role="region" aria-label={t('mapLabel')} className="h-72 w-full overflow-hidden rounded-card border border-tg-line" />
          <p className="text-[13px] text-tg-hint">{hint}</p>
        </>
      )}
    </div>
  )
}
