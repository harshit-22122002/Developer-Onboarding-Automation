import { useContext } from 'react'
import { Link } from 'react-router-dom'
import { Icon } from '../icons'
import { DeveloperSummary, journeyStep } from './progress'
import type { DeveloperProgress } from './progress'

const JOURNEY: [path: string, title: string, detail: string][] = [
  ['/developer/agent', 'Connect computer', 'Pair the Local Agent'],
  ['/developer/environment', 'Check environment', 'Scan and analyse'],
  ['/developer/plan', 'Approve setup plan', 'Choose what runs'],
  ['/developer/progress', 'Finish setup', 'Track installation'],
]

/** The four onboarding steps. `current` is the highlighted step; finished steps come from the developer's progress. */
export function Journey({ current, summary }: { current: number; summary?: DeveloperProgress }) {
  const shared = useContext(DeveloperSummary)
  const progress = summary ?? shared
  const reached = progress ? journeyStep(progress) : 0
  return (
    <ol className="panel steps" aria-label="Onboarding steps">
      {JOURNEY.map(([to, title, detail], index) => (
        <li key={to} className={index === current ? 'now' : index < reached ? 'done' : ''}>
          <Link to={to} aria-current={index === current ? 'step' : undefined}>
            <span className="dot">
              {index < reached && index !== current ? <Icon name="check" small /> : index + 1}
            </span>
            <span>
              <b>{title}</b>
              <span className="muted small">{detail}</span>
            </span>
          </Link>
        </li>
      ))}
    </ol>
  )
}
