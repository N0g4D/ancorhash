/**
 * What a page holds, outside React: a state, and those who want to know when
 * it changes. The two pages keep theirs in a store each, created once, so
 * that a page is as it was when the visitor comes back to it.
 */
export interface Store<State> {
  /** The same object until the state changes: React compares it by identity. */
  getState(): State
  /** Returns the function that ends the subscription. */
  subscribe(listener: () => void): () => void
}

export function createStore<State>(initial: State): Store<State> & { set(state: State): void } {
  let state = initial
  const listeners = new Set<() => void>()
  return {
    getState: () => state,
    subscribe(listener) {
      listeners.add(listener)
      return () => {
        listeners.delete(listener)
      }
    },
    set(next) {
      state = next
      for (const listener of listeners) listener()
    },
  }
}
