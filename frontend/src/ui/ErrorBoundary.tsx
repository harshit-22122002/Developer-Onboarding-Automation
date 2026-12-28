import { Component } from 'react'
import type { ReactNode } from 'react'
import { Tile } from './Display'

/** Keeps one broken page from blanking the whole application. */
export class ErrorBoundary extends Component<{ children: ReactNode }, { failed: boolean }> {
  state = { failed: false }

  static getDerivedStateFromError() {
    return { failed: true }
  }

  componentDidCatch(error: unknown) {
    console.error(error)
  }

  render() {
    if (!this.state.failed) return this.props.children
    return (
      <div className="content">
        <section className="panel crash" role="alert">
          <Tile icon="alert" tone="bad" />
          <h1>This page could not be shown</h1>
          <p className="muted">Something unexpected happened. Try again or reload the application.</p>
          <div className="row">
            <button type="button" className="primary" onClick={() => this.setState({ failed: false })}>
              Try again
            </button>
            <button type="button" onClick={() => window.location.reload()}>
              Reload
            </button>
          </div>
        </section>
      </div>
    )
  }
}
