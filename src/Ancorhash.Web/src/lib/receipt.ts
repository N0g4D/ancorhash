/**
 * Reading a receipt, version 1 of the format of docs/receipts.md: the same
 * checks as tools/verify_receipt.py, which is the reference, in the same
 * order and with the same strictness. A reason given here is the reason the
 * script gives, in its words.
 */

import { deploymentOf } from './deployments.ts'
import type { Deployment } from './deployments.ts'
import { VerificationError } from './errors.ts'
import type { Check } from './errors.ts'
import { equalBytes, fromHex } from './hex.ts'
import { rootFromProof } from './merkle.ts'

export const RECEIPT_VERSION = 1
export const PROOF_ALGORITHM = 'rfc9162-sha256'

/**
 * A receipt, as the API writes it. This is the shape of one that has been
 * checked: a file a visitor hands over is `unknown` until {@link checkReceipt}
 * has read it.
 */
export interface Receipt {
  version: 1
  /** The name the client gave the output: a label, which proves nothing. */
  document_id: string
  digest: string
  proof: {
    algorithm: 'rfc9162-sha256'
    leaf_index: number
    tree_size: number
    audit_path: string[]
  }
  root: string
  chain_id: number
  registry: string
  anchorer: string
  /** ISO 8601 in UTC, to the second. Null while the transaction is pending. */
  anchored_at: string | null
  /** The same time in Unix seconds, as anchoredAt returns it. */
  anchored_at_unix: number | null
  /** Null when the record was already there. */
  tx_hash: string | null
  explorer_url: string | null
}

/** What the first three checks leave for the fourth, the one against the chain. */
export interface CheckedReceipt {
  /** The SHA-256 of the output: a leaf of the tree. */
  digest: Uint8Array
  /** The root the proof leads to: the value the registry holds. */
  root: Uint8Array
  /** Where AncorhashRegistry is on the receipt's chain, as the site knows it. */
  deployment: Deployment
  /** The address the record is under: 0x and lowercase hex. */
  anchorer: string
  /**
   * `anchored_at_unix` as the receipt has it, not yet looked at: like the
   * script, the library reads it only when it has the time of the record to
   * compare it with. A receipt issued while its transaction was pending has
   * none.
   */
  anchoredAtUnix: unknown
}

/**
 * The content of a receipt file. It must be UTF-8, with or without a byte
 * order mark, and JSON.
 *
 * The JSON is read with JSON.parse, the script reads it with the json module
 * of Python, and the two do not read every number alike: the README of the
 * web app lists the differences.
 */
export function decodeReceipt(bytes: Uint8Array): unknown {
  let text: string
  try {
    text = new TextDecoder('utf-8', { fatal: true }).decode(bytes)
  } catch {
    throw new VerificationError('receipt', 'the receipt is not UTF-8 text')
  }
  try {
    return JSON.parse(text)
  } catch (error) {
    throw new VerificationError('receipt', `the receipt is not valid JSON: ${(error as Error).message}`)
  }
}

/**
 * The checks that need no chain: the version, the file against the digest,
 * the proof against the root, the registry against the one the site knows,
 * and the form of the anchorer. It throws a {@link VerificationError} at the
 * first one that fails.
 *
 * @param receipt what {@link decodeReceipt} returned
 * @param digest the SHA-256 of the output
 */
export async function checkReceipt(receipt: unknown, digest: Uint8Array): Promise<CheckedReceipt> {
  const version = field('receipt', receipt, 'version')
  if (version !== RECEIPT_VERSION) {
    throw new VerificationError(
      'receipt',
      `this page reads receipts of version ${RECEIPT_VERSION}, not ${show(version)}`,
    )
  }

  if (!equalBytes(digest, parseBytes32('digest', field('digest', receipt, 'digest'), 'digest'))) {
    throw new VerificationError('digest', 'the file does not match the digest in the receipt')
  }

  const root = await checkProof(receipt, digest)
  const deployment = checkRegistry(receipt)
  const anchorer = parseAddress('record', field('record', receipt, 'anchorer'), 'anchorer')
  return { digest, root, deployment, anchorer, anchoredAtUnix: get(receipt, 'anchored_at_unix') }
}

/** The root the proof leads to, which must be the root of the receipt. */
async function checkProof(receipt: unknown, digest: Uint8Array): Promise<Uint8Array> {
  const proof = get(receipt, 'proof')
  if (!isObject(proof)) {
    throw new VerificationError('proof', 'the receipt has no proof')
  }
  if (proof.algorithm !== PROOF_ALGORITHM) {
    throw new VerificationError('proof', `unknown proof algorithm: ${show(proof.algorithm)}`)
  }
  const auditPath = proof.audit_path
  if (!Array.isArray(auditPath)) {
    throw new VerificationError('proof', 'the proof has no audit_path list')
  }
  const leafIndex = parseInteger('proof', field('proof', proof, 'leaf_index'), 'leaf_index')
  const treeSize = parseInteger('proof', field('proof', proof, 'tree_size'), 'tree_size')
  const path = auditPath.map((node) => parseBytes32('proof', node, 'an audit_path element'))
  const root = await rootFromProof(digest, BigInt(leafIndex), BigInt(treeSize), path)
  if (!equalBytes(root, parseBytes32('proof', field('proof', receipt, 'root'), 'root'))) {
    throw new VerificationError('proof', 'the proof does not lead to the root in the receipt')
  }
  return root
}

/** The deployment on the receipt's chain, whose registry the receipt must name. */
function checkRegistry(receipt: unknown): Deployment {
  const chainId = parseInteger('registry', field('registry', receipt, 'chain_id'), 'chain_id')
  const registry = parseAddress('registry', field('registry', receipt, 'registry'), 'registry')
  const deployment = deploymentOf(chainId)
  if (deployment === undefined) {
    throw new VerificationError(
      'registry',
      `this page knows no AncorhashRegistry on chain ${chainId}: ` +
        'for a deployment of your own, use tools/verify_receipt.py with --registry',
    )
  }
  const known = deployment.registry.toLowerCase()
  if (registry !== known) {
    throw new VerificationError(
      'registry',
      `the receipt names the registry ${registry}, but AncorhashRegistry on chain ${chainId} is ${known}`,
    )
  }
  return deployment
}

/**
 * A time as the API writes `anchored_at`: ISO 8601 in UTC, to the second as
 * the time of a block, without milliseconds.
 */
export function isoTime(unixSeconds: number): string {
  return new Date(unixSeconds * 1000).toISOString().replace('.000Z', 'Z')
}

const BYTES32 = /^(?:0x)?([0-9a-fA-F]{64})$/
const ADDRESS = /^(?:0x)?([0-9a-fA-F]{40})$/

/** A hash as a receipt writes it: 32 bytes in hex, in either case, with or without the 0x prefix. */
export function parseBytes32(check: Check, value: unknown, name: string): Uint8Array {
  const match = typeof value === 'string' ? BYTES32.exec(value) : null
  if (match === null) {
    throw new VerificationError(check, `${name} is not 32 bytes in hex: ${show(value)}`)
  }
  return fromHex(match[1])
}

function parseAddress(check: Check, value: unknown, name: string): string {
  const match = typeof value === 'string' ? ADDRESS.exec(value) : null
  if (match === null) {
    throw new VerificationError(check, `${name} is not an address: ${show(value)}`)
  }
  return '0x' + match[1].toLowerCase()
}

/**
 * A JSON number that is an integer. JSON.parse reads every number as a
 * double, which holds an integer exactly only up to 2^53: past that the
 * library would be checking another number than the one in the file, so it
 * refuses.
 */
export function parseInteger(check: Check, value: unknown, name: string): number {
  if (typeof value !== 'number' || !Number.isInteger(value)) {
    throw new VerificationError(check, `${name} is not an integer: ${show(value)}`)
  }
  if (!Number.isSafeInteger(value)) {
    throw new VerificationError(
      check,
      `${name} is a number this page cannot read exactly: for a receipt like this use tools/verify_receipt.py`,
    )
  }
  return value
}

function field(check: Check, container: unknown, name: string): unknown {
  const value = get(container, name)
  if (value === undefined || value === null) {
    throw new VerificationError(check, `the receipt has no '${name}' field`)
  }
  return value
}

function get(container: unknown, name: string): unknown {
  return isObject(container) ? container[name] : undefined
}

function isObject(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

const LONGEST_QUOTE = 100

/** A value as a message quotes it: as JSON, cut when it is long. */
export function show(value: unknown): string {
  const text = typeof value === 'number' ? String(value) : (JSON.stringify(value) ?? 'null')
  return text.length > LONGEST_QUOTE ? `${text.slice(0, LONGEST_QUOTE)}…` : text
}
