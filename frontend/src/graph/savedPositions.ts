/**
 * Positions of the nodes the user has dragged, kept in localStorage so a reload does
 * not undo the arrangement. Keyed by node id, which is stable across graph rebuilds.
 *
 * Every access is guarded: storage can be unavailable (private mode, blocked by
 * policy), full, or hold something another version wrote. None of that may break the
 * graph - the worst case is that positions are not remembered.
 */
export type SavedPosition = { x: number; y: number }

const STORAGE_KEY = 'kubevis.nodePositions'

export function loadSavedPositions(): Map<string, SavedPosition> {
  const positions = new Map<string, SavedPosition>()
  try {
    const raw = localStorage.getItem(STORAGE_KEY)
    if (!raw) return positions
    const parsed: unknown = JSON.parse(raw)
    if (typeof parsed !== 'object' || parsed === null || Array.isArray(parsed)) return positions
    for (const [id, value] of Object.entries(parsed)) {
      const { x, y } = (value ?? {}) as Partial<SavedPosition>
      if (Number.isFinite(x) && Number.isFinite(y)) positions.set(id, { x: x as number, y: y as number })
    }
  } catch {
    // unreadable or unavailable: start from the auto-layout
  }
  return positions
}

export function storeSavedPositions(positions: Map<string, SavedPosition>): void {
  try {
    if (positions.size === 0) localStorage.removeItem(STORAGE_KEY)
    else localStorage.setItem(STORAGE_KEY, JSON.stringify(Object.fromEntries(positions)))
  } catch {
    // quota exceeded or unavailable: the positions still hold until the page is closed
  }
}
