import type { AddressKind, OrderStatus } from '../api/types.ts'

/** `GET /api/courier/page`: the server's whitelist (no comment, gift, price, balance or card). */
export type CourierPageData = {
  language: 'uz' | 'ru' | 'en'
  cookName: string
  courierName: string | null
  menuDate: string
  expiresAt: string
  started: boolean
  stops: CourierStop[]
}

export type CourierStop = {
  addressId: number
  kind: AddressKind
  name: string
  lat: number | null
  lng: number | null
  addressText: string | null
  entrance: string | null
  floor: string | null
  apartment: string | null
  landmark: string | null
  note: string | null
  contactName: string | null
  phone: string | null
  cash: number
  orders: CourierOrder[]
}

export type CourierOrder = {
  id: number
  customerName: string
  lines: { name: string; qty: number }[]
  status: OrderStatus
  cash: boolean
  remaining: number
  marked: number | null
}
