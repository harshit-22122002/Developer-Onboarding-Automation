import { useCallback, useEffect, useRef, useState } from 'react'
import { ApiError, api, errorMessage } from './api'

/** Loads a resource and, when an interval is given, keeps it fresh by polling. */
export function useApi<T>(path: string | null, intervalMs = 0) {
  const [state, setState] = useState<{ path: string | null; data: T | null; error: string }>({
    path: null,
    data: null,
    error: '',
  })

  const latest = useRef(0)
  const inFlight = useRef(false)

  const reload = useCallback(async () => {
    if (!path) return
    if (inFlight.current) return
    inFlight.current = true
    // Only the newest request may update the screen; an older one can finish after it.
    const request = ++latest.current
    try {
      const data = await api<T>(path)
      if (request === latest.current) setState({ path, data, error: '' })
    } catch (err) {
      if (request !== latest.current) return
      setState((previous) => ({ path, data: previous.path === path ? previous.data : null, error: errorMessage(err) }))
    } finally {
      inFlight.current = false
    }
  }, [path])

  useEffect(() => {
    reload()
    window.addEventListener('online', reload)
    const timer = intervalMs ? setInterval(reload, intervalMs) : undefined
    return () => {
      window.removeEventListener('online', reload)
      clearInterval(timer)
    }
  }, [reload, intervalMs])

  // Data belonging to a previously selected path is never shown.
  const current = state.path === path
  return { data: current ? state.data : null, error: current ? state.error : '', reload }
}

/** Runs a mutation and keeps its busy, success and error state. */
export function useAction() {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')
  const [fields, setFields] = useState<Record<string, string>>({})
  const [status, setStatus] = useState(0)
  const running = useRef(false)

  /** Resolves to the work's result wrapped in an object, or null when it failed or another change is still running. */
  async function run<T>(
    work: () => Promise<T>,
    success: string | ((value: T) => string) = '',
  ): Promise<{ value: T } | null> {
    // A double click arrives before the button is re-rendered as disabled.
    if (running.current) return null
    running.current = true
    setBusy(true)
    setError('')
    setFields({})
    setStatus(0)
    setMessage('')
    try {
      const value = await work()
      setMessage(typeof success === 'function' ? success(value) : success)
      return { value }
    } catch (err) {
      setError(errorMessage(err))
      if (err instanceof ApiError) {
        setFields(err.fields)
        setStatus(err.status)
      }
      return null
    } finally {
      running.current = false
      setBusy(false)
    }
  }

  const clear = useCallback(() => {
    setError('')
    setFields({})
    setStatus(0)
    setMessage('')
  }, [])

  const notify = useCallback(
    (success: string) => {
      clear()
      setMessage(success)
    },
    [clear],
  )

  return { busy, error, message, fields, status, run, clear, notify }
}

export type Action = ReturnType<typeof useAction>
