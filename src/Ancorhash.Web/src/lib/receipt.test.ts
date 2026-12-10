import { describe, expect, it } from 'vitest'
import { ANCHORER, DIGEST, REGISTRY, differences, receiptCases, validReceipt } from '../test/receipts.ts'
import type { Refusal } from '../test/receipts.ts'
import { FILE_THAT_PASSES_AS_A_NODE, RUN_OF_THREE, forgedReceipt, utf8 } from '../test/vectors.ts'
import { VerificationError } from './errors.ts'
import { sha256 } from './hash.ts'
import { fromHex, toHex } from './hex.ts'
import { checkReceipt, decodeReceipt, isoTime } from './receipt.ts'

const digest = fromHex(DIGEST.slice(2))

/** What the library says of a receipt as its file holds it: null when it passes. */
async function refusalOf(bytes: Uint8Array): Promise<{ check: string; message: string } | null> {
  try {
    await checkReceipt(decodeReceipt(bytes), digest)
    return null
  } catch (error) {
    if (!(error instanceof VerificationError)) throw error
    return { check: error.check, message: error.message }
  }
}

function expectRefusal(actual: { check: string; message: string } | null, expected: Refusal | null) {
  if (expected === null) {
    expect(actual).toBeNull()
  } else if (expected.exact) {
    expect(actual).toEqual({ check: expected.check, message: expected.message })
  } else {
    expect(actual?.check).toBe(expected.check)
    expect(actual?.message.startsWith(expected.message), actual?.message).toBe(true)
    expect(actual?.message.length).toBeGreaterThan(expected.message.length)
  }
}

describe('reading a receipt, as tools/verify_receipt.py reads it', async () => {
  const cases = await receiptCases()

  it.each(cases.filter(({ refusal }) => refusal === null))('accepts the receipt $name', async ({ bytes }) => {
    expect(await refusalOf(bytes)).toBeNull()
  })

  it.each(cases.filter(({ refusal }) => refusal !== null))('refuses $name', async ({ bytes, refusal }) => {
    expectRefusal(await refusalOf(bytes), refusal)
  })
})

describe('reading a receipt, where JSON.parse and Python read a number differently', async () => {
  it.each(await differences())('$name', async ({ bytes, library }) => {
    expectRefusal(await refusalOf(bytes), library)
  })
})

describe('checkReceipt', () => {
  it('returns what the check against the chain needs', async () => {
    const checked = await checkReceipt({ ...validReceipt(), anchored_at_unix: 1796120130 }, digest)

    expect(toHex(checked.digest)).toBe(DIGEST)
    expect(toHex(checked.root)).toBe(RUN_OF_THREE.root)
    expect(checked.deployment.chainId).toBe(11155111)
    expect(checked.deployment.registry).toBe(REGISTRY)
    expect(checked.anchorer).toBe(ANCHORER.toLowerCase())
    expect(checked.anchoredAtUnix).toBe(1796120130)
  })

  it('leaves the time as the receipt has it: it is read only against the chain', async () => {
    const pending = await checkReceipt({ ...validReceipt(), anchored_at_unix: null }, digest)
    const text = await checkReceipt({ ...validReceipt(), anchored_at_unix: 'soon' }, digest)
    const missing = await checkReceipt(validReceipt(), digest)

    expect(pending.anchoredAtUnix).toBeNull()
    expect(text.anchoredAtUnix).toBe('soon')
    expect(missing.anchoredAtUnix).toBeUndefined()
  })

  it('accepts the forged receipt of appendix D: offline its proof is sound', async () => {
    const claimed = await sha256(utf8(FILE_THAT_PASSES_AS_A_NODE.claimedContent))

    const checked = await checkReceipt(forgedReceipt(ANCHORER), claimed)

    expect(toHex(checked.root)).toBe(FILE_THAT_PASSES_AS_A_NODE.digest)
  })

  it('cuts a long value when it quotes it', async () => {
    const refusal = await checkReceipt({ ...validReceipt(), digest: 'z'.repeat(5000) }, digest).catch(
      (error: unknown) => error,
    )

    expect(refusal).toBeInstanceOf(VerificationError)
    expect((refusal as VerificationError).message).toBe(`digest is not 32 bytes in hex: "${'z'.repeat(99)}…`)
  })
})

describe('isoTime', () => {
  it('writes a time as the API does: in UTC, to the second, without milliseconds', () => {
    // The record of docs/examples/reconciliation.receipt.json.
    expect(isoTime(1796211372)).toBe('2026-12-02T11:36:12Z')
  })

  it('writes the first second of the epoch', () => {
    expect(isoTime(0)).toBe('1970-01-01T00:00:00Z')
  })
})
