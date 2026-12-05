import { proportional, type TableColumn } from '@astryxdesign/core/Table'

/**
 * Gives every column without a `width` a readable floor. Astryx sizes data-driven columns from their
 * definitions, so on a phone the default 60 px floor squeezes headings and text into one letter per
 * line; with a larger floor the table keeps its width and scrolls inside its own container.
 */
export function withColumnFloor<T extends Record<string, unknown>>(
  columns: TableColumn<T>[],
  floor = 120,
): TableColumn<T>[] {
  return columns.map((column) => (column.width === undefined ? { ...column, width: proportional(1, { minWidth: floor }) } : column))
}
