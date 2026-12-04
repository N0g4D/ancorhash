import { useRef, useSyncExternalStore } from 'react'
import type { ReactNode } from 'react'
import { DEPLOYMENTS, addressUrl } from '../lib/deployments.ts'
import { toHex } from '../lib/hex.ts'
import { isoTime } from '../lib/receipt.ts'
import { EXAMPLES, RECEIPTS, SCRIPT } from '../links.ts'
import type { Slot } from '../pages/files.ts'
import { fileSize, utcTime } from '../pages/format.ts'
import { fileIsAlone, verdictOf } from '../pages/verify.ts'
import type { CheckOutcome, Output, ReceiptFile, Search, Verdict, VerifyPage } from '../pages/verify.ts'
import { FileDrop } from './FileDrop.tsx'
import { useFocusOnOutcome } from './focus.ts'
import { ExternalLink } from './Links.tsx'
import { Spinner } from './Spinner.tsx'
import { HEADING, LINK, LINK_BUTTON, MONO, NOTE, SECONDARY, SECTION } from './styles.ts'

/** The four checks, as the page names them. */
const CHECKS = [
  'The file matches the digest of the receipt',
  'The proof leads to the root of the receipt',
  "The registry is AncorhashRegistry on the receipt's chain",
  "That registry holds a record of the root under the receipt's anchorer, at the receipt's time",
]

/** How a check went, in a word: nothing here is told by colour or by a sign alone. */
const OUTCOMES: Record<CheckOutcome['status'], string> = {
  passed: '✓ Passed',
  failed: '✗ Failed',
  unknown: '? Not checked',
  running: 'Checking',
  'not-made': '– Not made',
}

/**
 * The page `/verify`. What it holds and does is in src/pages/verify.ts: this
 * shows it. It never calls the Ancorhash API, and whatever comes from a
 * receipt is shown as text.
 */
export function Verify({ page }: { page: VerifyPage }) {
  const state = useSyncExternalStore(page.subscribe, page.getState)
  const { output, receipt, question, verification, search } = state
  const verdict = verification === null ? null : verdictOf(verification)
  const alone = fileIsAlone(state)

  const outcome = useRef<HTMLDivElement>(null)
  useFocusOnOutcome(outcome, verdict?.kind ?? search?.status ?? null)

  return (
    <>
      <h1 tabIndex={-1} className="text-3xl leading-tight font-bold tracking-tight sm:text-4xl">
        Verify a receipt
      </h1>
      <p className="mt-5 text-lg leading-relaxed">
        Drop an output and its receipt. The check runs in your browser: SHA-256, the proof in the receipt, and one read
        from the chain through the node below. Nothing is sent to Ancorhash.
      </p>

      <div className="mt-8 grid gap-6 sm:grid-cols-2">
        <FileSlot
          slot="output"
          title="The output"
          label={output === null ? 'Choose the output, or drop it here' : 'Choose another output, or drop it here'}
          file={output}
          page={page}
        >
          {output?.status === 'hashing' && <p className="text-sm">Computing its SHA-256.</p>}
          {output?.status === 'ready' && (
            <p className={MONO}>
              <span className="font-sans font-semibold">SHA-256</span> {toHex(output.digest)}
            </p>
          )}
        </FileSlot>
        <FileSlot
          slot="receipt"
          title="Its receipt"
          label={receipt === null ? 'Choose the receipt, or drop it here' : 'Choose another receipt, or drop it here'}
          file={receipt}
          page={page}
        />
      </div>
      <p className="mt-4 text-sm leading-relaxed text-neutral-700">
        Both at once work too, on either area: the receipt is the file whose name ends in{' '}
        <span className="font-mono">.receipt.json</span>. The files stay in your browser.
      </p>

      {state.refusal !== null && (
        <p role="alert" className={`mt-5 leading-relaxed ${NOTE}`}>
          {state.refusal}
        </p>
      )}
      {question !== null && (
        <div role="alert" className={`mt-5 ${NOTE}`}>
          <p className="font-bold">Which of the two is the receipt?</p>
          <p className="mt-1 text-sm leading-relaxed text-neutral-700">Their names do not tell. The other one is the output.</p>
          <p className="mt-3 flex flex-col gap-3 sm:flex-row">
            {question.map((file, index) => (
              <button
                key={index}
                type="button"
                className={`${SECONDARY} wrap-anywhere`}
                onClick={() => void page.answer(index as 0 | 1)}
              >
                {file.name}
              </button>
            ))}
          </p>
        </div>
      )}

      {/* Each button stands on its own: a button does not break across lines as the words around it do. */}
      <p className="mt-5 flex flex-wrap gap-x-6 gap-y-2">
        <button type="button" className={LINK_BUTTON} onClick={() => void page.loadExample()}>
          Load the sample output and its receipt
        </button>
        {(output !== null || receipt !== null) && (
          <button type="button" className={LINK_BUTTON} onClick={() => page.startOver()}>
            Start over
          </button>
        )}
      </p>
      <p className="mt-2 text-sm leading-relaxed text-neutral-700">
        The sample is the one of <ExternalLink href={EXAMPLES}>docs/examples</ExternalLink>, in the repository.
      </p>
      <p role="status" className="text-sm leading-relaxed">
        {state.example.status === 'loading' && 'Loading the sample.'}
        {state.example.status === 'failed' && state.example.reason}
      </p>

      <section aria-labelledby="node" className={SECTION}>
        <h2 id="node" className={HEADING}>
          The node
        </h2>
        {DEPLOYMENTS.map((deployment) => {
          const id = `node-${deployment.chainId}`
          const url = state.nodes[deployment.chainId]
          return (
            <div key={deployment.chainId} className="mt-4">
              {/* The node is written out in full, on any screen, before the page calls it. */}
              <p className="leading-relaxed">
                This page reads {deployment.name} through{' '}
                <span className={`font-semibold ${MONO}`}>{url === '' ? 'no node' : url}</span>
              </p>
              <p className="mt-2 text-sm leading-relaxed text-neutral-700">
                This page trusts this node for what the chain says. If you run your own, use it.
              </p>
              <details className="mt-3">
                <summary className="cursor-pointer font-medium">Use another node</summary>
                <p className="mt-3">
                  <label htmlFor={id} className="block text-sm font-semibold">
                    The URL of the JSON-RPC endpoint of a node of {deployment.name}
                  </label>
                  <input
                    id={id}
                    type="url"
                    inputMode="url"
                    autoComplete="off"
                    autoCapitalize="none"
                    spellCheck={false}
                    className="mt-1 w-full rounded-md border border-neutral-950 bg-white px-3 py-2 font-mono text-sm"
                    value={url}
                    onChange={(event) => page.setNode(deployment.chainId, event.target.value)}
                  />
                </p>
                {url !== deployment.nodeUrl && (
                  <p className="mt-2">
                    <button
                      type="button"
                      className={`${LINK_BUTTON} text-sm`}
                      onClick={() => page.setNode(deployment.chainId, deployment.nodeUrl)}
                    >
                      Use the public node again
                    </button>
                  </p>
                )}
              </details>
            </div>
          )
        })}
      </section>

      {alone && (
        <section aria-labelledby="alone" className={SECTION}>
          <h2 id="alone" className={HEADING}>
            With the file alone
          </h2>
          <p className="mt-4 leading-relaxed">
            Without a receipt, this page can look for a record of the file on its own: the root of a run of one, under
            each address it knows. The node above is asked for that record.
          </p>
          <p className="mt-4">
            <button
              type="button"
              className={SECONDARY}
              aria-disabled={search?.status === 'running'}
              onClick={() => void page.search()}
            >
              {search?.status === 'running' && <Spinner />}
              {search === null ? 'Look for a record of this file' : 'Look again'}
            </button>
          </p>
        </section>
      )}

      {verification !== null && (
        <section aria-labelledby="checks" className={SECTION}>
          <h2 id="checks" className={HEADING}>
            The four checks
          </h2>
          <ol className="mt-5">
            {verification.checks.map((check, index) => (
              <li key={index} className="grid gap-x-5 gap-y-1 border-t border-neutral-300 py-4 sm:grid-cols-[8rem_1fr]">
                <p className="flex items-center gap-2 self-start text-sm font-bold whitespace-nowrap">
                  {check.status === 'running' && <Spinner />}
                  {OUTCOMES[check.status]}
                </p>
                <div>
                  <p className="font-semibold">
                    {index + 1}. {CHECKS[index]}
                  </p>
                  {check.status === 'passed' && check.detail !== null && (
                    <p className={`mt-1 text-neutral-700 ${MONO}`}>{check.detail}</p>
                  )}
                  {(check.status === 'failed' || check.status === 'unknown') && (
                    <p className="mt-1 leading-relaxed wrap-anywhere">{check.reason}</p>
                  )}
                  {index === 3 && (check.status === 'failed' || check.status === 'unknown') && (
                    <p className="mt-3">
                      <button type="button" className={SECONDARY} onClick={() => void page.checkAgain()}>
                        Check again
                      </button>
                    </p>
                  )}
                </div>
              </li>
            ))}
          </ol>
        </section>
      )}

      {/* The outcome is here before it arrives, so that a screen reader says it when it does. */}
      <div ref={outcome} tabIndex={-1} role="status" className="mt-6">
        {verdict !== null && <VerdictOfTheChecks verdict={verdict} />}
        {alone && search?.status === 'done' && <FoundAlone search={search} />}
      </div>

      <section aria-labelledby="without-this-page" className={SECTION}>
        <h2 id="without-this-page" className={HEADING}>
          Without this page
        </h2>
        <p className="mt-4 leading-relaxed">
          The same checks run with <ExternalLink href={SCRIPT}>tools/verify_receipt.py</ExternalLink>, which needs
          Python and nothing else, or by hand: <ExternalLink href={RECEIPTS}>docs/receipts.md</ExternalLink> describes
          the format of a receipt and each step.
        </p>
      </section>
    </>
  )
}

/** One of the two areas: where the file goes, and what the page has taken. */
function FileSlot({
  slot,
  title,
  label,
  file,
  page,
  children,
}: {
  slot: Slot
  title: string
  label: string
  file: Output | ReceiptFile | null
  page: VerifyPage
  children?: ReactNode
}) {
  return (
    <div className="min-w-0 space-y-3">
      <h2 className="font-bold">{title}</h2>
      {/* The dialog takes two files as a drop does: an output and its receipt, chosen together. */}
      <FileDrop label={label} multiple onFiles={(files) => void page.give(slot, files)} />
      {file !== null && (
        <>
          <p className="leading-relaxed">
            <span className="wrap-anywhere">{file.name}</span> · {fileSize(file.size)}{' '}
            <button type="button" className={`${LINK_BUTTON} text-sm`} onClick={() => page.remove(slot)}>
              Remove<span className="sr-only"> {title.toLowerCase()}</span>
            </button>
          </p>
          {file.status === 'refused' && (
            <p role="alert" className={`leading-relaxed ${NOTE}`}>
              {file.reason}
            </p>
          )}
          {children}
        </>
      )}
    </div>
  )
}

/** What the four checks come to. When they all passed, what was proved, and no more. */
function VerdictOfTheChecks({ verdict }: { verdict: Verdict }) {
  switch (verdict.kind) {
    case 'checking':
      return <p className="leading-relaxed">Asking the node for the record.</p>
    case 'unreadable':
      return (
        <div className={NOTE}>
          <p className="text-lg font-bold">This receipt cannot be read.</p>
          <p className="mt-2 leading-relaxed wrap-anywhere">None of the four checks was made: {verdict.reason}.</p>
        </div>
      )
    case 'failed':
      return (
        <div className={NOTE}>
          <p className="text-lg font-bold">Not verified.</p>
          <p className="mt-2 leading-relaxed wrap-anywhere">
            Check {verdict.check} of 4 failed: {verdict.reason}.
          </p>
          {verdict.check === 4 && (
            <p className="mt-2 leading-relaxed">
              A node can be a block behind: if the record is recent, check again in a moment.
            </p>
          )}
        </div>
      )
    case 'unchecked':
      return (
        <div className={NOTE}>
          <p className="text-lg font-bold">The record could not be checked.</p>
          <p className="mt-2 leading-relaxed wrap-anywhere">
            The first three checks passed. For the fourth the node gave nothing to go on: {verdict.reason}. That says
            something about the node, not about the receipt: check again, or use another node.
          </p>
        </div>
      )
    case 'proved': {
      const { time, deployment, anchorer, anchorerName, receiptHasTime } = verdict.proved
      return (
        <div className="rounded-md border-2 border-neutral-950 p-5">
          <p className="text-lg leading-snug font-bold">
            This file existed, in this exact form, no later than <time dateTime={isoTime(time)}>{utcTime(time)}</time>.
          </p>
          <p className="mt-3 leading-relaxed">
            The record is under{' '}
            <ExternalLink href={addressUrl(deployment, anchorer)} className={`${LINK} ${MONO}`}>
              {anchorer}
            </ExternalLink>
            {anchorerName !== null
              ? `, ${anchorerName}.`
              : '. This page cannot tell whose address it is: that comes from whoever publishes the address as their own.'}
          </p>
          <p className="mt-3 leading-relaxed">
            It is on {deployment.name}
            {deployment.testnet ? ', a test network' : ''}.
          </p>
          {!receiptHasTime && (
            <p className="mt-3 leading-relaxed">
              The receipt carries no time, as one issued while its transaction was pending: the time is the one the
              registry holds.
            </p>
          )}
        </div>
      )
    }
  }
}

/** With the file alone: what the search found, and what it could not read. */
function FoundAlone({ search }: { search: Extract<Search, { status: 'done' }> }) {
  return (
    <div className="space-y-4">
      {search.found.map(({ deployment, anchorer, time }) => (
        <div key={`${deployment.chainId}-${anchorer.address}`} className="rounded-md border-2 border-neutral-950 p-5">
          <p className="text-lg leading-snug font-bold">
            This file existed, in this exact form, no later than <time dateTime={isoTime(time)}>{utcTime(time)}</time>.
          </p>
          <p className="mt-3 leading-relaxed">
            It was recorded on its own, under{' '}
            <ExternalLink href={addressUrl(deployment, anchorer.address)} className={`${LINK} ${MONO}`}>
              {anchorer.address}
            </ExternalLink>
            , {anchorer.name}.
          </p>
          <p className="mt-3 leading-relaxed">
            The record is on {deployment.name}
            {deployment.testnet ? ', a test network' : ''}.
          </p>
        </div>
      ))}
      {search.unread.map(({ deployment, reason }) => (
        <div key={deployment.chainId} className={NOTE}>
          <p className="text-lg font-bold">{deployment.name} could not be read.</p>
          <p className="mt-2 leading-relaxed wrap-anywhere">
            The node gave nothing to go on: {reason}. There may be a record there: look again, or use another node.
          </p>
        </div>
      ))}
      {search.found.length === 0 && search.unread.length === 0 && (
        <div className={NOTE}>
          <p className="text-lg font-bold">No record of this file alone.</p>
          <p className="mt-2 leading-relaxed">
            None was found under the addresses this page knows. An output of a larger run needs its receipt: the
            registry holds one record for the whole run, and nothing for the single files.
          </p>
        </div>
      )}
    </div>
  )
}
