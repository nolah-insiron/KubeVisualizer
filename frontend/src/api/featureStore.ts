import { create } from 'zustand'
import { fetchFeatures, type Features } from './client'

interface FeatureState {
  /** null until the first successful load: treat every feature as off until then. */
  features: Features | null
  /** (Re)loads the flags; resolves to null when the backend could not be asked. */
  load: () => Promise<Features | null>
}

export const useFeatureStore = create<FeatureState>((set) => ({
  features: null,

  load: async () => {
    try {
      const features = await fetchFeatures()
      set({ features })
      return features
    } catch {
      return null
    }
  },
}))
