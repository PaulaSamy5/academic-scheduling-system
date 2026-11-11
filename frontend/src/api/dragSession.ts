/**
 * One drag operation of a card or a session chip, so that cleanup runs exactly once however the drag ends.
 *
 * The timetable uses the browser's native drag and drop, where `dragend` is the one event that always closes a drag
 * (after a drop, a release outside any target, or Escape). Pointer events are not used: the browser takes over the
 * pointer when a native drag starts (`pointercancel`), so `pointerup` never arrives for it.
 *
 *  - `begin` marks the drag as running.
 *  - `ifLive` runs the deferred "drag started" work only if `dragend` has not already fired (a very short drag can end
 *    before a `setTimeout(…, 0)` runs, which used to leave the page stuck in its dragging state).
 *  - `end` closes the drag and says whether one was running, so `dragend` and a card that is removed mid-drag (no
 *    `dragend` is ever sent to a removed element) can both call it and only the first one cleans up.
 */
export interface DragSession {
  readonly live: boolean
  begin(): void
  ifLive(work: () => void): void
  end(): boolean
}

export function createDragSession(): DragSession {
  let live = false
  return {
    get live() { return live },
    begin() { live = true },
    ifLive(work) { if (live) work() },
    end() {
      const wasLive = live
      live = false
      return wasLive
    },
  }
}
