import { describe, expect, it } from 'vitest'
import { createStore } from './store.ts'

describe('a store', () => {
  it('holds the state it was given', () => {
    const store = createStore({ step: 'choose' })

    expect(store.getState()).toEqual({ step: 'choose' })
  })

  it('tells whoever subscribed when the state changes, with the new state already in place', () => {
    const store = createStore(1)
    const seen: number[] = []
    store.subscribe(() => seen.push(store.getState()))

    store.set(2)
    store.set(3)

    expect(seen).toEqual([2, 3])
  })

  it('keeps the same state between two changes: React compares it by identity', () => {
    const store = createStore({ step: 'choose' })

    expect(store.getState()).toBe(store.getState())
  })

  it('stops telling whoever unsubscribed', () => {
    const store = createStore(1)
    const seen: number[] = []
    const unsubscribe = store.subscribe(() => seen.push(store.getState()))

    store.set(2)
    unsubscribe()
    store.set(3)

    expect(seen).toEqual([2])
  })
})
