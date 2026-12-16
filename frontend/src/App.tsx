import { useEffect } from 'react'
import { ReactFlow, Background, Controls, MiniMap, ReactFlowProvider } from '@xyflow/react'
import { useGraphStore } from '@/graph/graphStore'
import { useClusterGraph } from '@/graph/useClusterGraph'
import { useVisibleGraph } from '@/graph/filters'
import { nodeTypes } from '@/nodes'
import { RESOURCE_META } from '@/nodes/resourceMeta'
import { DetailsPanel } from '@/panels/DetailsPanel'
import { Toolbar } from '@/components/Toolbar'
import { useAuthStore } from '@/auth/authStore'
import { LoginPage } from '@/auth/LoginPage'

function GraphCanvas() {
  const { loaded, error, refresh } = useClusterGraph()
  const { nodes, edges } = useVisibleGraph()
  const onNodesChange = useGraphStore((s) => s.onNodesChange)
  const onEdgesChange = useGraphStore((s) => s.onEdgesChange)
  const onNodeDragStop = useGraphStore((s) => s.onNodeDragStop)
  const setSelectedNodeId = useGraphStore((s) => s.setSelectedNodeId)

  return (
    <div className="relative h-screen w-screen bg-background text-foreground">
      {error && (
        // Text only: clicks go through to the canvas and the toolbar (e.g. Refresh).
        <div className="pointer-events-none absolute inset-0 z-30 flex items-center justify-center text-sm text-destructive">
          Failed to load cluster: {error}
        </div>
      )}
      {!loaded && !error && (
        <div className="absolute inset-0 z-10 flex items-center justify-center text-sm text-muted-foreground">
          Loading cluster...
        </div>
      )}
      <ReactFlow
        nodes={nodes}
        edges={edges}
        nodeTypes={nodeTypes}
        onNodesChange={onNodesChange}
        onEdgesChange={onEdgesChange}
        onNodeDragStop={(_, node) => onNodeDragStop(node.id)}
        onNodeClick={(_, node) => setSelectedNodeId(node.id)}
        onPaneClick={() => setSelectedNodeId(null)}
        // The graph mirrors the cluster: nothing in it can be deleted from the UI (React
        // Flow's default would remove the selected node, and a namespace's whole content,
        // on Backspace).
        deleteKeyCode={null}
        fitView
        forceColorMode="dark"
        minZoom={0.05}
        attributionPosition="bottom-center"
      >
        <Background gap={24} color="var(--color-border)" />
        <Controls className="!border !border-border !bg-card !shadow-lg [&>button]:!border-border [&>button]:!bg-card [&>button]:!text-foreground" />
        <MiniMap
          pannable
          zoomable
          className="!border !border-border !bg-card"
          maskColor="color-mix(in oklch, var(--color-background) 70%, transparent)"
          nodeColor={(n) => RESOURCE_META[n.type as keyof typeof RESOURCE_META]?.accent ?? '#888'}
        />
      </ReactFlow>
      <Toolbar onRefresh={refresh} />
      <DetailsPanel />
    </div>
  )
}

export default function App() {
  const status = useAuthStore((s) => s.status)
  const refreshAuth = useAuthStore((s) => s.refresh)

  useEffect(() => {
    void refreshAuth()
  }, [refreshAuth])

  // The graph (and its REST/SignalR traffic) only exists while there is a session.
  if (status !== 'authenticated') return <LoginPage />

  return (
    <ReactFlowProvider>
      <GraphCanvas />
    </ReactFlowProvider>
  )
}
