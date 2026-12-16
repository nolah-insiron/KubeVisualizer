import { useMemo, useState } from 'react'
import { Search } from 'lucide-react'
import { useReactFlow } from '@xyflow/react'
import {
  Command,
  CommandDialog,
  CommandEmpty,
  CommandGroup,
  CommandInput,
  CommandItem,
  CommandList,
} from '@/components/ui/command'
import { useGraphStore } from '@/graph/graphStore'
import { RESOURCE_META } from '@/nodes/resourceMeta'
import type { KubeNodeType } from '@/api/types'

export function SearchBox() {
  const [open, setOpen] = useState(false)
  const nodes = useGraphStore((s) => s.nodes)
  const setSelectedNodeId = useGraphStore((s) => s.setSelectedNodeId)
  const { setCenter, getZoom } = useReactFlow()

  const searchable = useMemo(
    () => nodes.filter((n) => n.type !== 'Namespace').sort((a, b) => a.data.label.localeCompare(b.data.label)),
    [nodes],
  )

  function parentOf(node: (typeof nodes)[number]) {
    return node.parentId ? nodes.find((n) => n.id === node.parentId) : undefined
  }

  function selectNode(id: string) {
    const node = nodes.find((n) => n.id === id)
    if (!node) return
    const width = node.measured?.width ?? 240
    const height = node.measured?.height ?? 120
    // A node inside a namespace box is positioned relative to that box (parentId), while
    // setCenter takes canvas coordinates: add the positions of the boxes around it.
    let { x, y } = node.position
    for (let parent = parentOf(node); parent; parent = parentOf(parent)) {
      x += parent.position.x
      y += parent.position.y
    }
    setCenter(x + width / 2, y + height / 2, {
      zoom: Math.max(getZoom(), 1),
      duration: 500,
    })
    setSelectedNodeId(id)
    setOpen(false)
  }

  return (
    <>
      <button
        onClick={() => setOpen(true)}
        className="flex h-8 w-56 items-center gap-2 rounded-lg border border-input bg-secondary/60 px-2.5 text-xs text-muted-foreground hover:bg-secondary"
      >
        <Search size={13} />
        Search resources...
        <kbd className="ml-auto rounded border border-border px-1 font-mono text-[10px]">⌘K</kbd>
      </button>
      <CommandDialog open={open} onOpenChange={setOpen} title="Search resources" description="Jump to a resource">
        <Command>
          <CommandInput placeholder="Search pods, services, deployments..." />
          <CommandList>
            <CommandEmpty>No resources found.</CommandEmpty>
            <CommandGroup>
              {searchable.map((node) => {
                const type = node.type as KubeNodeType
                const meta = RESOURCE_META[type]
                const ns = (node.data as { namespace?: string }).namespace
                return (
                  <CommandItem key={node.id} value={`${node.data.label} ${type} ${ns ?? ''}`} onSelect={() => selectNode(node.id)}>
                    <meta.icon size={14} style={{ color: meta.accent }} />
                    <span>{node.data.label}</span>
                    <span className="ml-auto text-xs text-muted-foreground">
                      {meta.label}
                      {ns ? ` · ${ns}` : ''}
                    </span>
                  </CommandItem>
                )
              })}
            </CommandGroup>
          </CommandList>
        </Command>
      </CommandDialog>
    </>
  )
}
