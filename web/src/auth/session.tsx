import { useQueryClient } from '@tanstack/react-query'
import { createContext, useCallback, useContext, useMemo, useState, type ReactNode } from 'react'
import { configureApi } from '../api/client'
import type { BranchAccess, LoginResponse } from '../api/types'
import { setLanguage } from '../i18n'

// The token lives in sessionStorage: closing the browser tab on a shared counter PC signs the user out.
const KEY = 'sangha.session'
const BRANCH_KEY = 'sangha.branch'

interface SessionValue {
  auth: LoginResponse | null
  branch: BranchAccess | null
  signIn: (res: LoginResponse) => void
  signOut: (reason?: 'USER' | 'IDLE') => void
  passwordChanged: () => void
  selectBranch: (id: number) => void
  can: (permission: string) => boolean
}

const SessionContext = createContext<SessionValue | null>(null)

function load(): LoginResponse | null {
  try {
    const raw = sessionStorage.getItem(KEY)
    if (!raw) return null
    const res = JSON.parse(raw) as LoginResponse
    return new Date(res.expiresAt) > new Date() ? res : null
  } catch {
    return null
  }
}

export function SessionProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient()
  const [auth, setAuth] = useState<LoginResponse | null>(load)
  const [branchId, setBranchId] = useState<number>(() => Number(sessionStorage.getItem(BRANCH_KEY)) || 0)

  const branch = useMemo(
    () => auth?.branches.find(b => b.id === branchId) ?? auth?.branches[0] ?? null,
    [auth, branchId],
  )

  const token = auth?.token
  const signOut = useCallback((reason?: 'USER' | 'IDLE') => {
    // Record the sign-out (and whether the idle timer did it) while the token still works; never wait for it
    if (reason && token)
      void fetch('/api/auth/logout', { method: 'POST', keepalive: true, headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` }, body: JSON.stringify({ reason }) }).catch(() => {})
    sessionStorage.removeItem(KEY)
    sessionStorage.removeItem(BRANCH_KEY)
    configureApi('', 0, () => {})
    queryClient.clear()
    setAuth(null)
  }, [queryClient, token])

  // Keep the API client pointed at the current token and branch
  configureApi(auth?.token ?? '', branch?.id ?? 0, signOut)

  const value = useMemo<SessionValue>(() => ({
    auth,
    branch,
    signIn: res => {
      sessionStorage.setItem(KEY, JSON.stringify(res))
      setLanguage(res.user.preferredLang)
      setAuth(res)
      setBranchId(res.branches[0]?.id ?? 0)
    },
    signOut,
    passwordChanged: () => {
      setAuth(prev => {
        if (!prev) return prev
        const next = { ...prev, user: { ...prev.user, mustChangePassword: false } }
        sessionStorage.setItem(KEY, JSON.stringify(next))
        return next
      })
    },
    selectBranch: id => {
      sessionStorage.setItem(BRANCH_KEY, String(id))
      setBranchId(id)
      queryClient.clear()
    },
    can: permission => {
      const perms = branch?.permissions ?? []
      if (perms.includes('*') || perms.includes(permission)) return true
      const area = permission.split('.')[0]
      return perms.includes(`${area}.*`)
    },
  }), [auth, branch, signOut, queryClient])

  return <SessionContext.Provider value={value}>{children}</SessionContext.Provider>
}

export function useSession() {
  const ctx = useContext(SessionContext)
  if (!ctx) throw new Error('useSession outside SessionProvider')
  return ctx
}
