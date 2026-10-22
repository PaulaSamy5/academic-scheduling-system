/**
 * When a dialog may go away without the person asking. Clicking outside a dialog never closes it: a slip of the mouse must not throw
 * away what was typed. Escape closes it only when nothing would be lost, and otherwise asks first. The Close button, Cancel and the
 * confirmation's own buttons are explicit choices and always work.
 */
export type EscapeAction =
  /** Nothing to lose: close. */
  | 'close'
  /** There is unsaved work: ask before discarding it. */
  | 'confirm'
  /** The question is already showing: Escape means "keep editing". */
  | 'keep'
  /** A save or upload is running: the dialog stays until it is done. */
  | 'ignore'

export function escapeAction({ busy, dirty, confirming }: { busy: boolean; dirty: boolean; confirming: boolean }): EscapeAction {
  if (busy) return 'ignore'
  if (confirming) return 'keep'
  return dirty ? 'confirm' : 'close'
}

/** The parts of a form control these rules look at (so they can be tested without a browser). */
export interface ControlLike {
  tagName: string
  type?: string
  role?: string | null
}

/**
 * Whether typing or choosing in this control counts as editing the form. A search box or a combobox is only used to find something,
 * so using one is not unsaved work; any other field is.
 */
export function countsAsEdit(el: ControlLike): boolean {
  const tag = el.tagName.toLowerCase()
  if (tag !== 'input' && tag !== 'textarea' && tag !== 'select') return false
  if (el.role === 'combobox' || el.role === 'searchbox') return false
  return el.type !== 'search'
}
