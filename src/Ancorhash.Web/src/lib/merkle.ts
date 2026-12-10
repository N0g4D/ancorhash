/**
 * The Merkle tree of RFC 9162, section 2.1, with SHA-256: the tree every
 * Ancorhash record is the root of. The hash of a leaf is
 * SHA-256(0x00 || leaf), the hash of a node SHA-256(0x01 || left || right).
 */

import { VerificationError } from './errors.ts'
import { sha256 } from './hash.ts'
import { concatBytes } from './hex.ts'

const LEAF = new Uint8Array([0x00])
const NODE = new Uint8Array([0x01])

/**
 * The root a proof leads to, from a leaf and its audit path: the algorithm of
 * RFC 9162, section 2.1.3.2, as in tools/verify_receipt.py. The caller
 * compares the result with the root it expects.
 *
 * The index and the size are BigInt because the bitwise operators of
 * JavaScript work on 32 bits: on plain numbers a leaf past 2^32 would lose its
 * high bits, and its proof would lead somewhere else.
 */
export async function rootFromProof(
  leaf: Uint8Array,
  leafIndex: bigint,
  treeSize: bigint,
  auditPath: readonly Uint8Array[],
): Promise<Uint8Array<ArrayBuffer>> {
  if (leafIndex < 0n || leafIndex >= treeSize) {
    throw new VerificationError('proof', 'leaf_index is outside the tree')
  }
  let fn = leafIndex
  let sn = treeSize - 1n
  let node = await sha256(concatBytes(LEAF, leaf))
  for (const sibling of auditPath) {
    if (sn === 0n) {
      throw new VerificationError('proof', 'the audit path is too long for the tree')
    }
    if ((fn & 1n) === 1n || fn === sn) {
      node = await sha256(concatBytes(NODE, sibling, node))
      while ((fn & 1n) === 0n && fn !== 0n) {
        fn >>= 1n
        sn >>= 1n
      }
    } else {
      node = await sha256(concatBytes(NODE, node, sibling))
    }
    fn >>= 1n
    sn >>= 1n
  }
  if (sn !== 0n) {
    throw new VerificationError('proof', 'the audit path is too short for the tree')
  }
  return node
}

/**
 * The root of a run of one: SHA-256(0x00 || digest). It is what the registry
 * holds for an output recorded on its own, so a single output can be looked
 * up from the file alone, without its receipt.
 */
export function rootOfOne(digest: Uint8Array): Promise<Uint8Array<ArrayBuffer>> {
  return rootFromProof(digest, 0n, 1n, [])
}
