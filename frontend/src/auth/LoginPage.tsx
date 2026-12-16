import { useState, type FormEvent, type ReactNode } from 'react'
import { Loader2 } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { useAuthStore, type LoginResult } from './authStore'

const LOGIN_ERRORS: Record<Exclude<LoginResult, 'ok'>, string> = {
  invalid: 'Wrong token.',
  'rate-limited': 'Too many attempts. Wait a minute and try again.',
  error: 'Login failed: the server did not answer as expected.',
}

function Shell({ title, children }: { title: string; children: ReactNode }) {
  return (
    <div className="flex h-screen w-screen items-center justify-center bg-background p-4 text-foreground">
      <div className="w-full max-w-md rounded-xl border border-border bg-card p-6 shadow-lg">
        <div className="mb-4 flex items-center gap-1.5 text-sm font-semibold tracking-tight">
          <span className="text-primary">☸</span>
          KubeVisualizer
        </div>
        <h1 className="mb-3 text-lg font-semibold">{title}</h1>
        {children}
      </div>
    </div>
  )
}

function Code({ children }: { children: string }) {
  return (
    <pre className="mt-1 overflow-x-auto rounded-md border border-border bg-background px-2.5 py-2 font-mono text-[11px] leading-relaxed">
      {children}
    </pre>
  )
}

function LoginForm() {
  const login = useAuthStore((s) => s.login)
  const [token, setToken] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function submit(e: FormEvent) {
    e.preventDefault()
    setBusy(true)
    setError(null)
    const result = await login(token)
    if (result !== 'ok') {
      setError(LOGIN_ERRORS[result])
      setBusy(false)
    }
  }

  return (
    <Shell title="Sign in">
      <form onSubmit={submit} className="space-y-3">
        <label className="block space-y-1.5 text-sm">
          <span className="text-muted-foreground">Admin token</span>
          <Input
            type="password"
            autoComplete="current-password"
            autoFocus
            value={token}
            onChange={(e) => setToken(e.target.value)}
            aria-invalid={error ? true : undefined}
          />
        </label>
        {error && (
          <div role="alert" className="text-xs text-destructive">
            {error}
          </div>
        )}
        <Button type="submit" className="w-full" disabled={busy || token.trim() === ''}>
          {busy && <Loader2 size={14} className="animate-spin" />}
          Sign in
        </Button>
      </form>
    </Shell>
  )
}

function NotConfigured() {
  const refresh = useAuthStore((s) => s.refresh)
  return (
    <Shell title="No admin token is configured">
      <div className="space-y-3 text-sm text-muted-foreground">
        <p>
          Nobody can sign in until the backend is given an admin token of at least 20 characters through the{' '}
          <code className="font-mono text-foreground">Auth:Token</code> setting, then restarted.
        </p>
        <div>
          1. Generate a token and keep it in your password manager:
          <Code>openssl rand -base64 32</Code>
        </div>
        <div>
          2a. In a cluster, store it in a Secret and restart the Deployment:
          <Code>
            {`kubectl -n kube-visualizer create secret generic kube-visualizer-auth \\
  --from-literal=token='<token>'
kubectl -n kube-visualizer rollout restart deploy/kube-visualizer`}
          </Code>
        </div>
        <div>
          2b. For local development, in <code className="font-mono text-foreground">backend/</code>:
          <Code>{`dotnet user-secrets set Auth:Token '<token>'`}</Code>
        </div>
        <p>See the Authentication section of the README for details.</p>
        <Button variant="outline" size="sm" onClick={() => void refresh()}>
          Check again
        </Button>
      </div>
    </Shell>
  )
}

function Unreachable() {
  const refresh = useAuthStore((s) => s.refresh)
  return (
    <Shell title="Cannot reach the server">
      <div className="space-y-3 text-sm text-muted-foreground">
        <p>The backend did not answer. Check that it is running, then try again.</p>
        <Button variant="outline" size="sm" onClick={() => void refresh()}>
          Retry
        </Button>
      </div>
    </Shell>
  )
}

/** Everything shown instead of the graph while there is no admin session. */
export function LoginPage() {
  const status = useAuthStore((s) => s.status)
  if (status === 'unconfigured') return <NotConfigured />
  if (status === 'unreachable') return <Unreachable />
  if (status === 'anonymous') return <LoginForm />
  return <div className="h-screen w-screen bg-background" />
}
