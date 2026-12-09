import { createContext, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import { ApiClient } from './api/client'
import type { Me } from './api/types'

interface Session { api: ApiClient; me: Me | null; ready: boolean; signIn(t: string, u: string, p: string): Promise<void>; signOut(): Promise<void>; can(p: string): boolean }
const Ctx = createContext<Session | null>(null)
export const useSession = () => { const s = useContext(Ctx); if (!s) throw new Error('Falta SessionProvider'); return s }

export function SessionProvider({ children }: { children: ReactNode }) {
  const api = useMemo(() => new ApiClient(sessionStorage), [])
  const [me, setMe] = useState<Me | null>(null)
  const [ready, setReady] = useState(false)

  useEffect(() => {
    api.onSessionEnded = () => setMe(null)
    let off = false
    api.restore().then((ok) => (ok ? api.me() : null)).then((m) => { if (!off) setMe(m) }).catch(() => {}).finally(() => { if (!off) setReady(true) })
    return () => { off = true }
  }, [api])

  const value: Session = {
    api, me, ready,
    async signIn(t, u, p) { await api.login(t, u, p); setMe(await api.me()) },
    async signOut() { await api.logout(); setMe(null) },
    can: (p) => me?.permissions.includes(p) ?? false,
  }
  return <Ctx.Provider value={value}>{children}</Ctx.Provider>
}
