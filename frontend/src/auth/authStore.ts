import { create } from 'zustand'
import { useGraphStore } from '@/graph/graphStore'

// loading: first status check still running; unreachable: that check failed (backend down);
// unconfigured: the backend has no admin token, so nobody can log in.
export type AuthStatus = 'loading' | 'unreachable' | 'unconfigured' | 'anonymous' | 'authenticated'

export type LoginResult = 'ok' | 'invalid' | 'rate-limited' | 'error'

interface AuthState {
  status: AuthStatus
  refresh: () => Promise<void>
  login: (token: string) => Promise<LoginResult>
  logout: () => Promise<void>
}

export const useAuthStore = create<AuthState>((set, get) => {
  function setStatus(status: AuthStatus) {
    // Leaving the authenticated state: drop everything fetched with the old session.
    if (get().status === 'authenticated' && status !== 'authenticated') useGraphStore.getState().reset()
    set({ status })
  }

  return {
    status: 'loading',

    refresh: async () => {
      try {
        const res = await fetch('/api/auth/status')
        if (!res.ok) throw new Error(String(res.status))
        const body = (await res.json()) as { configured: boolean; authenticated: boolean }
        setStatus(!body.configured ? 'unconfigured' : body.authenticated ? 'authenticated' : 'anonymous')
      } catch {
        // Backend unreachable. An established session stays on screen (the live
        // indicator already shows "Offline"); only the very first check has nothing to show.
        if (get().status === 'loading') set({ status: 'unreachable' })
      }
    },

    login: async (token) => {
      try {
        const res = await fetch('/api/auth/login', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ token }),
        })
        if (res.ok) {
          setStatus('authenticated')
          return 'ok'
        }
        if (res.status === 429) return 'rate-limited'
        if (res.status === 401) {
          // Also covers a token that was removed from the backend in the meantime.
          await get().refresh()
          return 'invalid'
        }
        return 'error'
      } catch {
        return 'error'
      }
    },

    logout: async () => {
      try {
        await fetch('/api/auth/logout', { method: 'POST' })
      } finally {
        await get().refresh()
      }
    },
  }
})
