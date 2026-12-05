import { pixel, type TableColumn } from '@astryxdesign/core/Table'
import { describe, expect, it } from 'vitest'
import { withColumnFloor } from './tableColumns.ts'

type Row = { a: string; b: string } & Record<string, unknown>

describe('withColumnFloor', () => {
  it('gives a column without a width a floor and keeps explicit widths', () => {
    const fixed = pixel(90)
    const columns: TableColumn<Row>[] = [
      { key: 'a', header: 'A' },
      { key: 'b', header: 'B', width: fixed },
    ]

    const result = withColumnFloor(columns, 140)

    expect(result[0].width).toEqual({ type: 'proportional', value: 1, minWidth: 140 })
    expect(result[1].width).toBe(fixed)
  })
})
