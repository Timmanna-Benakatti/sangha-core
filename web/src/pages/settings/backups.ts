import { useQuery } from '@tanstack/react-query'
import { api } from '../../api/client'
import { useSession } from '../../auth/session'

export interface BackupRun {
  id: number; databaseName: string; sanghaCode: string | null; kind: 'NIGHTLY' | 'MANUAL' | 'CATCH_UP'; status: 'RUNNING' | 'OK' | 'FAILED'
  startedAt: string; finishedAt: string | null; fileName: string | null; sizeBytes: number | null; sha256: string | null
  encrypted: boolean; requestedBy: string | null; error: string | null; prunedAt: string | null
}
export interface BackupStatus {
  enabled: boolean; encrypted: boolean; schedule: string; keepDays: number; keepWeeks: number; keepMonths: number
  lastOkAt: string | null; stale: boolean; lastFailed: BackupRun | null; runs: BackupRun[]
}

/** Backup state for administrators; nothing is asked for anyone else. */
export function useBackupStatus() {
  const { branch } = useSession()
  return useQuery({
    queryKey: ['backups'], queryFn: () => api<BackupStatus>('/backups'),
    enabled: branch?.role === 'ADMIN', staleTime: 5 * 60_000,
  })
}
