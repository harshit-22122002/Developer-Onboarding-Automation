import type { ReactNode } from 'react'
import { Link } from 'react-router-dom'
import { Icon } from '../icons'

interface PageProps {
  title: string
  subtitle?: string
  actions?: ReactNode
  back?: [path: string, label: string]
  children?: ReactNode
}

export function Page({ title, subtitle, actions, back, children }: PageProps) {
  return (
    <div className="content">
      <header className="page-header">
        <div>
          {back ? (
            <Link className="back-link" to={back[0]}>
              <Icon name="back" small />
              {back[1]}
            </Link>
          ) : null}
          <h1>{title}</h1>
          {subtitle ? <p>{subtitle}</p> : null}
        </div>
        {actions ? <div className="row">{actions}</div> : null}
      </header>
      {children}
    </div>
  )
}

interface PanelProps {
  title?: string
  subtitle?: ReactNode
  actions?: ReactNode
  /** Removes the padding so a table or list reaches the edges. */
  flush?: boolean
  className?: string
  children?: ReactNode
}

export function Panel({ title, subtitle, actions, flush, className = '', children }: PanelProps) {
  return (
    <section className={`panel${flush ? ' flush' : ''} ${className}`}>
      {title || actions ? (
        <div className="panel-header">
          <div>
            <h2>{title}</h2>
            {subtitle ? <p className="muted small">{subtitle}</p> : null}
          </div>
          {actions ? <div className="row">{actions}</div> : null}
        </div>
      ) : null}
      {children}
    </section>
  )
}
