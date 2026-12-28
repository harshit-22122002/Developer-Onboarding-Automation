import type { ReactNode } from 'react'
import { Icon } from '../icons'

export function AddButton({
  onClick,
  children,
  disabled,
}: {
  onClick: () => void
  children: ReactNode
  disabled?: boolean
}) {
  return (
    <button type="button" className="primary" onClick={onClick} disabled={disabled}>
      <Icon name="plus" small />
      {children}
    </button>
  )
}
