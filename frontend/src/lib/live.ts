import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr'
import { useEffect, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { API_BASE } from './api'

export type LiveStatus = 'connecting' | 'live' | 'offline'

/**
 * Subscribes to branch change notifications. The message carries no financial
 * data: it just invalidates queries so the UI refetches from the API.
 * Reconnecting re-subscribes and refetches, which recovers missed updates.
 */
export function useLiveUpdates(branchId: string | undefined): LiveStatus {
  const qc = useQueryClient()
  const [status, setStatus] = useState<LiveStatus>('offline')

  useEffect(() => {
    if (!branchId) { setStatus('offline'); return }
    let cancelled = false
    const conn = new HubConnectionBuilder()
      .withUrl(`${API_BASE}/hubs/ledger`)
      .withAutomaticReconnect()
      .configureLogging(LogLevel.None)
      .build()

    const refresh = () => {
      for (const key of [['students'], ['student'], ['collection'], ['dues']])
        void qc.invalidateQueries({ queryKey: key })
    }

    conn.on('ledger.changed', refresh)
    conn.onreconnecting(() => { if (!cancelled) setStatus('connecting') })
    conn.onreconnected(() => {
      if (cancelled) return
      setStatus('live')
      void conn.invoke('SubscribeBranch', branchId).catch(() => {})
      refresh()   // catch up on anything missed while disconnected
    })
    conn.onclose(() => { if (!cancelled) setStatus('offline') })

    setStatus('connecting')
    void conn.start()
      .then(() => {
        if (cancelled) return
        setStatus('live')
        return conn.invoke('SubscribeBranch', branchId)
      })
      .catch(() => { if (!cancelled) setStatus('offline') })

    return () => { cancelled = true; void conn.stop() }
  }, [branchId, qc])

  return status
}
