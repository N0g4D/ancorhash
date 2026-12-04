import { HOME, VERIFY } from '../pages/route.ts'
import { PageLink } from './Links.tsx'

/** Any address but the two of the site. */
export function NotFound() {
  return (
    <>
      <h1 tabIndex={-1} className="text-3xl font-bold tracking-tight">
        Page not found
      </h1>
      <p className="mt-5 leading-relaxed">There is no page at this address. The site has two:</p>
      <ul className="mt-3 list-disc space-y-2 pl-5">
        <li>
          <PageLink to={HOME}>What Ancorhash is, and the demo</PageLink>
        </li>
        <li>
          <PageLink to={VERIFY}>Verify a receipt</PageLink>
        </li>
      </ul>
    </>
  )
}
