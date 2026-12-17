import type { ReactNode } from 'react'
import { CLOUDFLARE_PRIVACY, GITHUB, LICENSE } from '../links.ts'
import { DEMO, HOME, VERIFY } from '../pages/route.ts'
import type { Page } from '../pages/route.ts'
import { ExternalLink, PageLink } from './Links.tsx'
import { Mark } from './Mark.tsx'
import { NAV_LINK } from './styles.ts'

/** What every page has around it: the header, and the footer with the privacy note. */
export function Layout({ page, children }: { page: Page; children: ReactNode }) {
  return (
    <div className="flex min-h-screen flex-col bg-white text-neutral-950 antialiased">
      <header className="border-b border-neutral-300">
        <div className="mx-auto flex w-full max-w-3xl flex-wrap items-baseline justify-between gap-x-8 gap-y-2 px-5 py-4">
          <PageLink to={HOME} className="text-lg font-bold tracking-tight">
            <Mark className="mr-2 inline-block size-5 align-[-0.2em]" />
            Ancorhash
          </PageLink>
          <nav aria-label="Site" className="flex gap-6 text-sm">
            <PageLink to={DEMO} className={NAV_LINK}>
              Demo
            </PageLink>
            <PageLink to={VERIFY} className={NAV_LINK} current={page === 'verify'}>
              Verify
            </PageLink>
            <ExternalLink href={GITHUB}>GitHub</ExternalLink>
          </nav>
        </div>
      </header>

      <main className="mx-auto w-full max-w-3xl flex-1 px-5 py-10 sm:py-14">{children}</main>

      <footer className="border-t border-neutral-300">
        <div className="mx-auto w-full max-w-3xl px-5 py-8 text-sm leading-relaxed text-neutral-700">
          <p className="flex flex-wrap gap-x-6 gap-y-1 text-neutral-950">
            <span>
              Open source, under the <ExternalLink href={LICENSE}>Apache-2.0 licence</ExternalLink>
            </span>
            <ExternalLink href={GITHUB}>GitHub</ExternalLink>
          </p>
          <h2 className="mt-6 font-bold text-neutral-950">Privacy</h2>
          <p className="mt-2">
            This site sets no cookies of its own and has no analytics. It is served by Vercel, and its home page asks
            the Ancorhash API on Azure which networks the demo uses: both see your IP address, as any server does. The
            demo sends the SHA-256 of your file to the API, which logs your IP address to limit abuse. Cloudflare
            Turnstile checks that the request comes from a person, under{' '}
            <ExternalLink href={CLOUDFLARE_PRIVACY}>Cloudflare's privacy policy</ExternalLink>, and is loaded only when
            you choose a file. The Verify page talks only to the blockchain node shown on it. While it waits for a
            record, the demo reads the chain through the public node. A node sees your IP address and the record you
            ask for. Records on a public chain are permanent: a fingerprint cannot be turned back into the file, but
            anyone who has the same file can find its record.
          </p>
        </div>
      </footer>
    </div>
  )
}
