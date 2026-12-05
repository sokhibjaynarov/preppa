/** MapLibre needs WebGL; without it (old Android WebView, disabled GPU) the screen offers the bot fallback. */
export function hasWebGL(): boolean {
  try {
    const canvas = document.createElement('canvas')
    return Boolean(canvas.getContext('webgl2') ?? canvas.getContext('webgl'))
  } catch {
    return false
  }
}
