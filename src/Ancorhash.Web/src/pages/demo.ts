/**
 * The demo of the home page, without React: what it holds and what it does
 * with a file, from the choice to the receipt. The requests are the ones of
 * the library, which never tries one again: neither does anything here.
 *
 * Nothing is called until the home page opens, so the Verify page can open
 * without a call to the Ancorhash API.
 */

import type { DemoConfig } from '../lib/config.ts'
import {
  DemoError,
  MAX_WAIT_MS,
  demoChains,
  notarizeDemo,
  receiptFileName,
  receiptText,
  waitForRecord,
} from '../lib/demo.ts'
import type { Clock, DemoOutcome } from '../lib/demo.ts'
import { addressUrl, deploymentOf, knownAnchorer, transactionUrl } from '../lib/deployments.ts'
import type { Deployment } from '../lib/deployments.ts'
import { FileTooLargeError, sha256OfFile } from '../lib/hash.ts'
import type { Receipt } from '../lib/receipt.ts'
import { createStore } from './store.ts'
import type { Store } from './store.ts'

/** A file the visitor chose, and its SHA-256, computed in the browser. */
interface Chosen {
  file: File
  digest: Uint8Array
}

/** Where the demo is with a file. */
export type DemoStep =
  /** No file. `refusal` says why the last one was not taken. */
  | { step: 'choose'; refusal: string | null }
  | { step: 'hashing'; file: File }
  /** One click from a request. `failure` says why the last request gave no record. */
  | ({ step: 'ready'; failure: string | null } & Chosen)
  | ({ step: 'sending' } & Chosen)
  /** HTTP 202: the transaction was sent, and the page reads the chain until its record is there. */
  | ({ step: 'waiting'; receipt: Receipt } & Chosen)
  /**
   * Two minutes passed without a record. The receipt has no time, and is not
   * one to download: it is here for the link to its transaction. `nodeError`
   * is set when the last read failed: then the record may be there.
   */
  | ({ step: 'overdue'; receipt: Receipt; reading: boolean; nodeError: string | null } & Chosen)
  /** The record is on the chain, and the receipt is the one to download. */
  | ({ step: 'recorded'; receipt: Receipt; alreadyAnchored: boolean } & Chosen)

/** Cloudflare Turnstile, as the page sees it. A token is good for one request. */
export type AntiBot = { status: 'waiting' } | { status: 'passed'; token: string } | { status: 'failed' }

/** The demo, while there is one. */
export interface DemoOn {
  status: 'on'
  /** The site key of the Turnstile widget. */
  siteKey: string
  /** The networks the demo records on, as the site knows them. Null while the API is asked. */
  networks: readonly Deployment[] | null
  /** The one a request goes to. */
  network: Deployment | null
  antiBot: AntiBot
  /** How many requests were made: the page gives each one a Turnstile widget of its own. */
  attempt: number
  step: DemoStep
}

export type DemoState =
  /** There is no demo, and `reason` is the sentence the page shows in its place. */
  | { status: 'off'; reason: string }
  | DemoOn

export interface DemoDeps {
  /** What the build was given for the demo. */
  config: DemoConfig
  /**
   * The fetch of the page, for the API and for the node. The library calls it
   * as a function, so `window.fetch` can be passed as it is.
   */
  fetch: typeof fetch
  clock: Clock
}

export interface DemoPage extends Store<DemoState> {
  /** The home page opened: asks the API which networks the demo uses. Once, however many times the page opens. */
  open(): Promise<void>
  /**
   * The files the visitor chose, or dropped: one, which is hashed in the
   * browser. The demo records one file at a time, so several are refused.
   * Not while a request is on its way.
   */
  choose(files: readonly File[]): Promise<void>
  chooseNetwork(chainId: number): void
  /** Turnstile gave a token. */
  tokenIssued(token: string): void
  /** The token expired, or its widget left the page. */
  tokenLost(): void
  /** Turnstile could not run. */
  antiBotFailed(): void
  /** One request to record the file, with the token, which is spent on it. */
  record(): Promise<void>
  /** After the two minutes: one more read of the chain, without calling the API. */
  readAgain(): Promise<void>
}

const NO_NETWORK = 'The demo has no network to record on: the Ancorhash API lists none that this site knows.'
const UNREADABLE_FILE = 'This file could not be read.'
const ONE_AT_A_TIME = 'The demo records one file at a time: choose one.'

export function createDemoPage(deps: DemoDeps): DemoPage {
  const { config } = deps
  const store = createStore<DemoState>(
    config.enabled
      ? {
          status: 'on',
          siteKey: config.turnstileSiteKey,
          networks: null,
          network: null,
          antiBot: { status: 'waiting' },
          attempt: 0,
          step: { step: 'choose', refusal: null },
        }
      : { status: 'off', reason: config.reason },
  )
  const apiBaseUrl = config.enabled ? config.apiBaseUrl : ''
  const api = { fetch: deps.fetch }

  /** The demo, while it is on. */
  const on = (): DemoOn | null => {
    const state = store.getState()
    return state.status === 'on' ? state : null
  }
  const update = (change: Partial<Omit<DemoOn, 'status'>>) => {
    const state = on()
    if (state !== null) store.set({ ...state, ...change })
  }
  /** The answer to a request came, or none will: the next request is another attempt. */
  const requestIsOver = (step: DemoStep) => {
    const state = on()
    if (state !== null) store.set({ ...state, attempt: state.attempt + 1, step })
  }

  let opening: Promise<void> | null = null
  // A file that is still being hashed when another one is chosen is stale.
  let choice = 0
  // The wait for a record, which the visitor gives up by choosing another file.
  let watching = new AbortController()

  function giveUpWatching(): void {
    watching.abort()
    watching = new AbortController()
  }

  async function loadNetworks(): Promise<void> {
    try {
      const chains = await demoChains(apiBaseUrl, api)
      const networks = chains.flatMap(({ chainId }) => deploymentOf(chainId) ?? [])
      if (networks.length === 0) {
        store.set({ status: 'off', reason: NO_NETWORK })
      } else {
        update({ networks, network: networks[0] })
      }
    } catch (error) {
      if (!(error instanceof DemoError)) throw error
      store.set({ status: 'off', reason: error.message })
    }
  }

  /**
   * Reads the chain for the record of a receipt without a time, and never
   * the API: as long as `clock` allows, then the wait is overdue.
   */
  async function watch(chosen: Chosen, receipt: Receipt, clock: Clock): Promise<void> {
    const { signal } = watching
    let step: DemoStep
    try {
      const outcome = await waitForRecord(receipt, { ...api, clock, signal })
      step =
        outcome.status === 'recorded'
          ? { step: 'recorded', ...chosen, receipt: outcome.receipt, alreadyAnchored: false }
          : { step: 'overdue', ...chosen, receipt, reading: false, nodeError: outcome.lastError?.message ?? null }
    } catch (error) {
      // What the registry answered is not a time: reading again is all there is to do.
      step = { step: 'overdue', ...chosen, receipt, reading: false, nodeError: messageOf(error) }
    }
    // When the visitor gave the wait up, for another file, its outcome is of no use.
    if (!signal.aborted) update({ step })
  }

  return {
    getState: store.getState,
    subscribe: store.subscribe,

    open() {
      if (on() === null) return Promise.resolve()
      opening ??= loadNetworks()
      return opening
    },

    async choose(files) {
      const state = on()
      if (state === null || state.step.step === 'sending' || files.length === 0) return
      const mine = ++choice
      giveUpWatching()
      if (files.length > 1) {
        update({ step: { step: 'choose', refusal: ONE_AT_A_TIME } })
        return
      }
      const [file] = files
      update({ step: { step: 'hashing', file } })
      let step: DemoStep
      try {
        step = { step: 'ready', file, digest: await sha256OfFile(file), failure: null }
      } catch (error) {
        step = { step: 'choose', refusal: error instanceof FileTooLargeError ? error.message : UNREADABLE_FILE }
      }
      if (mine === choice) update({ step })
    },

    chooseNetwork(chainId) {
      const network = on()?.networks?.find((known) => known.chainId === chainId)
      if (network !== undefined) update({ network })
    },

    tokenIssued(token) {
      update({ antiBot: { status: 'passed', token } })
    },

    tokenLost() {
      update({ antiBot: { status: 'waiting' } })
    },

    antiBotFailed() {
      update({ antiBot: { status: 'failed' } })
    },

    async record() {
      const state = on()
      if (state === null || state.step.step !== 'ready') return
      const { network, antiBot } = state
      if (network === null || antiBot.status !== 'passed') return
      const chosen = { file: state.step.file, digest: state.step.digest }

      // A token is good for one request: it is spent as the request leaves.
      update({ antiBot: { status: 'waiting' }, step: { step: 'sending', ...chosen } })
      let outcome: DemoOutcome
      try {
        outcome = await notarizeDemo(
          apiBaseUrl,
          { digest: chosen.digest, chainId: network.chainId, turnstileToken: antiBot.token, fileName: chosen.file.name },
          api,
        )
      } catch (error) {
        requestIsOver({ step: 'ready', ...chosen, failure: sentenceOf(error) })
        return
      }
      if (outcome.status === 'recorded') {
        requestIsOver({ step: 'recorded', ...chosen, receipt: outcome.receipt, alreadyAnchored: outcome.alreadyAnchored })
        return
      }
      requestIsOver({ step: 'waiting', ...chosen, receipt: outcome.receipt })
      await watch(chosen, outcome.receipt, deps.clock)
    },

    async readAgain() {
      const state = on()
      if (state === null || state.step.step !== 'overdue' || state.step.reading) return
      const { file, digest, receipt } = state.step
      update({ step: { ...state.step, reading: true } })
      await watch({ file, digest }, receipt, clockOfOneRead())
    },
  }
}

/**
 * A clock on which the two minutes of a wait are over at the second look:
 * with it, waitForRecord reads the chain once and answers without sleeping.
 */
function clockOfOneRead(): Clock {
  let looks = 0
  return {
    now: () => (looks++ === 0 ? 0 : MAX_WAIT_MS),
    sleep: () => Promise.reject(new Error('one read of the chain waits for nothing')),
  }
}

/** The sentence for a request that gave no record: the one of the client of the demo, when it has one. */
function sentenceOf(error: unknown): string {
  if (error instanceof DemoError) return error.message
  return (
    `This page could not make the request (${messageOf(error)}). ` +
    'Try again: a file that is already recorded is not recorded twice.'
  )
}

function messageOf(error: unknown): string {
  return error instanceof Error ? error.message : String(error)
}

/**
 * Why a click on the button would send nothing yet, for the page to say
 * under it. Null when a click records, and when there is no file to record.
 */
export function whatIsMissing(state: DemoOn): string | null {
  if (state.step.step === 'hashing') return 'Computing the SHA-256 of the file.'
  if (state.step.step !== 'ready') return null
  if (state.network === null) {
    return 'Waiting for the Ancorhash API, which may be waking up: its first answer can take a few seconds.'
  }
  switch (state.antiBot.status) {
    case 'waiting':
      return 'Waiting for the anti-bot check.'
    case 'failed':
      return (
        'The anti-bot check could not run. If your browser blocks challenges.cloudflare.com, ' +
        'allow it for this page and reload.'
      )
    case 'passed':
      return null
  }
}

/**
 * What the page shows of a record made through the demo. Its links are made
 * here, with the explorer the site knows for the chain: `explorer_url`, like
 * anything else that comes from the API, is text and never a link.
 */
export interface RecordView {
  network: Deployment
  /** In Unix seconds. Null while the transaction is pending. */
  time: number | null
  anchorer: { address: string; name: string | null; url: string }
  /** Null when the record was already there. */
  transaction: { hash: string; url: string } | null
}

/** @param receipt one that the client of the demo returned: it passed the checks of the page */
export function recordView(receipt: Receipt): RecordView {
  const network = deploymentOf(receipt.chain_id)
  if (network === undefined) {
    throw new TypeError(`the site knows no deployment on chain ${receipt.chain_id}`)
  }
  return {
    network,
    time: receipt.anchored_at_unix,
    anchorer: {
      address: receipt.anchorer,
      name: knownAnchorer(receipt.anchorer)?.name ?? null,
      url: addressUrl(network, receipt.anchorer),
    },
    transaction:
      receipt.tx_hash === null ? null : { hash: receipt.tx_hash, url: transactionUrl(network, receipt.tx_hash) },
  }
}

/** A receipt as the file a visitor saves next to its output, and as the Verify page takes it. */
export function receiptFile(fileName: string, receipt: Receipt): File {
  return new File([receiptText(receipt)], receiptFileName(fileName), { type: 'application/json' })
}

/** The receipt to download: there is one once the record is on the chain, and never one without a time. */
export function receiptToDownload(step: DemoStep): File | null {
  return step.step === 'recorded' ? receiptFile(step.file.name, step.receipt) : null
}

/** How long a block takes, in seconds, on the networks whose blocks the page knows about. */
const SECONDS_PER_BLOCK: Readonly<Record<number, number>> = { 11155111: 12 }

/** What the page says while a request is on its way. */
export function waitingSentence(network: Deployment): string {
  const seconds = SECONDS_PER_BLOCK[network.chainId]
  return seconds === undefined
    ? `Recording on ${network.name}.`
    : `Recording. A block on ${network.name} takes about ${seconds} seconds.`
}
