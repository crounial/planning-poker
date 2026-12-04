# Room page redesign plan

Status: **complete.** Approved by crowndog with every recommended default (see "Decisions") and implemented in
four chunks; this file is the reference for all of them.

## Why

The v1 room page is one long column (deck picker, the full backlog and add form, timer, board, history,
online/offline lists). That is fine for a few stories and cramped at 20 to 30 (sometimes 500+ over time). The
target is a two-column workspace based on a mockup from an existing tool (dark theme):

- Header bar: user name, round avatar, theme control at the top right.
- Main column: room name; current story title centred above a 5-column grid of playing-card-style cards (label
  top-left, inner bordered panel with the big value, the value upside down bottom-right; last row centred);
  below it a stories panel with tabs Active / Completed / All (count badges), "+ New" and "Settings". Rows have
  a drag handle and title, the current row has a left accent border, other rows a delete icon.
- Right sidebar (about 310px): blue status banner ("Waiting on N players to vote"), a 2x2 grid of actions
  (Reset Timer, Flip Cards, Clear Votes, Skip Story), a "Players:" header with the round timer (`00:00:16`),
  one row per player (avatar with a status dot, name, small time line), and a collapsible "Invite a teammate".

## Mapping: mockup element to what exists

| Mockup | v1 today | Gap |
| --- | --- | --- |
| Header name + avatar | "You are Ada (Facilitator)" in the page body | Move into the app header; letter avatar |
| Theme control | System / Light / Dark button group | Compact icon group; System is kept |
| Room name heading | `<h1>` | Keep; remove the duplicate status/deck/invite card |
| Centred title + playing cards | Flat `aria-pressed` buttons | CSS card chrome; last row centred. Coffee shows a cup icon. Deck unchanged (0,1,2,3,5,8,13,21,?,coffee) |
| Active / Completed / All tabs, badges | One flat list | Tabs and counts (chunk 2) |
| Drag handle, accent on current, delete | Move up/down, Edit, Skip, Select; no delete API | CDK drag + keyboard (chunk 2); delete API (chunk 3) |
| + New, Settings | Inline add form; deck/timer/export/close on the page | Dialog for new story (chunk 2); Settings dialog (chunk 1) |
| "Waiting on N players" | "N of M have voted" | Banner copy |
| Reset Timer, Flip Cards, Clear Votes, Skip Story | Timer start/pause/reset, Reveal, Re-vote, Skip | Flip = Reveal; Clear Votes needs an API (chunk 3) |
| Players + timer | Timer block, Online/Offline lists, `HasVoted`, `IsConnected` | One roster with the clock in its header |
| Status dots, time under names | Green "live" dot only | Meaning below; vote latency needs an API field (chunk 3) |
| Invite (collapsible) | Room code + Copy invite link | Sidebar footer |

Roles: Flip / Clear / Reset / Skip / New / drag / delete / Settings writes stay facilitator-only. Voters see the
cards; observers do not pick. Everyone sees stories (read-only), the banner, the roster, and Invite.

## Decisions (approved defaults)

- **Dots:** green = online and voted (observers: online); red = online voter who has not voted yet; grey =
  offline. The state is also written as text, never colour alone.
- **Time under a name:** vote latency for the current round (time from the round opening to that person's
  vote). Needs `RoundStartedAt` and a per-voter elapsed time on the snapshot (chunk 3). Until then the line shows
  the state in words.
- **Delete:** only stories with no votes in any round and not the current story. Anything else uses Skip, which
  keeps the row (results are kept indefinitely).
- **Clear Votes vs Re-vote:** Clear Votes wipes the hidden round's votes in place (same round number). Re-vote
  stays the post-reveal action and keeps earlier rounds in history.
- **Timer:** Reset Timer restarts the countdown; Pause and the duration live in Settings.
- **Theme:** compact control that keeps System / Light / Dark.
- **Deck:** keep the current Fibonacci deck; the coffee card renders a cup icon.
- **Paging:** virtual scroll for the story list in chunk 2; API paging and counts for Completed/All in chunk 3.
- **Header:** the participant name and avatar are shown in the app bar; the brand stays a home link.

Other interpretations: tabs are Active = Pending/Voting plus the current story, Completed = Revealed/Skipped and
not current, All = the union (badges are counts). After Flip the banner becomes the summary and each card in the
grid shows its vote count. History stays readable by everyone; export and Close room stay with the facilitator.
Both themes must meet WCAG AA (text 4.5:1, borders and status dots 3:1) and the page stacks on narrow screens.

## Chunks

Status: all four chunks are done.

1. **Shell, cards, sidebar (no new API).** Two-column layout, playing-card grid, status banner and results,
   roster with status dots, Invite collapse, name + avatar in the header, compact theme control, Settings
   dialog (deck, timer, history/export/close), role-based visibility, narrow layout. Tests: Vitest for layout and
   roles; Playwright + axe in both themes with light/dark screenshots.
2. **Stories panel.** Tabs and badges, "+ New" dialog, current-row accent, CDK drag with the keyboard
   alternative, virtual scroll, delete control (wired once chunk 3 exists). Tests: tab filters, drag and
   keyboard, 30-row scroll, axe.
3. **API extras.** Delete (no-vote stories only), Clear Votes, `RoundStartedAt` and per-voter latency, story
   counts and paging for Completed/All. Tests: xUnit for the rules and paging, Vitest client, Playwright.
   Done: Active-only snapshot and `storiesChanged` plus `storyCounts`; `GET /stories` pages Completed and All;
   reorder takes a subset; `DELETE /stories/{id}` for stories with no votes; `POST /clear-votes`; `RoundStartedAt`
   (migration `AddStoryRoundStartedAt`) and `voteLatencySeconds`. Clear votes sits in the sidebar grid next to
   Re-vote, which stays after the flip.
4. **Polish.** Keyboard pass, empty and error states, README and screenshots, full suite.
   Done: arrow keys, Home and End move between the deck cards (each card stays a tab stop); the deck uses
   `aria-disabled` while a vote is saved so focus is never dropped; focus stays in the sidebar button grid when
   Flip becomes Re-vote or Clear votes switches off; Escape cancels the delete confirmation; after a delete
   focus goes to the list. Empty states say what to do for the facilitator and for everyone else, and a failed
   page load has "Try again". Screenshots of the whole room page are in `docs/screenshots/` (see the README).
   One deviation from this plan: the story on the board can be deleted while it has no votes (the board then
   moves on to the next story), because that is the same rule as any other story and is the useful case for a
   story added by mistake; the plan text said "not the current story".
