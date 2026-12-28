import { Link } from 'react-router-dom'
import { useSession } from '../auth'
import { toneOf } from '../format'
import type { Tone } from '../format'
import type { IconName } from '../icons'
import type { ActivityItem } from '../types'
import { Tile, When } from '../ui/Display'

function activityLook(item: ActivityItem): [IconName, Tone] {
  switch (item.type) {
    case 'Device':
      return ['computer', '']
    case 'Scan':
      return ['scan', 'info']
    case 'Plan':
      return ['spark', '']
    case 'Approval':
      return ['shield', item.message.startsWith('Rejected') ? 'bad' : 'info']
    case 'Execution': {
      const result = item.message.split(':')[0]
      return [result === 'Completed' ? 'check' : result === 'Failed' ? 'alert' : 'clock', toneOf(result)]
    }
    default:
      return ['clock', 'neutral']
  }
}

export function Activity({
  items,
  showDeveloper = true,
}: {
  items: ActivityItem[] | null | undefined
  showDeveloper?: boolean
}) {
  const base = useSession().role === 'Admin' ? '/admin' : '/developer'
  if (!items) return <p className="muted">Loading...</p>
  if (items.length === 0) return <p className="muted">No activity yet.</p>
  return (
    <ul className="timeline">
      {items.map((item, index) => {
        const [icon, tone] = activityLook(item)
        return (
          <li key={`${item.at}-${index}`}>
            <Tile icon={icon} tone={tone} small />
            <div>
              {item.taskId ? <Link to={`${base}/tasks/${item.taskId}`}>{item.message}</Link> : <b>{item.message}</b>}
              <div className="muted small">
                {showDeveloper && item.developerEmail ? `${item.type} · ${item.developerEmail}` : item.type}
              </div>
            </div>
            <When value={item.at} />
          </li>
        )
      })}
    </ul>
  )
}
