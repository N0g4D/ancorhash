/**
 * Reading the chain: eth_chainId and an eth_call of anchoredAt, as JSON-RPC
 * over fetch, with no library for Ethereum. The node is the one thing a
 * verification has to trust for what the chain says.
 */

import { NodeError, VerificationError } from './errors.ts'
import { toHex } from './hex.ts'
import { parseInteger, show } from './receipt.ts'
import type { CheckedReceipt } from './receipt.ts'
import { isTimeout, timeoutSignal } from './timeout.ts'
import { isHttpUrl } from './url.ts'

/** First four bytes of keccak256("anchoredAt(bytes32,address)"). */
const ANCHORED_AT_SELECTOR = '217a828a'

/** How long a node has to answer a call: 30 seconds, as in the script. */
export const NODE_TIMEOUT_MS = 30_000

/** 9999-12-31T23:59:59Z, the last time the script can write. */
const LAST_TIME = 253402300799n

/** A number as JSON-RPC returns it: hex with the 0x prefix. */
const QUANTITY = /^0x[0-9a-fA-F]+$/

const ADDRESS = /^0x[0-9a-fA-F]{40}$/

export interface NodeOptions {
  /**
   * The fetch of the page: the library has none of its own. It is called as
   * a function, never as a method of this object, so `window.fetch` can be
   * passed as it is.
   */
  fetch: typeof fetch
  /** Lets the page give up a call, for instance when the visitor chooses another file. */
  signal?: AbortSignal
}

/** What a record is found by: the registry, the root and the address it is under. */
export interface RecordKey {
  /** An address: 0x and 40 hex digits, in either case. */
  registry: string
  /** 32 bytes. */
  root: Uint8Array
  /** An address, as the registry. */
  anchorer: string
}

/** The chain a node serves: its EIP-155 chain id. */
export async function servedChain(nodeUrl: string, options: NodeOptions): Promise<bigint> {
  return quantity(await call(nodeUrl, 'eth_chainId', [], options), 'eth_chainId')
}

/** Stops with a {@link NodeError} unless the node serves the chain of the receipt. */
export async function checkChain(nodeUrl: string, chainId: number, options: NodeOptions): Promise<void> {
  const served = await servedChain(nodeUrl, options)
  if (served !== BigInt(chainId)) {
    throw new NodeError(`the node serves chain ${served}, the receipt is for chain ${chainId}`)
  }
}

/**
 * anchoredAt(root, anchorer) on the registry: the time of the record in Unix
 * seconds, or zero when there is none. It is a uint256, so a BigInt.
 */
export async function anchoredAt(nodeUrl: string, key: RecordKey, options: NodeOptions): Promise<bigint> {
  if (key.root.length !== 32 || !ADDRESS.test(key.registry) || !ADDRESS.test(key.anchorer)) {
    // In another form the call would be about another record, and the answer "no record".
    throw new TypeError('a record is found by a registry, a root of 32 bytes and an anchorer')
  }
  const anchorer = key.anchorer.slice(2).toLowerCase().padStart(64, '0')
  const data = `0x${ANCHORED_AT_SELECTOR}${toHex(key.root).slice(2)}${anchorer}`
  const result = await call(nodeUrl, 'eth_call', [{ to: key.registry, data }, 'latest'], options)
  if (result === null || result === '' || result === '0x') {
    // What a node answers when the address holds no contract.
    throw new NodeError(`there is no registry at ${key.registry} on this chain`)
  }
  return quantity(result, 'eth_call')
}

/** The time of a record as a number of seconds, when it is a time at all. */
export function timeOfRecord(timestamp: bigint): number {
  if (timestamp > LAST_TIME) {
    throw new VerificationError('record', `the registry answered ${timestamp}, which is not a time`)
  }
  return Number(timestamp)
}

/**
 * The fourth check: the registry holds a record of the root under the
 * receipt's anchorer, at the receipt's time. It returns the time of the
 * record, in Unix seconds, as the chain has it.
 *
 * A {@link NodeError} means that the node gave nothing to go on. Any other
 * {@link VerificationError} is the answer of the node: the check failed.
 *
 * @param checked what {@link checkReceipt} returned for the receipt
 * @param nodeUrl the JSON-RPC URL of a node of the receipt's chain
 */
export async function checkRecord(checked: CheckedReceipt, nodeUrl: string, options: NodeOptions): Promise<number> {
  const { chainId, registry } = checked.deployment
  await checkChain(nodeUrl, chainId, options)
  const key = { registry: registry.toLowerCase(), root: checked.root, anchorer: checked.anchorer }
  const timestamp = await anchoredAt(nodeUrl, key, options)
  if (timestamp === 0n) {
    throw new VerificationError('record', 'the registry has no record of it under this anchorer')
  }
  // A receipt issued while its transaction was pending has no time yet.
  const expected = checked.anchoredAtUnix
  if (
    expected !== undefined &&
    expected !== null &&
    BigInt(parseInteger('record', expected, 'anchored_at_unix')) !== timestamp
  ) {
    throw new VerificationError('record', `the registry records ${timestamp}, the receipt says ${expected}`)
  }
  return timeOfRecord(timestamp)
}

async function call(nodeUrl: string, method: string, params: unknown[], options: NodeOptions): Promise<unknown> {
  if (!isHttpUrl(nodeUrl)) {
    throw new NodeError('the node must be an http or https URL')
  }
  // In a browser, fetch called as a method of another object is an "Illegal invocation".
  const { fetch, signal } = options
  let reply: unknown
  try {
    const response = await fetch(nodeUrl, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ jsonrpc: '2.0', id: 1, method, params }),
      signal: timeoutSignal(NODE_TIMEOUT_MS, signal),
    })
    if (!response.ok) {
      throw new Error(`HTTP ${response.status}`)
    }
    reply = await response.json()
  } catch (error) {
    if (signal?.aborted) throw error
    const why = isTimeout(error) ? `no answer in ${NODE_TIMEOUT_MS / 1000} seconds` : (error as Error).message
    throw new NodeError(`the node did not answer ${method}: ${why}`)
  }
  if (!isObject(reply) || !Object.hasOwn(reply, 'result')) {
    throw new NodeError(`${method} failed: ${show(isObject(reply) ? reply.error : reply)}`)
  }
  return reply.result
}

function quantity(result: unknown, method: string): bigint {
  if (typeof result !== 'string' || !QUANTITY.test(result)) {
    throw new NodeError(`${method} returned ${show(result)}, not a number`)
  }
  return BigInt(result)
}

function isObject(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}
