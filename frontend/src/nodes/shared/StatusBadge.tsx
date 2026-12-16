import { cn } from '@/lib/utils'

type Tone = 'good' | 'warn' | 'bad' | 'neutral'

function toneFor(status: string): Tone {
  const s = status.toLowerCase()
  if (['running', 'ready', 'active', 'bound', 'available', 'true', 'complete', 'succeeded', 'scheduled', 'programmed'].includes(s)) return 'good'
  if (['pending', 'containercreating', 'progressing', 'terminating', 'suspended', 'released'].includes(s)) return 'warn'
  if (['failed', 'crashloopbackoff', 'error', 'unknown', 'false', 'evicted', 'not programmed'].includes(s)) return 'bad'
  return 'neutral'
}

const DOT_CLASS: Record<Tone, string> = {
  good: 'bg-emerald-400 shadow-[0_0_6px_theme(colors.emerald.400)]',
  warn: 'bg-amber-400 shadow-[0_0_6px_theme(colors.amber.400)]',
  bad: 'bg-red-400 shadow-[0_0_6px_theme(colors.red.400)]',
  neutral: 'bg-muted-foreground',
}

export function StatusDot({ status }: { status: string }) {
  const tone = toneFor(status)
  return <span className={cn('inline-block h-1.5 w-1.5 shrink-0 rounded-full', DOT_CLASS[tone])} />
}

export function StatusBadge({ status }: { status: string }) {
  return (
    <span className="inline-flex items-center gap-1.5 text-xs font-medium text-muted-foreground">
      <StatusDot status={status} />
      {status}
    </span>
  )
}
