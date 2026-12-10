import { Turnstile } from '@marsidev/react-turnstile'
import { useEffect, useRef, useSyncExternalStore } from 'react'
import { MAX_WAIT_MS, POLL_INTERVAL_MS } from '../lib/demo.ts'
import { toHex } from '../lib/hex.ts'
import { isoTime } from '../lib/receipt.ts'
import { receiptToDownload, recordView, waitingSentence, whatIsMissing } from '../pages/demo.ts'
import type { DemoPage, DemoStep, RecordView } from '../pages/demo.ts'
import { fileSize, localTime, utcTime } from '../pages/format.ts'
import { VERIFY } from '../pages/route.ts'
import type { VerifyPage } from '../pages/verify.ts'
import { download } from './download.ts'
import { Fact } from './Fact.tsx'
import { FileDrop } from './FileDrop.tsx'
import { useFocusOnOutcome } from './focus.ts'
import { ExternalLink, PageLink } from './Links.tsx'
import { Spinner } from './Spinner.tsx'
import { LINK, MONO, NOTE, PRIMARY, SECONDARY } from './styles.ts'

const MINUTES_OF_WAIT = MAX_WAIT_MS / 60_000
const SECONDS_BETWEEN_READS = POLL_INTERVAL_MS / 1000

/**
 * The demo of the home page. What it holds and does is in src/pages/demo.ts:
 * this shows it. Whatever comes from the API is shown as text, and the links
 * to the explorer are the ones the page makes.
 */
export function Demo({ demo, verify }: { demo: DemoPage; verify: VerifyPage }) {
  const state = useSyncExternalStore(demo.subscribe, demo.getState)

  // The question about the networks leaves from the home page, and only from
  // here: it also wakes the API before the visitor chooses a file.
  useEffect(() => {
    void demo.open()
  }, [demo])

  const outcome = useRef<HTMLDivElement>(null)
  useFocusOnOutcome(outcome, state.status === 'on' ? state.step.step : state.status)

  if (state.status === 'off') {
    return <p className={`mt-6 leading-relaxed ${NOTE}`}>{state.reason}</p>
  }

  const { step, network, networks } = state
  const file = step.step === 'choose' ? null : step.file
  const sending = step.step === 'sending'
  const missing = whatIsMissing(state)

  return (
    <div className="mt-6 space-y-5">
      <FileDrop
        label={file === null ? 'Choose a file, or drop it here' : 'Choose another file, or drop it here'}
        hint="It stays in your browser."
        disabled={sending}
        onFiles={(files) => void demo.choose(files)}
      />
      {step.step === 'choose' && step.refusal !== null && (
        <p role="alert" className={`leading-relaxed ${NOTE}`}>
          {step.refusal}
        </p>
      )}

      {file !== null && (
        <dl className="space-y-3">
          <Fact name="File">
            <span className="wrap-anywhere">{file.name}</span> · {fileSize(file.size)}
          </Fact>
          <Fact name="SHA-256, computed in your browser">
            {'digest' in step ? <span className={MONO}>{toHex(step.digest)}</span> : 'Computing it.'}
          </Fact>
        </dl>
      )}

      {(step.step === 'hashing' || step.step === 'ready' || sending) && (
        <div className="space-y-4">
          {networks !== null && networks.length > 1 && network !== null && (
            <p>
              <label htmlFor="demo-network" className="block text-sm font-semibold">
                Network
              </label>
              <select
                id="demo-network"
                className="mt-1 w-full rounded-md border border-neutral-950 bg-white px-3 py-2"
                value={network.chainId}
                disabled={sending}
                onChange={(event) => demo.chooseNetwork(Number(event.target.value))}
              >
                {networks.map((known) => (
                  <option key={known.chainId} value={known.chainId}>
                    {known.name}
                  </option>
                ))}
              </select>
            </p>
          )}

          {/* A token is good for one request: each attempt has a widget of its own, and none while a request is on its way. */}
          {!sending && <AntiBot key={state.attempt} demo={demo} siteKey={state.siteKey} />}

          {step.step === 'ready' && step.failure !== null && (
            <p role="alert" className={`leading-relaxed ${NOTE}`}>
              {step.failure}
            </p>
          )}

          <p>
            <button
              type="button"
              className={`${PRIMARY} w-full sm:w-auto`}
              aria-disabled={step.step !== 'ready' || missing !== null}
              onClick={() => void demo.record()}
            >
              {sending && <Spinner />}
              {sending ? 'Recording' : `Record on ${network?.name ?? 'a test network'}`}
            </button>
          </p>
          <p role="status" className="text-sm leading-relaxed text-neutral-700">
            {missing}
          </p>
        </div>
      )}

      {/* What comes of a request is said here. The region is on the page before
          its words are, so that a screen reader says them when they arrive. */}
      <div ref={outcome} tabIndex={-1} aria-live="polite" className="space-y-4">
        {sending && network !== null && <p className="leading-relaxed">{waitingSentence(network)}</p>}
        {step.step === 'waiting' && <Waiting step={step} />}
        {step.step === 'overdue' && <Overdue step={step} onReadAgain={() => void demo.readAgain()} />}
        {step.step === 'recorded' && <Recorded step={step} verify={verify} />}
      </div>
    </div>
  )
}

/**
 * Cloudflare Turnstile. It is on the page only once a file is chosen: until
 * then nothing is loaded from Cloudflare.
 */
function AntiBot({ demo, siteKey }: { demo: DemoPage; siteKey: string }) {
  // A token goes with its widget.
  useEffect(() => () => demo.tokenLost(), [demo])
  return (
    // The widget is at least 300 pixels wide. On a screen of 320 it takes some of
    // the margin of the page, which would otherwise scroll sideways.
    <div className="-mx-2.5 min-[340px]:mx-0">
      <Turnstile
        siteKey={siteKey}
        options={{ theme: 'light', size: 'flexible' }}
        onSuccess={demo.tokenIssued}
        onExpire={demo.tokenLost}
        onTimeout={demo.tokenLost}
        onError={demo.antiBotFailed}
        onUnsupported={demo.antiBotFailed}
        scriptOptions={{ onError: demo.antiBotFailed }}
      />
    </div>
  )
}

function TransactionLink({ transaction }: { transaction: NonNullable<RecordView['transaction']> }) {
  return (
    <ExternalLink href={transaction.url} className={`${LINK} ${MONO}`}>
      {transaction.hash}
    </ExternalLink>
  )
}

/** After an HTTP 202: the page reads the chain, and says so. */
function Waiting({ step }: { step: Extract<DemoStep, { step: 'waiting' }> }) {
  const { network, transaction } = recordView(step.receipt)
  return (
    <>
      <p className="flex items-start gap-3 leading-relaxed">
        <Spinner className="mt-1.5 h-4 w-4" />
        <span>
          The transaction was sent, and its record is not on the chain yet. This page reads {network.name} through
          the public node every {SECONDS_BETWEEN_READS} seconds, for {MINUTES_OF_WAIT} minutes at most. It does not
          ask the Ancorhash API again.
        </span>
      </p>
      {transaction !== null && (
        <dl>
          <Fact name="Transaction">
            <TransactionLink transaction={transaction} />
          </Fact>
        </dl>
      )}
    </>
  )
}

/** The two minutes passed. There is no receipt to give: only the transaction to follow, and the chain to read again. */
function Overdue({ step, onReadAgain }: { step: Extract<DemoStep, { step: 'overdue' }>; onReadAgain: () => void }) {
  const { network, transaction } = recordView(step.receipt)
  return (
    <div className={NOTE}>
      <p className="font-bold">{step.reading ? `Reading ${network.name}.` : 'No record yet.'}</p>
      <p className="mt-2 leading-relaxed">
        {step.nodeError === null
          ? `The transaction was sent, and ${network.name} has no record of this file yet.`
          : `The transaction was sent, but the last read of ${network.name} gave nothing to go on, ` +
            `so the record may be there: ${step.nodeError}.`}{' '}
        Until the page reads a record there is no receipt to download: a receipt without a time proves nothing yet.
      </p>
      {transaction !== null && (
        <dl className="mt-3">
          <Fact name="Transaction">
            <TransactionLink transaction={transaction} />
          </Fact>
        </dl>
      )}
      <p className="mt-4">
        <button type="button" className={SECONDARY} aria-disabled={step.reading} onClick={onReadAgain}>
          {step.reading && <Spinner />}
          Read the chain again
        </button>
      </p>
      <p className="mt-2 text-sm leading-relaxed text-neutral-700">
        One read, through the public node. The Ancorhash API is not asked again.
      </p>
    </div>
  )
}

/** The record is on the chain: when, under whom, and the receipt to keep. */
function Recorded({ step, verify }: { step: Extract<DemoStep, { step: 'recorded' }>; verify: VerifyPage }) {
  const { network, time, anchorer, transaction } = recordView(step.receipt)
  const receipt = receiptToDownload(step)
  return (
    <div className="rounded-md border-2 border-neutral-950 p-5">
      <p className="text-lg font-bold">{step.alreadyAnchored ? 'Already recorded.' : 'Recorded.'}</p>
      <p className="mt-2 leading-relaxed">
        {step.alreadyAnchored
          ? `This file was recorded before, on ${network.name}. The record keeps its first time, and no new transaction was sent.`
          : `The fingerprint of this file is on ${network.name}${network.testnet ? ', a test network' : ''}.`}
      </p>
      <dl className="mt-4 space-y-3">
        {time !== null && (
          <Fact name="Time of the record">
            <time dateTime={isoTime(time)}>{utcTime(time)}</time>
            <br />
            {localTime(time)}, on your clock
          </Fact>
        )}
        <Fact name="Recorded under">
          <ExternalLink href={anchorer.url} className={`${LINK} ${MONO}`}>
            {anchorer.address}
          </ExternalLink>
          {anchorer.name !== null && `, ${anchorer.name}`}
        </Fact>
        {transaction !== null && (
          <Fact name="Transaction">
            <TransactionLink transaction={transaction} />
          </Fact>
        )}
      </dl>
      {receipt !== null && (
        <>
          <p className="mt-5 flex flex-col gap-3 sm:flex-row">
            <button type="button" className={PRIMARY} onClick={() => download(receipt)}>
              Download the receipt
            </button>
            {/* The link carries the file and its receipt to the Verify page, in memory. */}
            <PageLink to={VERIFY} className={SECONDARY} onNavigate={() => void verify.load(step.file, receipt)}>
              Verify it
            </PageLink>
          </p>
          <p className="mt-4 text-sm leading-relaxed text-neutral-700">
            The receipt is saved as <span className="wrap-anywhere">{receipt.name}</span>. Keep it next to the file: the
            two are all anyone needs to check the record later, without this site.
          </p>
        </>
      )}
    </div>
  )
}
