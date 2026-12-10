/**
 * The Verify page, without React: what it holds and what it does with an
 * output and its receipt. The checks themselves are the library's, the ones
 * of tools/verify_receipt.py.
 *
 * The page never calls the Ancorhash API. It asks the node shown on it, and
 * its own site for the sample: nothing else.
 */

import { anchoredAt, checkRecord, servedChain, timeOfRecord } from '../lib/chain.ts'
import { DEPLOYMENTS, KNOWN_ANCHORERS, knownAnchorer } from '../lib/deployments.ts'
import type { Deployment, KnownAnchorer } from '../lib/deployments.ts'
import { NodeError, VerificationError } from '../lib/errors.ts'
import { FileTooLargeError, sha256OfFile } from '../lib/hash.ts'
import { toHex } from '../lib/hex.ts'
import { rootOfOne } from '../lib/merkle.ts'
import { checkReceipt, decodeReceipt, isoTime } from '../lib/receipt.ts'
import type { CheckedReceipt } from '../lib/receipt.ts'
import { MAX_RECEIPT_BYTES, handed } from './files.ts'
import type { Slot } from './files.ts'
import { createStore } from './store.ts'
import type { Store } from './store.ts'

interface Named {
  name: string
  /** In bytes. */
  size: number
}

/** The output the visitor handed over. */
export type Output =
  | (Named & { status: 'hashing' })
  | (Named & { status: 'ready'; digest: Uint8Array })
  /** Over 100 MB, or a file the browser cannot read. */
  | (Named & { status: 'refused'; reason: string })

/** The file the visitor handed over as the receipt, not yet looked at: the first check that reads it may refuse it. */
export type ReceiptFile =
  | (Named & { status: 'reading' })
  | (Named & { status: 'ready'; bytes: Uint8Array })
  /** Over 1 MB, or a file the browser cannot read. */
  | (Named & { status: 'refused'; reason: string })

/** How one of the four checks went. */
export type CheckOutcome =
  /** `detail` is what the check found, when the page has it to show. */
  | { status: 'passed'; detail: string | null }
  /** `reason` is in the words of tools/verify_receipt.py, where the script has them. */
  | { status: 'failed'; reason: string }
  /**
   * Only the fourth: the node could not be asked, or what it answered cannot
   * be read. Nothing was learnt about the record, so this is not a failure
   * of the receipt.
   */
  | { status: 'unknown'; reason: string }
  /** Only the fourth: the node is being asked. */
  | { status: 'running' }
  /** A check before this one stopped the others. */
  | { status: 'not-made' }

/** What the four checks proved. */
export interface Proved {
  /** The time of the record, in Unix seconds, as the registry holds it. */
  time: number
  /** Where the record is. */
  deployment: Deployment
  /** The address the record is under. */
  anchorer: string
  /** Whose address it is, when the page knows: a receipt cannot tell. */
  anchorerName: string | null
  /** False for a receipt issued while its transaction was pending: the time is the registry's alone. */
  receiptHasTime: boolean
}

/**
 * The four checks, in the order of the page:
 * 1. the file matches the digest of the receipt;
 * 2. the proof leads to the root of the receipt;
 * 3. the registry is AncorhashRegistry on the receipt's chain;
 * 4. that registry holds a record of the root under the receipt's anchorer,
 *    at the receipt's time.
 */
export interface Verification {
  /** Why the receipt cannot be read at all. Then none of the four checks was made. */
  unreadable: string | null
  checks: readonly [CheckOutcome, CheckOutcome, CheckOutcome, CheckOutcome]
  /** Set when all four passed, and only then. */
  proved: Proved | null
}

/** What the four checks come to: the one thing the page says of them. */
export type Verdict =
  | { kind: 'proved'; proved: Proved }
  /** `check` is the number of the check that stopped the others, from 1. */
  | { kind: 'failed'; check: 1 | 2 | 3 | 4; reason: string }
  /** The receipt cannot be read at all. */
  | { kind: 'unreadable'; reason: string }
  /** The first three passed, and the node gave nothing to go on for the fourth. */
  | { kind: 'unchecked'; reason: string }
  /** The node is being asked. */
  | { kind: 'checking' }

export function verdictOf(verification: Verification): Verdict {
  if (verification.unreadable !== null) return { kind: 'unreadable', reason: verification.unreadable }
  if (verification.proved !== null) return { kind: 'proved', proved: verification.proved }
  for (const [index, check] of verification.checks.entries()) {
    if (check.status === 'failed') return { kind: 'failed', check: (index + 1) as 1 | 2 | 3 | 4, reason: check.reason }
    if (check.status === 'unknown') return { kind: 'unchecked', reason: check.reason }
  }
  return { kind: 'checking' }
}

/**
 * Whether the page has an output and no receipt for it: then, and only then,
 * the visitor can start the search for a record of the file alone.
 */
export function fileIsAlone(state: VerifyState): state is VerifyState & { output: Extract<Output, { status: 'ready' }> } {
  return state.output?.status === 'ready' && state.receipt === null
}

/** A record of the file alone: the root of a run of one, under an address the page knows. */
export interface FoundRecord {
  deployment: Deployment
  anchorer: KnownAnchorer
  /** In Unix seconds. */
  time: number
}

/** A chain the search could not read: there may be a record on it. */
export interface UnreadChain {
  deployment: Deployment
  reason: string
}

/** The search for a record of the file alone, which the visitor starts. */
export type Search =
  | { status: 'running' }
  | { status: 'done'; found: readonly FoundRecord[]; unread: readonly UnreadChain[] }

export interface VerifyState {
  /**
   * The node the page reads each chain through, by chain id, as the visitor
   * left it. It is on the page before any call.
   */
  nodes: Readonly<Record<number, string>>
  output: Output | null
  receipt: ReceiptFile | null
  /** Two files that came together, when their names do not tell which is the receipt. */
  question: readonly [File, File] | null
  /** Why what was handed over last was not taken. */
  refusal: string | null
  /** The four checks, once there are an output and a receipt to make them on. */
  verification: Verification | null
  /** With the file alone. */
  search: Search | null
  example: { status: 'idle' } | { status: 'loading' } | { status: 'failed'; reason: string }
}

/** A file of the sample: its name in docs/examples, and where the site serves its bytes. */
export interface ExampleFile {
  name: string
  url: string
}

export interface VerifyDeps {
  /**
   * The fetch of the page, for the node and for the sample. It is called as
   * a function, never as a method of this object, so `window.fetch` can be
   * passed as it is.
   */
  fetch: typeof fetch
  example: { output: ExampleFile; receipt: ExampleFile }
}

export interface VerifyPage extends Store<VerifyState> {
  /**
   * Files chosen for one of the two areas, or dropped on it. One file is what
   * the area is for. Two are an output and its receipt, sorted by their names:
   * when the names do not tell, the page asks, and {@link answer} replies.
   */
  give(slot: Slot, files: readonly File[]): Promise<void>
  /** Which of the two files of the question is the receipt. */
  answer(receipt: 0 | 1): Promise<void>
  /** An output and its receipt, each in its role: what the demo hands over. */
  load(output: File, receipt: File): Promise<void>
  remove(slot: Slot): void
  /** The node to read a chain through from now on. It calls nobody. */
  setNode(chainId: number, url: string): void
  /** Repeats the fourth check: a node may not answer, or be a block behind. */
  checkAgain(): Promise<void>
  /** With the file alone: looks for a record of the root of a run of one, under each address the page knows. */
  search(): Promise<void>
  /** Loads the sample output and its receipt, as bytes, and checks them. */
  loadExample(): Promise<void>
  /** Nothing handed over, and the nodes as the visitor left them. */
  startOver(): void
}

const NOT_MADE: CheckOutcome = { status: 'not-made' }

const UNREADABLE_FILE = 'This file could not be read.'
const RECEIPT_TOO_LARGE =
  'This file is larger than 1 MB. A receipt is a few kilobytes, so the page does not read this one.'
const EXAMPLE_NOT_LOADED = 'The sample could not be loaded. Reload the page to try again.'

export function createVerifyPage(deps: VerifyDeps): VerifyPage {
  const store = createStore<VerifyState>({
    nodes: Object.fromEntries(DEPLOYMENTS.map(({ chainId, nodeUrl }) => [chainId, nodeUrl])),
    output: null,
    receipt: null,
    question: null,
    refusal: null,
    verification: null,
    search: null,
    example: { status: 'idle' },
  })
  const update = (change: Partial<VerifyState>) => store.set({ ...store.getState(), ...change })

  // A file that is still being read when another one takes its place is
  // stale, and so is an answer of the node about what the page no longer holds.
  const turn = { output: 0, receipt: 0 }
  let asking = new AbortController()

  /** Gives up what the node is being asked, and returns the signal of what will be asked next. */
  function askAnew(): AbortSignal {
    asking.abort()
    asking = new AbortController()
    return asking.signal
  }

  async function takeOutput(file: File): Promise<void> {
    const mine = ++turn.output
    const named = { name: file.name, size: file.size }
    askAnew()
    update({ output: { ...named, status: 'hashing' }, verification: null, search: null })
    let output: Output
    try {
      output = { ...named, status: 'ready', digest: await sha256OfFile(file) }
    } catch (error) {
      output = { ...named, status: 'refused', reason: error instanceof FileTooLargeError ? error.message : UNREADABLE_FILE }
    }
    if (mine === turn.output) update({ output })
  }

  async function takeReceipt(file: File): Promise<void> {
    const mine = ++turn.receipt
    const named = { name: file.name, size: file.size }
    askAnew()
    update({ receipt: { ...named, status: 'reading' }, verification: null, search: null })
    let receipt: ReceiptFile
    if (file.size > MAX_RECEIPT_BYTES) {
      receipt = { ...named, status: 'refused', reason: RECEIPT_TOO_LARGE }
    } else {
      try {
        receipt = { ...named, status: 'ready', bytes: new Uint8Array(await file.arrayBuffer()) }
      } catch {
        receipt = { ...named, status: 'refused', reason: UNREADABLE_FILE }
      }
    }
    if (mine === turn.receipt) update({ receipt })
  }

  /** The four checks, on the output and the receipt the page holds. */
  async function verify(): Promise<void> {
    const { output, receipt, nodes } = store.getState()
    if (output?.status !== 'ready' || receipt?.status !== 'ready') return
    const signal = askAnew()

    let checked: CheckedReceipt
    try {
      checked = await checkReceipt(decodeReceipt(receipt.bytes), output.digest)
    } catch (error) {
      if (!(error instanceof VerificationError)) throw error
      if (!signal.aborted) update({ verification: stoppedBeforeTheNode(error, output.digest) })
      return
    }
    if (signal.aborted) return

    const { deployment } = checked
    const anchorer = knownAnchorer(checked.anchorer)
    const address = anchorer?.address ?? checked.anchorer
    const local = [
      passed(`SHA-256 ${toHex(checked.digest)}`),
      passed(`root ${toHex(checked.root)}`),
      passed(`${deployment.registry} on ${deployment.name}, chain ${deployment.chainId}`),
    ] as const
    update({ verification: { unreadable: null, checks: [...local, { status: 'running' }], proved: null } })

    let record: CheckOutcome
    let proved: Proved | null = null
    try {
      const time = await checkRecord(checked, nodes[deployment.chainId], { fetch: deps.fetch, signal })
      const receiptHasTime = checked.anchoredAtUnix !== undefined && checked.anchoredAtUnix !== null
      record = passed(
        `recorded at ${isoTime(time)} under ${address}` +
          (receiptHasTime ? '' : '; the receipt carries no time to compare it with'),
      )
      proved = { time, deployment, anchorer: address, anchorerName: anchorer?.name ?? null, receiptHasTime }
    } catch (error) {
      if (signal.aborted) return
      if (!(error instanceof VerificationError)) throw error
      record = { status: error instanceof NodeError ? 'unknown' : 'failed', reason: error.message }
    }
    if (signal.aborted) return
    update({ verification: { unreadable: null, checks: [...local, record], proved } })
  }

  async function load(output: File, receipt: File): Promise<void> {
    update({ question: null, refusal: null })
    await Promise.all([takeOutput(output), takeReceipt(receipt)])
    await verify()
  }

  /** The bytes the site serves at a URL, as the file they are in docs/examples. */
  async function fileAt({ name, url }: ExampleFile): Promise<File> {
    // In a browser, fetch called as a method of another object is an "Illegal invocation".
    const { fetch } = deps
    const response = await fetch(url)
    if (!response.ok) {
      throw new Error(`HTTP ${response.status}`)
    }
    return new File([await response.arrayBuffer()], name)
  }

  return {
    getState: store.getState,
    subscribe: store.subscribe,

    async give(slot, files) {
      const given = handed(slot, files)
      switch (given.kind) {
        case 'nothing':
          return
        case 'too-many':
          update({ refusal: `Hand over one output and its receipt: two files at most, not ${given.count}.` })
          return
        case 'which':
          update({ question: given.files, refusal: null })
          return
        case 'both':
          await load(given.output, given.receipt)
          return
        case 'output':
          update({ question: null, refusal: null })
          await takeOutput(given.file)
          break
        case 'receipt':
          update({ question: null, refusal: null })
          await takeReceipt(given.file)
          break
      }
      await verify()
    },

    async answer(receipt) {
      const { question } = store.getState()
      if (question === null) return
      await load(question[1 - receipt], question[receipt])
    },

    load,

    remove(slot) {
      turn[slot]++
      askAnew()
      update({ [slot]: null, verification: null, search: null })
    },

    setNode(chainId, url) {
      update({ nodes: { ...store.getState().nodes, [chainId]: url } })
    },

    checkAgain: verify,

    async search() {
      const state = store.getState()
      if (!fileIsAlone(state)) return
      const { output, nodes } = state
      const signal = askAnew()
      const node = { fetch: deps.fetch, signal }
      update({ search: { status: 'running' } })

      const root = await rootOfOne(output.digest)
      const found: FoundRecord[] = []
      const unread: UnreadChain[] = []
      for (const deployment of DEPLOYMENTS) {
        const { chainId } = deployment
        const nodeUrl = nodes[chainId]
        try {
          const served = await servedChain(nodeUrl, node)
          if (served !== BigInt(chainId)) {
            throw new NodeError(`the node serves chain ${served}, not chain ${chainId}`)
          }
          for (const anchorer of KNOWN_ANCHORERS) {
            const key = { registry: deployment.registry.toLowerCase(), root, anchorer: anchorer.address }
            const timestamp = await anchoredAt(nodeUrl, key, node)
            if (timestamp !== 0n) {
              found.push({ deployment, anchorer, time: timeOfRecord(timestamp) })
            }
          }
        } catch (error) {
          if (signal.aborted) return
          if (!(error instanceof VerificationError)) throw error
          unread.push({ deployment, reason: error.message })
        }
      }
      if (!signal.aborted) update({ search: { status: 'done', found, unread } })
    },

    async loadExample() {
      update({ example: { status: 'loading' } })
      let files: [File, File]
      try {
        files = await Promise.all([fileAt(deps.example.output), fileAt(deps.example.receipt)])
      } catch {
        update({ example: { status: 'failed', reason: EXAMPLE_NOT_LOADED } })
        return
      }
      update({ example: { status: 'idle' } })
      await load(...files)
    },

    startOver() {
      turn.output++
      turn.receipt++
      askAnew()
      update({ output: null, receipt: null, question: null, refusal: null, verification: null, search: null })
    },
  }
}

function passed(detail: string | null): CheckOutcome {
  return { status: 'passed', detail }
}

/**
 * The four checks when one that needs no node stopped them. The checks before
 * it passed, and the ones after it were not made.
 */
function stoppedBeforeTheNode(error: VerificationError, digest: Uint8Array): Verification {
  const failed: CheckOutcome = { status: 'failed', reason: error.message }
  const matches = passed(`SHA-256 ${toHex(digest)}`)
  switch (error.check) {
    case 'receipt':
      return { unreadable: error.message, checks: [NOT_MADE, NOT_MADE, NOT_MADE, NOT_MADE], proved: null }
    case 'digest':
      return { unreadable: null, checks: [failed, NOT_MADE, NOT_MADE, NOT_MADE], proved: null }
    case 'proof':
      return { unreadable: null, checks: [matches, failed, NOT_MADE, NOT_MADE], proved: null }
    case 'registry':
      return { unreadable: null, checks: [matches, passed(null), failed, NOT_MADE], proved: null }
    case 'record':
      // The anchorer of the receipt is not an address: there is no record to ask a node about.
      return { unreadable: null, checks: [matches, passed(null), passed(null), failed], proved: null }
  }
}
