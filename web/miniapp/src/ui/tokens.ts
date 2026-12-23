/**
 * The one size system of the Mini App (tap targets, radius, gaps). Every input, select, textarea and button takes its
 * height and corners from here, so neighbours in a row are the same height at 360 and 390 px.
 *
 * - control: a single-line input, select or button: 44 px (the platform's minimum tap target), `rounded-control`
 * - gap: 8 px between neighbours in a row or a stack (`gap-2`); 12 px between fields (`mb-3`)
 * - a row of actions or fields never stretches an item taller than the rest: use `items-end` (a field next to a button)
 *   or equal single-line content, never a bare two-column `grid` with a button in it
 */
export const controlBox = 'min-h-11 rounded-control'
export const rowGap = 'gap-2'
export const fieldGap = 'mb-3'

/**
 * Two things side by side (buttons, numbers): equally wide while the longest word of each fits, else as wide as its words
 * need, else one under the other. The phone chooses the font and the size of the text, and some are much wider than others.
 */
export const sideBySide = `flex flex-wrap ${rowGap} *:min-w-min *:flex-1`

/** The same for more than two things, or for one that keeps its half: two columns, wider where a word needs it. */
export const twoColumns = `grid grid-cols-[repeat(2,minmax(min-content,1fr))] ${rowGap}`
