import type { DragEvent } from 'react'
import type { SessionType } from '../../api/types'

/**
 * The picture that follows the pointer while a card or a session is dragged: a small pill with the course code, the
 * type and the length, styled like the cards. The browser's own copy of a whole card is far too large and never lines up
 * with the period under the pointer, so it is replaced; the grid draws its own preview snapped to the target periods.
 * The pill is built from text nodes only, attached off-screen for the instant the browser takes its picture, then removed.
 */
export function setDragGhost(e: DragEvent, ghost: { code: string; type: SessionType; detail: string }) {
  if (typeof document === 'undefined') return
  const el = document.createElement('div')
  el.className = 'tt-ghost'
  el.style.setProperty('--type', `var(--${ghost.type.toLowerCase()})`)
  const code = document.createElement('strong')
  code.textContent = ghost.code
  const type = document.createElement('span')
  type.className = 'tt-ghost-type'
  type.textContent = ghost.type
  const detail = document.createElement('span')
  detail.className = 'tt-ghost-detail'
  detail.textContent = ghost.detail
  el.append(code, type, detail)
  document.body.appendChild(el)
  e.dataTransfer.setDragImage(el, 16, 16)
  window.setTimeout(() => el.remove(), 0)
}
