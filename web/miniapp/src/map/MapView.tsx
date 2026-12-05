import type { Map as MapLibreMap } from 'maplibre-gl'
import { useEffect, useRef, useState } from 'react'
import type { ApiClient } from '../api/client.ts'
import { t } from '../i18n/index.ts'
import { loadMap, mapTiming } from './loadMap.ts'
import { useMapsConfig } from './mapsConfig.ts'
import { hasWebGL } from './webgl.ts'

/** `number`: the pin's number when it should match a list (default: its place among the markers). */
export type MapMarker = { id: number | string; lat: number; lng: number; label: string; number?: number }

/**
 * Read-only points on a map ("Manzillar", "Xulosa"). Addresses without a point are not passed in (they stay in the
 * list). Without WebGL or a style the map is simply left out: the list beside it says everything.
 */
export function MapView({ api, markers }: { api: ApiClient; markers: MapMarker[] }) {
  const [broken, setFailed] = useState(() => !hasWebGL())
  const config = useMapsConfig(api, !broken && markers.length > 0)
  const failed = broken || config.isError
  const styleUrl = config.data?.styleUrl ?? null
  const container = useRef<HTMLDivElement>(null)
  const key = markers.map((marker) => `${marker.id}:${marker.lat}:${marker.lng}:${marker.label}:${marker.number}`).join('|')
  const markersRef = useRef(markers)
  useEffect(() => {
    markersRef.current = markers
  })

  useEffect(() => {
    if (failed || styleUrl === null || !container.current || key === '') return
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
      const points = markersRef.current
      const first = points[0]!
      map = new maplibre.Map({ container: element, style: styleUrl, center: [first.lng, first.lat], zoom: 14, attributionControl: false })
      map.addControl(new maplibre.AttributionControl({ compact: false }))
      points.forEach((point, index) => {
        const marker = new maplibre.Marker().setLngLat([point.lng, point.lat]).addTo(map!)
        const pin = marker.getElement()
        const label = `${point.number ?? index + 1}. ${point.label}`
        pin.setAttribute('aria-label', label)
        pin.setAttribute('title', label)
      })
      if (points.length > 1) {
        const bounds = points.reduce((box, point) => box.extend([point.lng, point.lat]), new maplibre.LngLatBounds())
        map.fitBounds(bounds, { padding: 40, maxZoom: 16, animate: false })
      }
      map.on('load', () => {
        loaded = true
        window.clearTimeout(timer)
      })
      map.on('error', fail)
    }, fail)

    return () => {
      cancelled = true
      window.clearTimeout(timer)
      map?.remove()
    }
  }, [failed, styleUrl, key])

  if (markers.length === 0 || failed) return null
  return <div ref={container} role="region" aria-label={t('mapLabel')} className="mb-3 h-64 w-full overflow-hidden rounded-card border border-tg-line" />
}
