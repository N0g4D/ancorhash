/**
 * The client of the public demo: the networks it records on, one record per
 * request, and the wait for a record whose transaction is still pending.
 *
 * fetch and the clock come from the page, so nothing here calls or waits on
 * its own. And nothing here tries a request to the API again: a Turnstile
 * token is good for one request, and every request that passes Turnstile
 * counts against the ceiling of the demo for the day. Trying again is for
 * the visitor.
 */

import { anchoredAt, checkChain, timeOfRecord } from './chain.ts'
import { deploymentOf } from './deployments.ts'
import { NodeError, VerificationError } from './errors.ts'
import { toHex } from './hex.ts'
import { checkReceipt, isoTime, parseBytes32 } from './receipt.ts'
import type { Receipt } from './receipt.ts'
import { isTimeout, timeoutSignal } from './timeout.ts'

/** The only name the API is given for a file. The name of the file stays in the browser. */
const DEMO_DOCUMENT_ID = 'demo'

/** How long the API has to list its networks. The first request after a quiet period waits for a cold start. */
export const CHAINS_TIMEOUT_MS = 30_000

/**
 * How long the API has to answer a request to record. It waits for the
 * transaction up to 90 seconds before it answers with HTTP 202, so the page
 * waits a minute more than that.
 */
export const NOTARIZE_TIMEOUT_MS = 150_000

/** After an HTTP 202, the page reads the chain every 5 seconds: a block on Sepolia takes about 12. */
export const POLL_INTERVAL_MS = 5_000

/** After an HTTP 202, the page reads the chain for two minutes at most. */
export const MAX_WAIT_MS = 120_000

/** The time, from outside: a test gives a clock that does not wait. */
export interface Clock {
  /** Milliseconds, as Date.now(). */
  now(): number
  /** Resolves after `ms` milliseconds, or rejects with the reason of `signal` when it is aborted first. */
  sleep(ms: number, signal?: AbortSignal): Promise<void>
}

/** The clock of the system, for the page. */
export const systemClock: Clock = {
  now: () => Date.now(),
  sleep: (ms, signal) =>
    new Promise((resolve, reject) => {
      if (signal?.aborted) {
        reject(signal.reason)
        return
      }
      const wake = () => {
        signal?.removeEventListener('abort', giveUp)
        resolve()
      }
      const giveUp = () => {
        clearTimeout(timer)
        reject(signal?.reason)
      }
      const timer = setTimeout(wake, ms)
      signal?.addEventListener('abort', giveUp, { once: true })
    }),
}

/**
 * What went wrong between the page and the API:
 * - `api`: the API answered with an error;
 * - `network`: no answer came, because of the network or of CORS, which a page cannot tell apart;
 * - `timeout`: no answer came in time;
 * - `unreadable`: the answer is not what the API is known to give;
 * - `receipt`: the receipt in the answer does not pass the checks of the page.
 */
export type DemoFailure = 'api' | 'network' | 'timeout' | 'unreadable' | 'receipt'

/**
 * A request to the demo that gave no record. The message is the sentence for
 * the visitor: the `detail` of the API when its answer has one, which is
 * written for whoever calls, and a sentence of the page when there is none.
 *
 * The two HTTP 429 of the demo, an address over its limit and the demo over
 * its ceiling for the day, differ only in that sentence: the page cannot read
 * Retry-After in an answer from another origin.
 */
export class DemoError extends Error {
  readonly kind: DemoFailure
  /** The HTTP status of the answer, when there was one. */
  readonly status: number | undefined

  constructor(kind: DemoFailure, message: string, status?: number) {
    super(message)
    this.name = 'DemoError'
    this.kind = kind
    this.status = status
  }
}

const ALREADY_RECORDED = 'a file that is already recorded is not recorded twice'

/** The sentences of the page, for when the API gives none. */
const SENTENCES = {
  chains: {
    network: 'The Ancorhash API cannot be reached. Check your connection and reload the page.',
    timeout: 'The Ancorhash API did not answer in time. Reload the page to try again.',
    unreadable: 'The Ancorhash API answered with something this page cannot read. Reload the page to try again.',
  },
  notarize: {
    network:
      'The request did not reach the Ancorhash API, or its answer was lost. ' +
      `Check your connection and try again: ${ALREADY_RECORDED}.`,
    timeout:
      'The Ancorhash API did not answer in time. The file may have been recorded all the same: ' +
      `try again in a few minutes, ${ALREADY_RECORDED}.`,
    unreadable:
      'The Ancorhash API answered with something this page cannot read, so there is no receipt to download. ' +
      `Try again: ${ALREADY_RECORDED}.`,
  },
}

export interface ApiOptions {
  /**
   * The fetch of the page: the library has none of its own. It is called as
   * a function, never as a method of this object, so `window.fetch` can be
   * passed as it is.
   */
  fetch: typeof fetch
  /** Lets the page give a request up. */
  signal?: AbortSignal
}

export interface DemoChain {
  chainId: number
  name: string
}

/**
 * The networks the demo records on, from GET /api/v1/demo/chains. The call
 * also wakes the API before the visitor chooses a file.
 *
 * A network where the site knows no AncorhashRegistry is left out: the page
 * could not check its receipts, and would have nothing to give for a record
 * that was made all the same.
 */
export async function demoChains(apiBaseUrl: string, options: ApiOptions): Promise<DemoChain[]> {
  const response = await send('chains', `${apiBaseUrl}/api/v1/demo/chains`, {}, CHAINS_TIMEOUT_MS, options)
  const answer = await jsonOf(response)
  const chains = isObject(answer) ? answer.chains : undefined
  if (!Array.isArray(chains) || !chains.every(isChain)) {
    throw new DemoError('unreadable', SENTENCES.chains.unreadable, response.status)
  }
  return chains
    .filter((chain) => deploymentOf(chain.chain_id) !== undefined)
    .map((chain) => ({ chainId: chain.chain_id, name: chain.name }))
}

export interface DemoRequest {
  /** The SHA-256 of the file, computed in the browser. */
  digest: Uint8Array
  chainId: number
  /** The token of the Turnstile widget: good for one request. */
  turnstileToken: string
  /** The name of the file. It is not sent: it goes into the receipt, in the browser. */
  fileName: string
}

export type DemoOutcome =
  /** HTTP 200: the record is on the chain, made now or already there. */
  | { status: 'recorded'; receipt: Receipt; alreadyAnchored: boolean }
  /** HTTP 202: the transaction was sent, and the receipt has no time yet. See {@link waitForRecord}. */
  | { status: 'pending'; receipt: Receipt }

/**
 * Records a file through POST /api/v1/demo/notarize. The request carries the
 * digest, the chain id, the token and the fixed name "demo": neither the file
 * nor its name leaves the browser.
 *
 * The receipt it returns is the one to download: the answer without `status`
 * and `already_anchored`, which describe the request and not the record, with
 * `document_id` set to the name of the file. Before returning it, the page
 * checks it against the digest it sent with its own rules, the ones of the
 * Verify page: the version, the digest, the proof and the registry. A receipt
 * that does not pass is a {@link DemoError}, and there is nothing to download.
 * So is a receipt for another network than the one of the request: the page
 * cannot read an answer to something it did not ask.
 */
export async function notarizeDemo(
  apiBaseUrl: string,
  request: DemoRequest,
  options: ApiOptions,
): Promise<DemoOutcome> {
  const response = await send(
    'notarize',
    `${apiBaseUrl}/api/v1/demo/notarize`,
    {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        document_id: DEMO_DOCUMENT_ID,
        document_hash: toHex(request.digest),
        chain_id: request.chainId,
        turnstile_token: request.turnstileToken,
      }),
    },
    NOTARIZE_TIMEOUT_MS,
    options,
  )
  const unreadable = () => new DemoError('unreadable', SENTENCES.notarize.unreadable, response.status)
  const answer = await jsonOf(response)
  if (!isObject(answer) || (response.status !== 200 && response.status !== 202)) {
    throw unreadable()
  }

  const fields = Object.fromEntries(
    Object.entries(answer).filter(([name]) => name !== 'status' && name !== 'already_anchored'),
  )
  fields.document_id = request.fileName
  try {
    await checkReceipt(fields, request.digest)
  } catch (error) {
    if (!(error instanceof VerificationError)) throw error
    throw new DemoError(
      'receipt',
      `The receipt that the Ancorhash API returned does not pass the checks of this page (${error.message}), ` +
        'so there is nothing to download.',
      response.status,
    )
  }

  // The page asked for a record on one network: a receipt for another one,
  // however good, is not the answer to its request.
  if (fields.chain_id !== request.chainId) throw unreadable()

  // What no check of the verifier reads must still have the form the API gives it.
  const { anchored_at: time, anchored_at_unix: seconds, tx_hash: transaction, explorer_url: link } = fields
  const links =
    (transaction === null || (typeof transaction === 'string' && TRANSACTION.test(transaction))) &&
    (link === null || typeof link === 'string')
  const receipt = fields as unknown as Receipt
  if (response.status === 202) {
    if (!links || time !== null || seconds !== null) throw unreadable()
    return { status: 'pending', receipt }
  }
  const { already_anchored: alreadyAnchored } = answer
  const recorded = typeof time === 'string' && Number.isSafeInteger(seconds) && (seconds as number) > 0
  if (!links || !recorded || typeof alreadyAnchored !== 'boolean') throw unreadable()
  return { status: 'recorded', receipt, alreadyAnchored }
}

export interface WaitOptions extends ApiOptions {
  clock: Clock
  /** The node to read the chain through. By default, the public node of the receipt's chain. */
  nodeUrl?: string
}

export type WaitOutcome =
  /** The record is there: the receipt has its time, and is the one to download. */
  | { status: 'recorded'; receipt: Receipt }
  /**
   * Two minutes passed without a record. `lastError` is set when the last
   * read failed: then the node said nothing, and the record may be there.
   */
  | { status: 'timeout'; lastError: NodeError | undefined }

/**
 * After an HTTP 202: waits for the record of a receipt without asking the API
 * again. It reads anchoredAt from the chain every {@link POLL_INTERVAL_MS},
 * for {@link MAX_WAIT_MS} at most, and completes the receipt with the time it
 * reads, in the form the API gives it: `2026-12-02T11:36:12Z`.
 *
 * A node that fails for a while does not stop the wait. A receipt that does
 * not pass the checks of the page does, before any call.
 */
export async function waitForRecord(receipt: Receipt, options: WaitOptions): Promise<WaitOutcome> {
  const checked = await checkReceipt(receipt, parseBytes32('digest', receipt.digest, 'digest'))
  const { chainId, registry } = checked.deployment
  const nodeUrl = options.nodeUrl ?? checked.deployment.nodeUrl
  const node = { fetch: options.fetch, signal: options.signal }
  const key = { registry: registry.toLowerCase(), root: checked.root, anchorer: checked.anchorer }
  const deadline = options.clock.now() + MAX_WAIT_MS

  let rightChain = false
  let lastError: NodeError | undefined
  for (;;) {
    try {
      if (!rightChain) {
        await checkChain(nodeUrl, chainId, node)
        rightChain = true
      }
      const timestamp = await anchoredAt(nodeUrl, key, node)
      if (timestamp !== 0n) {
        const time = timeOfRecord(timestamp)
        return { status: 'recorded', receipt: { ...receipt, anchored_at: isoTime(time), anchored_at_unix: time } }
      }
      lastError = undefined
    } catch (error) {
      if (!(error instanceof NodeError)) throw error
      lastError = error
    }
    if (options.clock.now() + POLL_INTERVAL_MS > deadline) {
      return { status: 'timeout', lastError }
    }
    await options.clock.sleep(POLL_INTERVAL_MS, options.signal)
  }
}

/** A receipt as the file to download holds it: JSON, written as the examples of docs/examples. */
export function receiptText(receipt: Receipt): string {
  return JSON.stringify(receipt, null, 2) + '\n'
}

/** The name the receipt of a file is saved under. */
export function receiptFileName(fileName: string): string {
  return `${fileName}.receipt.json`
}

const TRANSACTION = /^0x[0-9a-fA-F]{64}$/

/**
 * One request, once. It returns the answer when the status is a success, and
 * throws a {@link DemoError} otherwise; when the page gives the request up, it
 * throws the reason of the page.
 */
async function send(
  operation: keyof typeof SENTENCES,
  url: string,
  init: RequestInit,
  timeoutMs: number,
  options: ApiOptions,
): Promise<Response> {
  // In a browser, fetch called as a method of another object is an "Illegal invocation".
  const { fetch, signal } = options
  let response: Response
  try {
    response = await fetch(url, { ...init, signal: timeoutSignal(timeoutMs, signal) })
  } catch (error) {
    if (signal?.aborted) throw error
    const kind = isTimeout(error) ? 'timeout' : 'network'
    throw new DemoError(kind, SENTENCES[operation][kind])
  }
  if (!response.ok) {
    const answer = await jsonOf(response)
    const detail = isObject(answer) ? answer.detail : undefined
    throw new DemoError(
      'api',
      typeof detail === 'string' && detail.trim() !== ''
        ? detail
        : `The Ancorhash API answered HTTP ${response.status} and did not say why. Try again in a few minutes.`,
      response.status,
    )
  }
  return response
}

/** The JSON of an answer, or undefined when it is not JSON. */
async function jsonOf(response: Response): Promise<unknown> {
  try {
    return await response.json()
  } catch {
    return undefined
  }
}

function isChain(value: unknown): value is { chain_id: number; name: string } {
  return isObject(value) && Number.isSafeInteger(value.chain_id) && typeof value.name === 'string'
}

function isObject(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}
