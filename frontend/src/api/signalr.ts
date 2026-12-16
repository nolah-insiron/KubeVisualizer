import * as signalR from '@microsoft/signalr'
import type { KubeEdge, KubeGraph, KubeNode } from './types'

export interface ClusterHubHandlers {
  onGraphSnapshot: (graph: KubeGraph) => void
  onNodesUpserted: (nodes: KubeNode[]) => void
  onNodesRemoved: (ids: string[]) => void
  onEdgesUpserted: (edges: KubeEdge[]) => void
  onEdgesRemoved: (keys: { source: string; target: string; relation: string }[]) => void
  onConnectionStateChange: (connected: boolean) => void
  /** A connection attempt failed and another one is scheduled (e.g. to re-check the session). */
  onRetry: () => void
}

export interface ClusterHubConnection {
  stop: () => void
}

const MAX_RETRY_DELAY_MS = 30_000

/**
 * Never gives up: 0s, then 1s, 2s, 4s ... capped at 30s, each with +-20% jitter so that
 * many open tabs don't all reconnect at the same moment after a backend restart.
 */
export function retryDelayMs(previousRetryCount: number): number {
  if (previousRetryCount === 0) return 0
  const base = Math.min(MAX_RETRY_DELAY_MS, 1000 * 2 ** (previousRetryCount - 1))
  return Math.round(base * (0.8 + Math.random() * 0.4))
}

export function connectClusterHub(handlers: ClusterHubHandlers): ClusterHubConnection {
  const connection = new signalR.HubConnectionBuilder()
    .withUrl('/hubs/cluster')
    .withAutomaticReconnect({
      nextRetryDelayInMilliseconds: ({ previousRetryCount }) => {
        if (previousRetryCount > 0) handlers.onRetry()
        return retryDelayMs(previousRetryCount)
      },
    })
    .build()

  connection.on('GraphSnapshot', handlers.onGraphSnapshot)
  connection.on('NodesUpserted', handlers.onNodesUpserted)
  connection.on('NodesRemoved', handlers.onNodesRemoved)
  connection.on('EdgesUpserted', handlers.onEdgesUpserted)
  connection.on('EdgesRemoved', handlers.onEdgesRemoved)

  // Every successful (re)connect is a new connection on the server, which answers it
  // with a full GraphSnapshot - so nothing missed while offline needs replaying.
  connection.onreconnecting(() => handlers.onConnectionStateChange(false))
  connection.onreconnected(() => handlers.onConnectionStateChange(true))
  connection.onclose(() => handlers.onConnectionStateChange(false))

  // withAutomaticReconnect only covers connections that were established once; the
  // first start() is retried here with the same delays.
  let stopped = false
  let retryTimer: ReturnType<typeof setTimeout> | undefined
  const start = (attempt: number) => {
    connection
      .start()
      .then(() => handlers.onConnectionStateChange(true))
      .catch(() => {
        if (stopped) return
        handlers.onRetry()
        retryTimer = setTimeout(() => start(attempt + 1), retryDelayMs(attempt + 1))
      })
  }
  start(0)

  return {
    stop: () => {
      stopped = true
      clearTimeout(retryTimer)
      void connection.stop()
    },
  }
}
