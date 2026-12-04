import { AUTHOR_SITE, BY_HAND, GITHUB, LINKEDIN, SCRIPT } from '../links.ts'
import type { DemoPage } from '../pages/demo.ts'
import { DEMO, VERIFY } from '../pages/route.ts'
import type { VerifyPage } from '../pages/verify.ts'
import { Demo } from './Demo.tsx'
import { ExternalLink, PageLink } from './Links.tsx'
import { HEADING, PRIMARY, SECONDARY, SECTION } from './styles.ts'

/** The page `/`: what Ancorhash is, and the demo. The text is the one of the appendix of task 03. */
export function Home({ demo, verify }: { demo: DemoPage; verify: VerifyPage }) {
  return (
    <>
      <section aria-labelledby="opening">
        <p className="text-sm font-medium text-neutral-700">Open source · Apache-2.0 · Ethereum Sepolia testnet</p>
        <h1 id="opening" tabIndex={-1} className="mt-3 text-3xl leading-tight font-bold tracking-tight sm:text-4xl">
          Proof of what an automated process produced, and when.
        </h1>
        <p className="mt-5 text-lg leading-relaxed">
          Bots, RPA flows and AI agents produce documents, reports and decisions that someone may need to check months
          later. Ancorhash records a fingerprint of each output on a public blockchain when the output is produced.
          Anyone who holds the output can later prove that it existed at that time and has not changed since, without
          trusting Ancorhash, the operator of the bot or its logs.
        </p>
        <p className="mt-7 flex flex-col gap-3 sm:flex-row">
          <PageLink to={DEMO} className={PRIMARY}>
            Try the demo
          </PageLink>
          <PageLink to={VERIFY} className={SECONDARY}>
            Verify a receipt
          </PageLink>
          <ExternalLink href={GITHUB} className={SECONDARY}>
            View on GitHub
          </ExternalLink>
        </p>
      </section>

      <section aria-labelledby="how-it-works" className={SECTION}>
        <h2 id="how-it-works" className={HEADING}>
          How it works
        </h2>
        <ol className="mt-5 list-decimal space-y-4 pl-5 leading-relaxed marker:font-bold">
          <li>
            <strong>The bot hashes its output where it runs.</strong> SHA-256, in a script, in the browser or in a
            Power Automate Desktop flow. The file never leaves the company: only its fingerprint does.
          </li>
          <li>
            <strong>Ancorhash records the run on a public chain.</strong> One record for the whole run, whatever its
            size, on a contract with no owner and no way to change it. The bot gets a receipt for each output.
          </li>
          <li>
            <strong>Anyone checks it later, without asking Ancorhash.</strong> With the output and its receipt:
            SHA-256, and one read from the chain. <PageLink to={VERIFY}>On this site</PageLink>, with{' '}
            <ExternalLink href={SCRIPT}>a short script</ExternalLink>, or <ExternalLink href={BY_HAND}>by hand</ExternalLink>.
          </li>
        </ol>
      </section>

      <section aria-labelledby="demo" className={SECTION}>
        {/* Where /#demo leads: the heading takes the focus, and stays clear of the top edge. */}
        <h2 id="demo" tabIndex={-1} className={`${HEADING} scroll-mt-10`}>
          Try it
        </h2>
        <p className="mt-4 leading-relaxed">
          Choose any file. Its SHA-256 is computed in your browser: the file is not uploaded, and neither is its name.
          The fingerprint is recorded on Ethereum Sepolia, a test network, and you get a receipt that you can verify.
        </p>
        <Demo demo={demo} verify={verify} />
      </section>

      <section aria-labelledby="what-it-proves" className={SECTION}>
        <h2 id="what-it-proves" className={HEADING}>
          What a record proves, and what it does not
        </h2>
        <ul className="mt-5 list-disc space-y-3 pl-5 leading-relaxed">
          <li>
            It proves that this exact file existed no later than the time of the record, and that the record has not
            changed since.
          </li>
          <li>
            It does not prove that the content is correct, or who is behind the address that recorded it. An
            organisation makes its address meaningful by publishing it.
          </li>
          <li>
            The time of a block is solid evidence of "no later than". It is not a qualified timestamp in the eIDAS
            sense.
          </li>
        </ul>
      </section>

      <section aria-labelledby="microsoft-stack" className={SECTION}>
        <h2 id="microsoft-stack" className={HEADING}>
          Built for the Microsoft stack
        </h2>
        <p className="mt-4 leading-relaxed">
          Ancorhash is meant to run in the Azure tenant of the organisation that runs the bots: the API on Azure
          Functions, the signing keys in Azure Key Vault, which they never leave, and Power Automate as the first
          client. The people who run the bots need no wallet and no cryptocurrency.
        </p>
      </section>

      <section aria-labelledby="state" className={SECTION}>
        <h2 id="state" className={HEADING}>
          State of the project
        </h2>
        <p className="mt-4 leading-relaxed">
          Early. The registry runs on a test network and the code has not been audited. Do not rely on it yet for
          anything that matters.
        </p>
      </section>

      <section aria-labelledby="author" className={SECTION}>
        <h2 id="author" className={HEADING}>
          The author
        </h2>
        <p className="mt-4 leading-relaxed">
          Built by Alessio Malerba, Power Platform solution architect and Solidity developer. I am looking for a first
          pilot: if you run bots or agents whose outputs someone else has to trust, write to me.
        </p>
        <p className="mt-3 flex flex-wrap gap-x-6 gap-y-1">
          <ExternalLink href={LINKEDIN}>LinkedIn</ExternalLink>
          <ExternalLink href={AUTHOR_SITE}>alessiomalerba.it</ExternalLink>
        </p>
      </section>
    </>
  )
}
