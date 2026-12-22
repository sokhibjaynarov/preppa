/**
 * The days of the week as equal toggle chips in ONE row: seven `minmax(0, 1fr)` columns, so the last day never wraps to a
 * second line at 360 px. Each chip is a real (visually hidden) checkbox inside its label, 44 px tall; a chosen day is the
 * accent fill with a thin outline (as in `Segmented`). `value` and what `onChange` returns are in week order.
 */
export function DayChips({
  label,
  days,
  name,
  value,
  onChange,
}: {
  label: string
  days: readonly number[]
  name: (day: number) => string
  value: readonly number[]
  onChange: (days: number[]) => void
}) {
  const toggle = (day: number, on: boolean) => onChange(days.filter((other) => (other === day ? on : value.includes(other))))
  return (
    <fieldset className="mb-3 min-w-0">
      <legend className="sr-only">{label}</legend>
      <div className="grid grid-cols-7 gap-1">
        {days.map((day) => (
          <label
            key={day}
            className="grid min-h-11 min-w-0 cursor-pointer place-items-center rounded-control bg-tg-hint/15 text-sm font-semibold has-checked:bg-tg-button has-checked:text-tg-button-text has-checked:ring-1 has-checked:ring-tg-button-text has-focus-visible:outline-2 has-focus-visible:outline-offset-2 has-focus-visible:outline-tg-link"
          >
            <input type="checkbox" className="sr-only" checked={value.includes(day)} onChange={(event) => toggle(day, event.target.checked)} />
            {name(day)}
          </label>
        ))}
      </div>
    </fieldset>
  )
}
