/**
 * Marks whichever element is scrolling, for a moment, with a `data-scrolling` attribute, so the scrollbar style can make its
 * thumb a little stronger while you scroll (see styles.css). CSS cannot tell that an element is being scrolled, and scroll
 * events do not bubble, so this listens once on the document in the capture phase. The attribute is one React never touches, so
 * re-rendering a component does not wipe it, and it is removed again shortly after the last scroll event.
 */
const HOLD_MS = 900

export function markScrollingElements() {
  const timers = new WeakMap<Element, number>()

  document.addEventListener(
    'scroll',
    (event) => {
      const target = event.target
      // Scrolling the page itself reports the document as the target; its scrollbar belongs to <html>.
      const el = target instanceof Element ? target : target === document ? document.documentElement : null
      if (!el) return
      el.setAttribute('data-scrolling', '')
      const previous = timers.get(el)
      if (previous !== undefined) window.clearTimeout(previous)
      timers.set(el, window.setTimeout(() => el.removeAttribute('data-scrolling'), HOLD_MS))
    },
    { capture: true, passive: true },
  )
}
