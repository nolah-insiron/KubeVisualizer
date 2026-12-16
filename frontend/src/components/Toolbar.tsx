import { RefreshCw, Maximize2, LogOut } from 'lucide-react'
import { useAuthStore } from '@/auth/authStore'
import { useReactFlow } from '@xyflow/react'
import { Button } from '@/components/ui/button'
import { Separator } from '@/components/ui/separator'
import { NamespaceFilter } from './NamespaceFilter'
import { ResourceTypeFilter } from './ResourceTypeFilter'
import { SearchBox } from './SearchBox'
import { LiveIndicator } from './LiveIndicator'
import { StatsBar } from './StatsBar'

export function Toolbar({ onRefresh }: { onRefresh: () => void }) {
  const { fitView } = useReactFlow()
  const logout = useAuthStore((s) => s.logout)

  return (
    <div className="absolute left-3 right-3 top-3 z-20 flex items-center gap-3 rounded-xl border border-border bg-card/90 px-3 py-2 shadow-lg backdrop-blur-sm">
      <div className="flex items-center gap-1.5 pr-1 text-sm font-semibold tracking-tight">
        <span className="text-primary">☸</span>
        KubeVisualizer
      </div>
      <Separator orientation="vertical" className="h-5" />
      <NamespaceFilter />
      <ResourceTypeFilter />
      <Separator orientation="vertical" className="h-5" />
      <SearchBox />

      <div className="ml-auto flex items-center gap-2">
        <StatsBar />
        <Separator orientation="vertical" className="h-5" />
        <Button variant="ghost" size="icon-sm" title="Fit view" onClick={() => fitView({ duration: 400 })}>
          <Maximize2 size={14} />
        </Button>
        <Button variant="ghost" size="icon-sm" title="Refresh" onClick={onRefresh}>
          <RefreshCw size={14} />
        </Button>
        <LiveIndicator />
        <Button variant="ghost" size="icon-sm" title="Sign out" onClick={() => void logout()}>
          <LogOut size={14} />
        </Button>
      </div>
    </div>
  )
}
