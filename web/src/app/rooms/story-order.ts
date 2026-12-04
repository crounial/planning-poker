import { StoryInfo } from './models';

export type StoryTab = 'active' | 'completed' | 'all';

export const STORY_TABS: readonly { id: StoryTab; label: string }[] = [
  { id: 'active', label: 'Active' },
  { id: 'completed', label: 'Completed' },
  { id: 'all', label: 'All' },
];

/**
 * Active is what is still to do (Pending or Voting) plus the story on the board; Completed is what is
 * finished (Revealed or Skipped) and not on the board; All is both, in the room's order.
 */
export function inTab(story: StoryInfo, tab: StoryTab, currentStoryId: string | null): boolean {
  if (tab === 'all') {
    return true;
  }
  const active =
    story.id === currentStoryId || story.status === 'Pending' || story.status === 'Voting';
  return tab === 'active' ? active : !active;
}

export function storiesIn(
  stories: readonly StoryInfo[],
  tab: StoryTab,
  currentStoryId: string | null,
): StoryInfo[] {
  return stories.filter((story) => inTab(story, tab, currentStoryId));
}

export function tabCounts(
  stories: readonly StoryInfo[],
  currentStoryId: string | null,
): Record<StoryTab, number> {
  const active = storiesIn(stories, 'active', currentStoryId).length;
  return { active, completed: stories.length - active, all: stories.length };
}

/**
 * The full order after moving the story at `from` in the visible list to `to` in that list. The server needs
 * every story id, so the moved story is placed just before (moving up) or after (moving down) the story it
 * lands on, and the stories hidden by the tab keep their places relative to each other. Null when nothing
 * changes.
 */
export function moveWithin(
  allIds: readonly string[],
  visibleIds: readonly string[],
  from: number,
  to: number,
): string[] | null {
  if (from === to || from < 0 || to < 0 || from >= visibleIds.length || to >= visibleIds.length) {
    return null;
  }
  const moving = visibleIds[from]!;
  const anchor = visibleIds[to]!;
  const rest = allIds.filter((id) => id !== moving);
  const at = rest.indexOf(anchor);
  if (at < 0) {
    return null;
  }
  rest.splice(from < to ? at + 1 : at, 0, moving);
  return rest;
}
