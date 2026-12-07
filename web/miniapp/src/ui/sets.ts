import type { SetComponent } from '../api/types.ts'

/** A set's composition as one line: "Plov, Non × 2" (a count only above one). */
export function componentsText(components: readonly Pick<SetComponent, 'name' | 'qty'>[]): string {
  return components.map((component) => (component.qty > 1 ? `${component.name} × ${component.qty}` : component.name)).join(', ')
}
