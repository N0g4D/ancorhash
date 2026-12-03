import { mkdtempSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import path from 'node:path'
import { afterAll, beforeAll, describe, expect, it } from 'vitest'
import { SEPOLIA, fakeClock, fakeFetch, fakeNode, json, uint256 } from '../test/fakes.ts'
import { DIGEST, differences, receiptCases } from '../test/receipts.ts'
import { examples, pythonIsOnThePath, readBytes, runVerifier } from '../test/repository.ts'
import type { ScriptRun } from '../test/repository.ts'
import { notarizeDemo, receiptFileName, receiptText, waitForRecord } from './demo.ts'
import { VerificationError } from './errors.ts'
import { sha256OfFile } from './hash.ts'
import { fromHex, toHex } from './hex.ts'
import { checkReceipt, decodeReceipt } from './receipt.ts'
import type { Receipt } from './receipt.ts'

/**
 * The library against tools/verify_receipt.py, which is the reference: the
 * same receipts, good and altered, go through both, and the verdict must be
 * the same. The script runs without --rpc, so the comparison stops where the
 * chain begins: the file, the proof and the registry.
 *
 * Skipped when python3 is not on the PATH; the workflow checks that it is.
 */
const python = pythonIsOnThePath()

/** What the library says of a receipt: null when it passes. */
async function libraryRefusal(receipt: Uint8Array, digest: Uint8Array): Promise<string | null> {
  try {
    await checkReceipt(decodeReceipt(receipt), digest)
    return null
  } catch (error) {
    if (!(error instanceof VerificationError)) throw error
    return error.message
  }
}

/**
 * The reason of a refusal without what Python and JavaScript write in their
 * own way: the value that is quoted, the words of the JSON parser, "script"
 * and "page", and what each one suggests for a registry it does not know.
 */
function reasonOf(refusal: string): string {
  return refusal.replace(/^this (script|page) /, 'this verifier ').split(/: |, not /)[0]
}

/** The script ran to the end: it printed its verdict, and did not crash. */
function expectVerdict(run: ScriptRun) {
  if (run.exitCode === 0) {
    expect(run.lines.at(-1), run.stderr).toBe('OK')
  } else {
    expect(run.exitCode, run.stderr).toBe(1)
    expect(run.failure, run.stderr).not.toBeNull()
  }
}

describe.skipIf(!python)('the library and tools/verify_receipt.py', { timeout: 60_000 }, async () => {
  const cases = await receiptCases()
  const exceptions = await differences()
  let folder: string
  let files = 0

  /** A file of the test, named after what it holds; the number keeps two names from being one file. */
  function saved(name: string, content: Uint8Array): string {
    const file = path.join(folder, `${++files}-${name.replaceAll(/[^a-z0-9.]+/gi, '-')}`)
    writeFileSync(file, content)
    return file
  }

  /** Saves a receipt as a file and runs the script on it, with the digest in place of the output. */
  function script(name: string, receipt: Uint8Array, digest = DIGEST): Promise<ScriptRun> {
    return runVerifier(saved(`${name}.receipt.json`, receipt), '--digest', digest)
  }

  beforeAll(() => {
    folder = mkdtempSync(path.join(tmpdir(), 'ancorhash-web-'))
  })

  afterAll(() => {
    rmSync(folder, { recursive: true, force: true })
  })

  it.concurrent.each(cases)('agree on $name', async ({ name, bytes }) => {
    const run = await script(name, bytes)
    const refusal = await libraryRefusal(bytes, fromHex(DIGEST.slice(2)))

    expectVerdict(run)
    if (run.failure === null) {
      expect(refusal).toBeNull()
    } else {
      expect(refusal, `the script says: ${run.failure}`).not.toBeNull()
      expect(reasonOf(refusal!)).toBe(reasonOf(run.failure))
    }
  })

  it.concurrent.each(examples())('agree on $name and its output', async ({ receiptPath, outputPath }) => {
    const output = readBytes(outputPath)
    const receipt = readBytes(receiptPath)

    const run = await runVerifier(receiptPath, '--file', outputPath)
    const refusal = await libraryRefusal(receipt, await sha256OfFile(new Blob([output])))

    expect(run.exitCode, run.stderr).toBe(0)
    expect(refusal).toBeNull()
  })

  it.concurrent.each(examples())('agree on $name and its output with one byte changed', async ({ name, receiptPath, outputPath }) => {
    const changed = readBytes(outputPath)
    changed[0] ^= 0x01

    const run = await runVerifier(receiptPath, '--file', saved(`output of ${name}`, changed))
    const refusal = await libraryRefusal(readBytes(receiptPath), await sha256OfFile(new Blob([changed])))

    expect(run.failure).toBe('the file does not match the digest in the receipt')
    expect(refusal).toBe(run.failure)
  })

  it.concurrent.each(examples())('agree on $name with one byte changed', async ({ name, receiptPath, outputPath }) => {
    const receipt = readBytes(receiptPath)
    const digest = await sha256OfFile(new Blob([readBytes(outputPath)]))
    // The last hex digit of the root: another root, in a receipt that is still JSON.
    const root = new TextDecoder().decode(receipt).indexOf('"root": "0x') + '"root": "0x'.length + 63
    receipt[root] = receipt[root] === 0x30 ? 0x31 : 0x30

    const run = await script(`changed ${name}`, receipt, toHex(digest))
    const refusal = await libraryRefusal(receipt, digest)

    expect(run.failure).toBe('the proof does not lead to the root in the receipt')
    expect(refusal).toBe(run.failure)
  })

  // What the demo gives to download: the script must accept it as the page does.
  it('agree on the receipt the demo gives for a file, saved as the page saves it', async () => {
    const [{ receiptPath, outputPath }] = examples().filter(({ name }) => !name.includes('/run/'))
    const digest = await sha256OfFile(new Blob([readBytes(outputPath)]))
    const answer = { ...JSON.parse(new TextDecoder().decode(readBytes(receiptPath))), document_id: 'demo' }
    const pendingAnswer = { ...answer, status: 'pending', anchored_at: null, anchored_at_unix: null }
    const request = { digest, chainId: answer.chain_id, turnstileToken: 'token', fileName: 'a "file" — of the visitor.csv' }

    const recorded = await notarizeDemo('https://api.example', request, fakeFetch(json(answer)))
    const pending = await notarizeDemo('https://api.example', request, fakeFetch(json(pendingAnswer, 202)))
    const completed = await waitForRecord(pending.receipt, {
      ...fakeNode({ eth_chainId: [SEPOLIA], eth_call: [uint256(answer.anchored_at_unix)] }),
      clock: fakeClock(),
    })

    expect(completed.status).toBe('recorded')
    for (const receipt of [recorded.receipt, pending.receipt, (completed as { receipt: Receipt }).receipt]) {
      const text = new TextEncoder().encode(receiptText(receipt))
      const run = await runVerifier(saved(receiptFileName(request.fileName), text), '--file', outputPath)

      expect(run.exitCode, run.stderr).toBe(0)
      expect(run.lines).toEqual([
        'digest: matches the receipt',
        `proof: leads to root ${answer.root}`,
        `registry: AncorhashRegistry on chain ${answer.chain_id}`,
        'chain: not checked (pass --rpc to read the record)',
        'OK',
      ])
      expect(await libraryRefusal(text, digest)).toBeNull()
    }
  })

  // The exceptions: what the README of the web app says of numbers. Each side
  // is pinned, so that a change in either one shows up here.
  it.concurrent.each(exceptions)('differ, as documented, on $name', async ({ name, bytes, library, script: expected }) => {
    const run = await script(name, bytes)
    const refusal = await libraryRefusal(bytes, fromHex(DIGEST.slice(2)))

    expectVerdict(run)
    expect(run.failure).toBe(expected)
    if (library === null) {
      expect(refusal).toBeNull()
    } else if (library.exact) {
      expect(refusal).toBe(library.message)
    } else {
      expect(refusal?.startsWith(library.message), refusal ?? 'the library accepts it').toBe(true)
    }
  })
})
