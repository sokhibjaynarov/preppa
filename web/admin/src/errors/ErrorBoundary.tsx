import { Component, type ReactNode } from 'react'
import { isChunkError, reportError } from './report.ts'

type Props = {
  children: ReactNode
  /** Shown instead of the children after a render error. */
  fallback: ReactNode
}

/** React has no hook for catching render errors, so this is the panel's one class component. */
export class ErrorBoundary extends Component<Props, { failed: boolean }> {
  state = { failed: false }

  static getDerivedStateFromError() {
    return { failed: true }
  }

  componentDidCatch(error: unknown) {
    reportError(isChunkError(error) ? 'chunk' : 'render', error)
  }

  render() {
    return this.state.failed ? this.props.fallback : this.props.children
  }
}
