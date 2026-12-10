/**
 * The few styles the pages share. One theme, light: black on white, and
 * nothing that is told by colour alone.
 */

const BUTTON =
  'inline-flex items-center justify-center gap-2 rounded-md border border-neutral-950 px-4 py-2.5 ' +
  'text-center text-sm font-semibold no-underline'

/** The one action of a step. With aria-disabled it stays where the keyboard can find it, and does nothing. */
export const PRIMARY =
  `${BUTTON} bg-neutral-950 text-white hover:bg-neutral-700 ` +
  'aria-disabled:cursor-not-allowed aria-disabled:border-neutral-500 aria-disabled:bg-neutral-500'

export const SECONDARY =
  `${BUTTON} bg-white text-neutral-950 hover:bg-neutral-100 ` +
  'aria-disabled:cursor-not-allowed aria-disabled:border-neutral-500 aria-disabled:text-neutral-500'

export const LINK = 'font-medium underline decoration-1 underline-offset-2 hover:decoration-2'

/** A link of the header: the one to the page that is open is the heavier one. */
export const NAV_LINK = `${LINK} aria-[current=page]:font-bold aria-[current=page]:decoration-2`

/** A button that reads as a link: it does something on the page, and goes nowhere. */
export const LINK_BUTTON = `${LINK} cursor-pointer text-left`

/**
 * A hash or an address: monospace, and broken where the line ends when it is
 * longer than the line, so that it never widens the page. The words next to
 * it stay whole.
 */
export const MONO = 'font-mono text-[0.8125rem] leading-relaxed wrap-anywhere'

export const SECTION = 'mt-12 border-t border-neutral-300 pt-10'
export const HEADING = 'text-xl font-bold tracking-tight'

/** A sentence that stands in place of something, or says what went wrong. */
export const NOTE = 'border-l-4 border-neutral-950 py-1 pl-4'
