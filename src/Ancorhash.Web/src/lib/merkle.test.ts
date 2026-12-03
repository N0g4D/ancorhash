import { describe, expect, it } from 'vitest'
import {
  FILE_THAT_PASSES_AS_A_NODE,
  RFC_LEAVES,
  RFC_ROOTS,
  RUN_OF_THREE,
  TREE_OF_ONE,
  forgedReceipt,
  utf8,
} from '../test/vectors.ts'
import { VerificationError } from './errors.ts'
import { sha256 } from './hash.ts'
import { concatBytes, fromHex, toHex } from './hex.ts'
import { rootFromProof, rootOfOne } from './merkle.ts'

const LEAF = new Uint8Array([0x00])
const NODE = new Uint8Array([0x01])

/** The largest power of two smaller than n, for n > 1. */
function split(n: number): number {
  let k = 1
  while (2 * k < n) k *= 2
  return k
}

/**
 * The Merkle Tree Hash of RFC 9162, section 2.1.1, written from its recursive
 * definition: the tree of the tests, which shares nothing with the verification
 * algorithm of section 2.1.3.2 that the library implements.
 */
async function treeHash(leaves: Uint8Array[]): Promise<Uint8Array> {
  if (leaves.length === 1) return sha256(concatBytes(LEAF, leaves[0]))
  const k = split(leaves.length)
  return sha256(concatBytes(NODE, await treeHash(leaves.slice(0, k)), await treeHash(leaves.slice(k))))
}

/** The audit path of a leaf: PATH of RFC 9162, section 2.1.3.1. */
async function auditPath(index: number, leaves: Uint8Array[]): Promise<Uint8Array[]> {
  if (leaves.length === 1) return []
  const k = split(leaves.length)
  return index < k
    ? [...(await auditPath(index, leaves.slice(0, k))), await treeHash(leaves.slice(k))]
    : [...(await auditPath(index - k, leaves.slice(k))), await treeHash(leaves.slice(0, k))]
}

/** Every leaf of every tree of appendix A, with its proof and the root of its tree. */
async function rfcProofs() {
  const proofs = []
  for (let size = 1; size <= RFC_LEAVES.length; size++) {
    const leaves = RFC_LEAVES.slice(0, size).map(fromHex)
    for (let index = 0; index < size; index++) {
      proofs.push({
        name: `leaf ${index} of ${size}`,
        leaf: leaves[index],
        index: BigInt(index),
        size: BigInt(size),
        path: await auditPath(index, leaves),
        root: RFC_ROOTS[size - 1],
      })
    }
  }
  return proofs
}

/** The root a proof leads to, or the reason why it leads nowhere. */
async function rootOrRefusal(...proof: Parameters<typeof rootFromProof>): Promise<string> {
  try {
    return toHex(await rootFromProof(...proof))
  } catch (error) {
    if (error instanceof VerificationError && error.check === 'proof') return error.message
    throw error
  }
}

describe('rootFromProof, on the RFC test leaves of appendix A', () => {
  it.each([1, 2, 3, 4, 5, 6, 7, 8])('the tree of the tests has the root of the appendix with %i leaves', async (size) => {
    const leaves = RFC_LEAVES.slice(0, size).map(fromHex)

    expect(toHex(await treeHash(leaves))).toBe(RFC_ROOTS[size - 1])
  })

  it('leads from every leaf of every tree to the root of the appendix', async () => {
    const proofs = await rfcProofs()

    expect(proofs).toHaveLength(36)
    for (const { name, leaf, index, size, path, root } of proofs) {
      expect(toHex(await rootFromProof(leaf, index, size, path)), name).toBe(root)
    }
  })

  it('leads elsewhere with one byte of the audit path changed', async () => {
    for (const { name, leaf, index, size, path, root } of await rfcProofs()) {
      for (let element = 0; element < path.length; element++) {
        const changed = path.map((node) => node.slice())
        changed[element][31] ^= 0x01

        const reached = toHex(await rootFromProof(leaf, index, size, changed))

        expect(reached, `${name}, element ${element}`).not.toBe(root)
      }
    }
  })

  it('does not lead to the root from another leaf_index', async () => {
    for (const { name, leaf, index, size, path, root } of await rfcProofs()) {
      for (let other = 0n; other < size; other++) {
        if (other === index) continue

        expect(await rootOrRefusal(leaf, other, size, path), `${name} as leaf ${other}`).not.toBe(root)
      }
    }
  })

  it('refuses a path with one element more: it is too long for the tree', async () => {
    for (const { name, leaf, index, size, path } of await rfcProofs()) {
      const longer = [...path, new Uint8Array(32)]

      expect(await rootOrRefusal(leaf, index, size, longer), name).toBe('the audit path is too long for the tree')
    }
  })

  it('refuses a path with one element less: it is too short for the tree', async () => {
    for (const { name, leaf, index, size, path } of await rfcProofs()) {
      if (path.length === 0) continue

      expect(await rootOrRefusal(leaf, index, size, path.slice(0, -1)), name).toBe(
        'the audit path is too short for the tree',
      )
    }
  })

  it('refuses a tree_size that changes the shape of the path of the leaf', async () => {
    const leaves = RFC_LEAVES.slice(0, 3).map(fromHex)
    const path = await auditPath(0, leaves)

    // Leaf 0 has one element to meet in a tree of 2 leaves, two in a tree of 3 or 4, three in a tree of 5.
    expect(await rootOrRefusal(leaves[0], 0n, 2n, path)).toBe('the audit path is too long for the tree')
    expect(await rootOrRefusal(leaves[0], 0n, 5n, path)).toBe('the audit path is too short for the tree')
  })

  it('keeps a proof valid with another tree_size that gives the leaf a path of the same shape', async () => {
    const leaves = RFC_LEAVES.slice(0, 5).map(fromHex)
    const path = await auditPath(0, leaves)

    // The root does not commit to the size of the tree: the algorithm reads it only for the shape.
    for (const size of [5n, 6n, 7n, 8n]) {
      expect(toHex(await rootFromProof(leaves[0], 0n, size, path)), `tree_size ${size}`).toBe(RFC_ROOTS[4])
    }
  })

  it('refuses a leaf_index that is not in the tree', async () => {
    const leaf = fromHex(RFC_LEAVES[1])

    expect(await rootOrRefusal(leaf, 3n, 3n, [])).toBe('leaf_index is outside the tree')
    expect(await rootOrRefusal(leaf, 4n, 3n, [])).toBe('leaf_index is outside the tree')
    expect(await rootOrRefusal(leaf, -1n, 3n, [])).toBe('leaf_index is outside the tree')
    expect(await rootOrRefusal(leaf, 0n, 0n, [])).toBe('leaf_index is outside the tree')
    expect(await rootOrRefusal(leaf, 0n, -1n, [])).toBe('leaf_index is outside the tree')
  })
})

describe('rootFromProof, on the run of three outputs of appendix B', () => {
  it.each(RUN_OF_THREE.outputs)('leads from $content to the root of the run', async (output) => {
    expect(toHex(await sha256(utf8(output.content)))).toBe(output.digest)

    const root = await rootFromProof(
      fromHex(output.digest.slice(2)),
      BigInt(output.leafIndex),
      BigInt(RUN_OF_THREE.treeSize),
      output.auditPath.map((node) => fromHex(node.slice(2))),
    )

    expect(toHex(root)).toBe(RUN_OF_THREE.root)
  })

  it('does not lead to the root with the proof of another output of the run', async () => {
    const [first, second] = RUN_OF_THREE.outputs

    const root = await rootFromProof(
      fromHex(first.digest.slice(2)),
      BigInt(second.leafIndex),
      BigInt(RUN_OF_THREE.treeSize),
      second.auditPath.map((node) => fromHex(node.slice(2))),
    )

    expect(toHex(root)).not.toBe(RUN_OF_THREE.root)
  })
})

describe('rootOfOne, on the tree of one digest of appendix C', () => {
  it('is the hash of the digest as a leaf', async () => {
    const digest = await sha256(utf8(TREE_OF_ONE.content))

    expect(toHex(digest)).toBe(TREE_OF_ONE.digest)
    expect(toHex(await rootOfOne(digest))).toBe(TREE_OF_ONE.root)
  })

  it('is where the proof of a tree of one leaf leads: index 0, size 1, an empty path', async () => {
    const digest = fromHex(TREE_OF_ONE.digest.slice(2))

    expect(toHex(await rootFromProof(digest, 0n, 1n, []))).toBe(TREE_OF_ONE.root)
  })
})

describe('the file that passes as a node, appendix D', () => {
  const crafted = fromHex(FILE_THAT_PASSES_AS_A_NODE.contentHex)

  it('has for SHA-256 the root of the tree of two digests', async () => {
    expect(crafted).toHaveLength(65)
    expect(toHex(await sha256(crafted))).toBe(FILE_THAT_PASSES_AS_A_NODE.digest)
  })

  it('makes the proof of the forged receipt sound: only the chain can tell', async () => {
    const forged = forgedReceipt('0x70997970C51812dc3A010C7d01b50e0d17dc79C8')

    const root = await rootFromProof(
      await sha256(utf8(FILE_THAT_PASSES_AS_A_NODE.claimedContent)),
      BigInt(forged.proof.leaf_index),
      BigInt(forged.proof.tree_size),
      forged.proof.audit_path.map((node) => fromHex(node.slice(2))),
    )

    expect(toHex(root)).toBe(FILE_THAT_PASSES_AS_A_NODE.digest)
  })

  it('is recorded as a run of one, under another root than the forged one', async () => {
    const root = await rootOfOne(await sha256(crafted))

    expect(toHex(root)).toBe(FILE_THAT_PASSES_AS_A_NODE.rootOfOne)
    expect(toHex(root)).not.toBe(FILE_THAT_PASSES_AS_A_NODE.digest)
  })
})

describe('rootFromProof, beyond 32 bits', () => {
  // In JavaScript the bitwise operators work on 32 bits: on plain numbers this
  // index would lose its high bit, and a valid proof would be refused.
  it('follows the path of a leaf whose index does not fit in 32 bits', async () => {
    const leaf = utf8('the last leaf of a very large tree')
    const sibling = new Uint8Array(32).fill(0xaa)
    const leftSubtree = new Uint8Array(32).fill(0xbb)

    const root = await rootFromProof(leaf, 2n ** 32n + 1n, 2n ** 32n + 2n, [sibling, leftSubtree])

    const pair = await sha256(concatBytes(NODE, sibling, await sha256(concatBytes(LEAF, leaf))))
    expect(toHex(root)).toBe(toHex(await sha256(concatBytes(NODE, leftSubtree, pair))))
  })
})
