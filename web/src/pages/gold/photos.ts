import { useQueries } from '@tanstack/react-query'
import { apiBlobUrl } from '../../api/client'
import type { GoldPhoto } from '../../api/types'

export const MAX_GOLD_PHOTOS = 8

/** Object URLs for a saved loan's photos (they need the sign-in token, so <img src> cannot fetch them directly). */
export function useGoldPhotoUrls(loanId: number, photos: GoldPhoto[]) {
  return useQueries({
    queries: photos.map(p => ({
      queryKey: ['gold-photo', loanId, p.seq],
      queryFn: () => apiBlobUrl(`/gold/${loanId}/photos/${p.seq}`),
      staleTime: Infinity,
    })),
  }).map(q => q.data)
}

