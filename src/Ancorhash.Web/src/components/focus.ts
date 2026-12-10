import { useEffect, useRef } from 'react'
import type { RefObject } from 'react'

/**
 * Keeps the keyboard on the page when an outcome arrives. The button that
 * led to it is often gone by then, and the focus with it: the next Tab would
 * start again from the top of the page. When that happens, the focus goes to
 * the outcome. It is not taken from anything else the visitor moved to.
 *
 * @param target what holds the outcome: it needs a tabIndex of -1
 * @param outcome what changes when an outcome arrives
 */
export function useFocusOnOutcome(target: RefObject<HTMLElement | null>, outcome: unknown): void {
  const previous = useRef(outcome)
  useEffect(() => {
    if (Object.is(previous.current, outcome)) return
    previous.current = outcome
    const active = document.activeElement
    if (active === null || active === document.body) {
      target.current?.focus({ preventScroll: true })
    }
  }, [target, outcome])
}
