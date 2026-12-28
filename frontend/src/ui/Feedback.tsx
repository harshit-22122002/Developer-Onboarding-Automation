import { useEffect, useState } from 'react'
import { Icon } from '../icons'

export function Messages({ error, message, onRetry }: { error?: string; message?: string; onRetry?: () => void }) {
  return (
    <>
      {error ? (
        <div className="alert error between" role="alert">
          <span>{error}</span>
          {onRetry ? (
            <button type="button" className="sm" onClick={onRetry}>
              Try again
            </button>
          ) : null}
        </div>
      ) : null}
      {message ? <Toast key={message} text={message} /> : null}
    </>
  )
}

export function Warnings({ items, title }: { items?: string[] | null; title?: string }) {
  if (!items?.length) return null
  return (
    <div className="alert warn" role="status">
      <Icon name="alert" small />
      <div>
        {title ? <b>{title}</b> : null}
        {items.map((item) => (
          <p key={item}>{item}</p>
        ))}
      </div>
    </div>
  )
}

function Toast({ text }: { text: string }) {
  const [visible, setVisible] = useState(true)
  useEffect(() => {
    const timer = setTimeout(() => setVisible(false), 4000)
    return () => clearTimeout(timer)
  }, [])
  return visible ? (
    <div className="toast" role="status">
      <Icon name="check" small />
      {text}
    </div>
  ) : null
}
