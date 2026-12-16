import type { KubeNodeProps } from './shared/kubeNodeProps'
import type { VolumeNodeData } from '@/api/types'
import { RESOURCE_META } from './resourceMeta'
import { NodeShell } from './shared/NodeShell'

type VolumeFlowData = VolumeNodeData & { label: string; dimmed?: boolean }

export function VolumeNode({ data, selected }: KubeNodeProps<VolumeFlowData>) {
  const meta = RESOURCE_META.Volume
  return (
    <NodeShell
      icon={<meta.icon size={13} strokeWidth={2.25} />}
      accentVar={meta.accent}
      kind="Volume"
      title={data.label}
      subtitle={data.volumeType + (data.sourceName ? ` · ${data.sourceName}` : '')}
      selected={selected}
      dimmed={data.dimmed}
      hasSource={false}
      width={200}
    />
  )
}
