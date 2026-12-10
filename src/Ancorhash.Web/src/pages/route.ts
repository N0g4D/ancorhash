/**
 * The pages of the site. There is no router: the path of the address says
 * which page it is, and a link between two pages moves through the History
 * API.
 */

export type Page = 'home' | 'verify' | 'not-found'

export const HOME = '/'
export const VERIFY = '/verify'
/** The demo, on the home page. */
export const DEMO = '/#demo'

/** The page at a path. Any path but the two of the site has none. */
export function pageOf(pathname: string): Page {
  if (pathname === HOME) return 'home'
  // With a slash at the end it is the same address for the server, which rewrites both.
  if (pathname === VERIFY || pathname === `${VERIFY}/`) return 'verify'
  return 'not-found'
}

/** The title of the document while a page is open. */
export function titleOf(page: Page): string {
  switch (page) {
    case 'home':
      return 'Ancorhash: proof of what an automated process produced, and when'
    case 'verify':
      return 'Verify a receipt · Ancorhash'
    case 'not-found':
      return 'Page not found · Ancorhash'
  }
}

/** What a click on a link tells of how it was made. */
export interface Click {
  button: number
  metaKey: boolean
  ctrlKey: boolean
  shiftKey: boolean
  altKey: boolean
}

/**
 * Whether a click on a link between two pages is for the page to handle: the
 * main button, with no key held. Any other click asks the browser for a new
 * tab, a new window or a download, and is left to it.
 */
export function isPlainClick(click: Click): boolean {
  return click.button === 0 && !click.metaKey && !click.ctrlKey && !click.shiftKey && !click.altKey
}
