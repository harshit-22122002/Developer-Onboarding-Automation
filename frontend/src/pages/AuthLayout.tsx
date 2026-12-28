import type { ReactNode } from 'react'
import { Icon } from '../icons'
import { Brand } from '../Layout'

export function AuthLayout({ children }: { children: ReactNode }) {
  return (
    <main className="auth">
      <section className="auth-hero">
        <Brand />
        <div>
          <h2>From new laptop to first commit, faster.</h2>
          <p className="lead">
            Scan your computer, review an AI-explained setup plan and install exactly what your project needs.
          </p>
          <ul className="glass">
            {['Required software installed', 'Project repository cloned', 'Environment variables in place'].map(
              (item) => (
                <li key={item}>
                  <span className="ok">
                    <Icon name="check" small />
                  </span>
                  {item}
                </li>
              ),
            )}
          </ul>
        </div>
        <span className="small foot">Developer Onboarding Automation</span>
      </section>
      <section className="auth-side">{children}</section>
    </main>
  )
}
