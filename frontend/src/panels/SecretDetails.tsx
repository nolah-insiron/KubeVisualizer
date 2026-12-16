import { useState } from 'react'
import { Eye, EyeOff, Loader2 } from 'lucide-react'
import type { SecretNodeData } from '@/api/types'
import { HttpError, revealSecret, type RevealedSecret } from '@/api/client'
import { useFeatureStore } from '@/api/featureStore'
import { Section, Row, KeyValueList } from './shared'
import { Button } from '@/components/ui/button'

function revealErrorMessage(status: number | null): string {
  switch (status) {
    case 404:
      return 'Failed to reveal secret. It may have been deleted.'
    case 403:
      return "The backend's ServiceAccount is not allowed to read this Secret."
    case 502:
      return 'Could not read the Secret from the Kubernetes API. Try again.'
    default:
      return 'Failed to reveal secret.'
  }
}

export function SecretDetails({ data }: { data: unknown }) {
  const d = data as SecretNodeData & { label: string }
  const [values, setValues] = useState<RevealedSecret | null>(null)
  const [revealed, setRevealed] = useState<Set<string>>(new Set())
  const [loading, setLoading] = useState(false)
  const [error, setError] = useState<string | null>(null)
  // Off until the backend says otherwise (Features:SecretReveal, off by default).
  const features = useFeatureStore((s) => s.features)
  const loadFeatures = useFeatureStore((s) => s.load)
  const canReveal = features?.secretReveal === true

  async function toggleReveal(key: string) {
    if (revealed.has(key)) {
      setRevealed((prev) => {
        const next = new Set(prev)
        next.delete(key)
        return next
      })
      return
    }

    if (!values) {
      setLoading(true)
      setError(null)
      try {
        setValues(await revealSecret(d.namespace, d.label))
      } catch (e) {
        // 404 is either a deleted Secret or reveal turned off since the flags were
        // loaded (backend restarted with a new setting): reload them to tell which.
        const status = e instanceof HttpError ? e.status : null
        const disabled = status === 404 && (await loadFeatures())?.secretReveal === false
        setError(disabled ? null : revealErrorMessage(status))
        setLoading(false)
        return
      }
      setLoading(false)
    }

    setRevealed((prev) => new Set(prev).add(key))
  }

  return (
    <>
      <Section title="Overview">
        <Row label="Type" value={d.type} />
      </Section>

      <Section title={canReveal ? `Keys (${d.keys.length}) · Values hidden by default` : `Keys (${d.keys.length})`}>
        <div className="space-y-1.5">
          {d.keys.map((key) => (
            <div key={key} className="flex items-center justify-between gap-2 rounded-md border border-border px-2 py-1.5">
              <div className="min-w-0 flex-1">
                <div className="font-mono text-xs text-foreground">{key}</div>
                {canReveal && revealed.has(key) && values && (
                  <div className="mt-0.5 flex min-w-0 items-center gap-1.5">
                    {values.binaryKeys.includes(key) && (
                      <span
                        className="shrink-0 rounded border border-border px-1 font-mono text-[10px] text-muted-foreground"
                        title="Not text: shown base64-encoded"
                      >
                        base64
                      </span>
                    )}
                    <div className="min-w-0 truncate break-all font-mono text-[11px] text-amber-400" title={values.keys[key]}>
                      {values.keys[key]}
                    </div>
                  </div>
                )}
              </div>
              {canReveal && (
                <button
                  onClick={() => toggleReveal(key)}
                  className="shrink-0 rounded p-1 text-muted-foreground hover:bg-accent hover:text-foreground"
                  title={revealed.has(key) ? 'Hide value' : 'Reveal value'}
                >
                  {loading && !values ? (
                    <Loader2 size={14} className="animate-spin" />
                  ) : revealed.has(key) ? (
                    <EyeOff size={14} />
                  ) : (
                    <Eye size={14} />
                  )}
                </button>
              )}
            </div>
          ))}
        </div>
        {features && !canReveal && (
          <div className="mt-2 text-xs text-muted-foreground">
            Showing values is turned off on this server (<code className="font-mono">Features:SecretReveal</code>).
          </div>
        )}
        {error && <div className="mt-2 text-xs text-destructive">{error}</div>}
        {canReveal && values && (
          <Button
            variant="ghost"
            size="sm"
            className="mt-2 h-7 text-xs text-muted-foreground"
            onClick={() => setRevealed(new Set())}
          >
            Hide all
          </Button>
        )}
      </Section>

      <Section title="Labels">
        <KeyValueList entries={d.labels} />
      </Section>
    </>
  )
}
