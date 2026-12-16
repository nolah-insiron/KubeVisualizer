import type { ReactNode } from 'react'
import { Handle, Position } from '@xyflow/react'
import { cn } from '@/lib/utils'

interface NodeShellProps {
  icon: ReactNode
  accentVar: string
  kind: string
  title: string
  subtitle?: ReactNode
  selected?: boolean
  dimmed?: boolean
  children?: ReactNode
  hasTarget?: boolean
  hasSource?: boolean
  /** Side the target handle sits on. Cards in the cluster-scoped lane, below the namespaces, take theirs on top. */
  targetPosition?: Position
  width?: number
}

/**
 * Common chrome for every resource node: icon, kind label, title, optional
 * subtitle, and a body slot for type-specific fields. Keeps every custom
 * node visually consistent (border, shadow, handles) while letting each
 * resource type own its own content.
 */
export function NodeShell({
  icon,
  accentVar,
  kind,
  title,
  subtitle,
  selected,
  dimmed,
  children,
  hasTarget = true,
  hasSource = true,
  targetPosition = Position.Left,
  width = 240,
}: NodeShellProps) {
  return (
    <div
      style={{ width, borderColor: selected ? accentVar : undefined }}
      className={cn(
        'rounded-xl border bg-card/95 shadow-lg backdrop-blur-sm transition-opacity duration-200',
        'border-border',
        selected && 'ring-2 ring-offset-0',
        dimmed && 'opacity-25',
      )}
    >
      {hasTarget && (
        <Handle type="target" position={targetPosition} className="!h-2 !w-2 !border-0" style={{ background: accentVar }} />
      )}
      {hasSource && (
        <Handle type="source" position={Position.Right} className="!h-2 !w-2 !border-0" style={{ background: accentVar }} />
      )}

      <div
        className="flex items-center gap-2 rounded-t-xl border-b border-border px-3 py-1.5"
        style={{ background: `color-mix(in oklch, ${accentVar} 14%, transparent)` }}
      >
        <span className="flex h-5 w-5 items-center justify-center rounded-md" style={{ color: accentVar }}>
          {icon}
        </span>
        <span className="text-[11px] font-medium uppercase tracking-wide text-muted-foreground">{kind}</span>
      </div>

      <div className="px-3 py-2.5">
        <div className="truncate text-sm font-semibold text-foreground" title={title}>
          {title}
        </div>
        {subtitle && <div className="truncate text-xs text-muted-foreground">{subtitle}</div>}
        {children && <div className="mt-2 space-y-1">{children}</div>}
      </div>
    </div>
  )
}

export function FieldRow({ label, value }: { label: string; value: ReactNode }) {
  return (
    <div className="flex items-center justify-between gap-2 text-xs">
      <span className="text-muted-foreground">{label}</span>
      <span className="truncate font-medium text-foreground">{value}</span>
    </div>
  )
}
