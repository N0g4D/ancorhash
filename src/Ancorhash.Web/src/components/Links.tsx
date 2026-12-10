import type { ReactNode } from 'react'
import { useNavigate } from '../navigation.ts'
import { isPlainClick } from '../pages/route.ts'
import { LINK } from './styles.ts'

interface LinkProps {
  className?: string
  children: ReactNode
}

/**
 * A link to a page of the site. A plain click moves there through the History
 * API; any other click is the browser's, which has a real address to open.
 */
export function PageLink({
  to,
  current,
  onNavigate,
  className = LINK,
  children,
}: LinkProps & {
  to: string
  /** Whether the link leads to the page that is open. */
  current?: boolean
  /** What to do before moving, on a plain click. */
  onNavigate?: () => void
}) {
  const navigate = useNavigate()
  return (
    <a
      href={to}
      className={className}
      aria-current={current ? 'page' : undefined}
      onClick={(event) => {
        if (!isPlainClick(event)) return
        event.preventDefault()
        onNavigate?.()
        navigate(to)
      }}
    >
      {children}
    </a>
  )
}

/**
 * A link that leaves the site. It opens in a new tab, and says so: what the
 * visitor has on the page, a receipt not yet saved for one, stays where it is.
 */
export function ExternalLink({ href, className = LINK, children }: LinkProps & { href: string }) {
  return (
    <a href={href} className={className} target="_blank" rel="noopener noreferrer">
      {children}
      <span className="sr-only"> (opens in a new tab)</span>
    </a>
  )
}
