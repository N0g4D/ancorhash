import { describe, expect, it } from 'vitest'
import { isPlainClick, pageOf, titleOf } from './route.ts'

describe('pageOf', () => {
  it.each([
    ['/', 'home'],
    ['/verify', 'verify'],
    ['/verify/', 'verify'],
  ] as const)('opens the path %j as the page %j', (path, page) => {
    expect(pageOf(path)).toBe(page)
  })

  it.each(['/Verify', '/verify/receipt', '/verify.html', '/demo', '/index.html', '/favicon.ico', '//', ''])(
    'has no page at %j',
    (path) => {
      expect(pageOf(path)).toBe('not-found')
    },
  )
})

describe('titleOf', () => {
  it('names each page in the title of the document', () => {
    expect(titleOf('home')).toBe('Ancorhash: proof of what an automated process produced, and when')
    expect(titleOf('verify')).toBe('Verify a receipt · Ancorhash')
    expect(titleOf('not-found')).toBe('Page not found · Ancorhash')
  })
})

describe('isPlainClick', () => {
  const plain = { button: 0, metaKey: false, ctrlKey: false, shiftKey: false, altKey: false }

  it('is a click of the main button with no key held: the page moves through the History API', () => {
    expect(isPlainClick(plain)).toBe(true)
  })

  // A new tab, a new window, a download: those are for the browser.
  it.each([
    ['the middle button', { button: 1 }],
    ['the secondary button', { button: 2 }],
    ['the command key', { metaKey: true }],
    ['the control key', { ctrlKey: true }],
    ['the shift key', { shiftKey: true }],
    ['the alt key', { altKey: true }],
  ])('leaves a click with %s to the browser', (_, change) => {
    expect(isPlainClick({ ...plain, ...change })).toBe(false)
  })
})
