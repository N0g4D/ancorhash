import { useCallback, useEffect, useRef, useState } from 'react'
import { Home } from './components/Home.tsx'
import { Layout } from './components/Layout.tsx'
import { NotFound } from './components/NotFound.tsx'
import { Verify } from './components/Verify.tsx'
import { Navigation } from './navigation.ts'
import type { DemoPage } from './pages/demo.ts'
import { pageOf, titleOf } from './pages/route.ts'
import type { VerifyPage } from './pages/verify.ts'

/** Where the visitor is on the site. Each move makes a new one, also a move to the same address. */
interface Place {
  path: string
  /** What follows `#` in the address: the id of a part of the page. */
  fragment: string
}

function placeNow(): Place {
  return { path: location.pathname, fragment: location.hash.slice(1) }
}

/**
 * The site: two pages and a "not found", with no router. The path says which
 * page it is, and the links move through the History API.
 *
 * The two pages keep what they hold outside React, in `demo` and `verify`,
 * so each is as it was when the visitor comes back to it.
 */
export default function App({ demo, verify }: { demo: DemoPage; verify: VerifyPage }) {
  const [place, setPlace] = useState(placeNow)
  // True after a move the site made itself, and at an address that names a
  // part of the page: then the visitor is taken to the right spot.
  const arriving = useRef(location.hash !== '')

  const navigate = useCallback((to: string) => {
    // A link to where the visitor already is adds nothing to go back through.
    if (to !== location.pathname + location.hash) {
      history.pushState(null, '', to)
    }
    arriving.current = true
    setPlace(placeNow())
  }, [])

  useEffect(() => {
    // Back and forward: the browser puts the page where it was.
    const follow = () => setPlace(placeNow())
    window.addEventListener('popstate', follow)
    return () => window.removeEventListener('popstate', follow)
  }, [])

  useEffect(() => {
    // A file dropped outside an area would open in place of the site, and
    // take with it whatever the visitor has on the page.
    const refuse = (event: DragEvent) => {
      if (event.defaultPrevented || event.dataTransfer === null) return
      if (!event.dataTransfer.types.includes('Files')) return
      event.preventDefault()
      event.dataTransfer.dropEffect = 'none'
    }
    window.addEventListener('dragover', refuse)
    window.addEventListener('drop', refuse)
    return () => {
      window.removeEventListener('dragover', refuse)
      window.removeEventListener('drop', refuse)
    }
  }, [])

  const page = pageOf(place.path)

  useEffect(() => {
    document.title = titleOf(page)
  }, [page])

  useEffect(() => {
    if (!arriving.current) return
    arriving.current = false
    // The keyboard and a screen reader go where the eyes go: to the part of
    // the page the address names, or to the heading of the new page.
    if (place.fragment === '') {
      window.scrollTo(0, 0)
      document.querySelector<HTMLElement>('main h1')?.focus({ preventScroll: true })
    } else {
      const part = document.getElementById(place.fragment)
      part?.scrollIntoView()
      part?.focus({ preventScroll: true })
    }
  }, [place])

  return (
    <Navigation value={navigate}>
      <Layout page={page}>
        {page === 'home' && <Home demo={demo} verify={verify} />}
        {page === 'verify' && <Verify page={verify} />}
        {page === 'not-found' && <NotFound />}
      </Layout>
    </Navigation>
  )
}
