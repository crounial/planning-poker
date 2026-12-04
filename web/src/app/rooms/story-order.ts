export type StoryTab = 'active' | 'completed' | 'all';

export const STORY_TABS: readonly { id: StoryTab; label: string }[] = [
  { id: 'active', label: 'Active' },
  { id: 'completed', label: 'Completed' },
  { id: 'all', label: 'All' },
];

/**
 * The ids after moving the one at `from` to `to`. The server takes any subset of the room's stories and reuses
 * the places those stories already hold, so only the stories the tab shows are sent and the hidden ones stay
 * where they are. Null when nothing changes or an index is out of range.
 */
export function moveIds(ids: readonly string[], from: number, to: number): string[] | null {
  if (from === to || from < 0 || to < 0 || from >= ids.length || to >= ids.length) {
    return null;
  }
  const next = [...ids];
  const [moving] = next.splice(from, 1);
  next.splice(to, 0, moving!);
  return next;
}
