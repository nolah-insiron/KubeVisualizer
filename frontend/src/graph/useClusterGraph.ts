import { useCallback, useEffect, useState } from 'react'
import { fetchClusterGraph } from '@/api/client'
import { connectClusterHub } from '@/api/signalr'
import { useFeatureStore } from '@/api/featureStore'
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
    // The flags change only with a backend restart, so loading them with the graph (on
    // mount and on the toolbar's refresh) is enough.
    void useFeatureStore.getState().load()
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
      // A full graph from the hub (every connect and reconnect) also ends a failed REST
      // load's error, e.g. a Refresh that hit a restarting backend.
      onGraphSnapshot: (graph) => {
        loadGraph(graph)
        setError(null)
      },
      onNodesUpserted: upsertNodes,
      onNodesRemoved: removeNodes,
      onEdgesUpserted: upsertEdges,
      onEdgesRemoved: removeEdges,
      onConnectionStateChange: (connected) => {
        setLive(connected)
        // A dropped connection may mean the session is gone (negotiate then answers 401).
        if (!connected) void useAuthStore.getState().refresh()
      },
      // The hub keeps retrying forever, so re-check the session on every failed attempt:
      // once it is gone, the login page replaces the graph and this connection is stopped.
      onRetry: () => void useAuthStore.getState().refresh(),
    })

    return () => {
      connection.stop()
    }
  }, [refresh, loadGraph, upsertNodes, removeNodes, upsertEdges, removeEdges, setLive])

  return { loaded, error, refresh }
}
