/** One day of a combo chart: a bar and a line value. */
export type ComboPoint = {
  date: string
  bar: number
  line: number
}

export type ComboChartProps = {
  data: readonly ComboPoint[]
  barName: string
  lineName: string
  formatBar?: (value: number) => string
  formatLine?: (value: number) => string
}
