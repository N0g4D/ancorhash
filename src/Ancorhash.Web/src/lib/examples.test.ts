import { describe, expect, it } from 'vitest'
import { examples, readBytes } from '../test/repository.ts'
import { knownAnchorer } from './deployments.ts'
import { VerificationError } from './errors.ts'
import { sha256OfFile } from './hash.ts'
import { toHex } from './hex.ts'
import { checkReceipt, decodeReceipt } from './receipt.ts'

/**
 * The examples of docs/examples, the ones "Verify it yourself" shows in the
 * README: each receipt must go on verifying against its output. Offline, as
 * the test of the backend does with tools/verify_receipt.py: the file, the
 * proof and the registry, without reading the record from Sepolia.
 */
describe('the examples of docs/examples', () => {
  const all = examples()

  it('are at least a single output and a run of three', () => {
    expect(all.length).toBeGreaterThanOrEqual(4)
  })

  it.each(all)('$name verifies against its output, offline', async ({ receiptPath, outputPath }) => {
    const digest = await sha256OfFile(new Blob([readBytes(outputPath)]))

    const checked = await checkReceipt(decodeReceipt(readBytes(receiptPath)), digest)

    expect(checked.deployment.name).toBe('Ethereum Sepolia')
    expect(knownAnchorer(checked.anchorer)?.name).toBe('the relayer of the Ancorhash demo')
  })

  it.each(all)('$name does not verify against its output with one byte more', async ({ receiptPath, outputPath }) => {
    const digest = await sha256OfFile(new Blob([readBytes(outputPath), '\n']))

    const refusal = await checkReceipt(decodeReceipt(readBytes(receiptPath)), digest).catch((error: unknown) => error)

    expect(refusal).toBeInstanceOf(VerificationError)
    expect((refusal as VerificationError).check).toBe('digest')
    expect((refusal as VerificationError).message).toBe('the file does not match the digest in the receipt')
  })

  it('has a run whose three receipts lead to the same root', async () => {
    const run = all.filter(({ name }) => name.includes('/run/'))
    const roots = new Set<string>()
    for (const { receiptPath, outputPath } of run) {
      const digest = await sha256OfFile(new Blob([readBytes(outputPath)]))
      roots.add(toHex((await checkReceipt(decodeReceipt(readBytes(receiptPath)), digest)).root))
    }

    expect(run).toHaveLength(3)
    expect([...roots]).toEqual(['0x8daa911e4e145d7e020e1bdc2085c6752ca1dbb00ba4a959b920627b78445eb2'])
  })
})
