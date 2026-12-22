import { Component, useEffect } from 'react'
import type { ReactNode } from 'react'
import { hideNativeButtons } from '../telegram/sdk.ts'
import { Button, Screen } from '../ui/ui.tsx'
import { isChunkError, reloadItself, reloadPage } from './chunks.ts'
import { reportError, setErrorRoute } from './report.ts'
import { knownTexts } from './texts.ts'

type Level = 'app' | 'screen'

/** What is left when a screen or the whole app broke: static texts and a button of the page itself, not Telegram's. */
function Crash({ level, reloading }: { level: Level; reloading: boolean }) {
  const texts = knownTexts()
  useEffect(() => hideNativeButtons(level === 'app' ? 'all' : 'main'), [level])

  const body = reloading ? (
    <p role="status" className="py-8 text-center">
      {texts.loading}
    </p>
  ) : (
    <Screen title={texts.title}>
      <p role="alert" className="mb-4">
        {texts.text}
      </p>
      <Button variant="primary" onClick={reloadPage}>
        {texts.reload}
      </Button>
    </Screen>
  )
  return level === 'app' ? <main className="mx-auto max-w-160 px-4 pt-[calc(1rem+var(--app-top))]">{body}</main> : body
}

type Props = {
  /** `app`: around everything, with its own `<main>`. `screen`: inside the shell, so the tab bar and the header stay. */
  level: Level
  /** Another value (the next screen) clears the error. */
  resetKey?: unknown
  /** The screen's pattern for the reports ("/customer/order", no id). */
  route?: string
  children: ReactNode
}

/** The error on screen; `at` is the `resetKey` it broke at, once React has told us (`componentDidCatch`). */
type State = { crash: { reloading: boolean; at?: unknown } | null }

/**
 * A render that throws, or a screen whose file does not load, shows a way out instead of a blank page. A class because
 * React has no hook for it.
 */
export class ErrorBoundary extends Component<Props, State> {
  state: State = { crash: null }

  static getDerivedStateFromError(): State {
    return { crash: { reloading: false } }
  }

  componentDidMount() {
    if (this.props.route) setErrorRoute(this.props.route)
  }

  componentDidUpdate() {
    if (this.props.route) setErrorRoute(this.props.route)
  }

  componentDidCatch(error: unknown) {
    const missingFile = isChunkError(error)
    reportError(missingFile ? 'chunk' : 'render', error)
    this.setState({ crash: { reloading: missingFile && reloadItself(), at: this.props.resetKey } })
  }

  render() {
    const { crash } = this.state
    const { level, resetKey, children } = this.props
    const here = crash !== null && (crash.at === undefined || crash.at === resetKey)
    return here ? <Crash level={level} reloading={crash.reloading} /> : children
  }
}
