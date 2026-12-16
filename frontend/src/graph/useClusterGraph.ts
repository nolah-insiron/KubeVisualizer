import { useCallback, useEffect, useState } from 'react'
import { fetchClusterGraph } from '@/api/client'
import { connectClusterHub } from '@/api/signalr'
import { useGraphStore } from './graphStore'
import { useUiStore } from './uiStore'
import { useAuthStore } from '@/auth/authStore'

export function useClusterGraph() {
  const loadGraph = useGraphStore((s) => s.loadGraph)
  const upsertNodes = useGraphStore((s) => s.upsertNodes)
  const removeNodes = useGraphStore((s) => s.removeNodes)
  const upsertEdges = useGraphStore((s) => s.upsertEdges)
  const removeEdges = useGraphStore((s) => s.removeEdges)
  const setLive = useUiStore((s) => s.setLive)
  const loaded = useGraphStore((s) => s.loaded)
  const [error, setError] = useState<string | null>(null)

  const refresh = useCallback(() => {
    fetchClusterGraph()
      .then((graph) => {
        loadGraph(graph)
        setError(null)
      })
      .catch((e) => setError(String(e)))
  }, [loadGraph])

  useEffect(() => {
    // First paint from REST (fast, doesn't wait for the SignalR handshake).
    refresh()

    const connection = connectClusterHub({
      onGraphSnapshot: loadGraph,
      onNodesUpserted: upsertNodes,
      onNodesRemoved: removeNodes,
      onEdgesUpserted: upsertEdges,
      onEdgesRemoved: removeEdges,
      onConnectionStateChange: (connected) => {
        setLive(connected)
        // A dropped or refused connection may mean the session is gone (401 on negotiate).
        if (!connected) void useAuthStore.getState().refresh()
      },
    })

    return () => {
      connection.stop()
    }
  }, [refresh, loadGraph, upsertNodes, removeNodes, upsertEdges, removeEdges, setLive])

  return { loaded, error, refresh }
}
