import { describe, expect, it } from 'vitest'
import { RUN_OF_THREE, TREE_OF_ONE, utf8 } from '../test/vectors.ts'
import { FileTooLargeError, MAX_FILE_BYTES, sha256, sha256OfFile } from './hash.ts'
import { toHex } from './hex.ts'

describe('sha256', () => {
  it('hashes bytes', async () => {
    expect(toHex(await sha256(utf8(TREE_OF_ONE.content)))).toBe(TREE_OF_ONE.digest)
  })

  it('hashes no bytes', async () => {
    expect(toHex(await sha256(new Uint8Array()))).toBe(
      '0xe3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855',
    )
  })
})

describe('sha256OfFile', () => {
  it('hashes the content of a file, whatever its name', async () => {
    const [, invoice] = RUN_OF_THREE.outputs
    const file = new File([invoice.content], 'another-name.pdf')

    expect(toHex(await sha256OfFile(file))).toBe(invoice.digest)
  })

  it('takes a file of exactly 100 MB', async () => {
    expect(MAX_FILE_BYTES).toBe(100 * 1024 * 1024)
    // The size is declared and the content is short: the test holds no 100 MB.
    const file = {
      size: MAX_FILE_BYTES,
      arrayBuffer: async () => utf8(TREE_OF_ONE.content).buffer,
    } as Blob

    expect(toHex(await sha256OfFile(file))).toBe(TREE_OF_ONE.digest)
  })

  it('refuses a file over 100 MB before reading it, and points to the script', async () => {
    let read = false
    const file = {
      size: MAX_FILE_BYTES + 1,
      arrayBuffer: async () => {
        read = true
        return new ArrayBuffer(0)
      },
    } as Blob

    const refusal = await sha256OfFile(file).catch((error: unknown) => error)

    expect(refusal).toBeInstanceOf(FileTooLargeError)
    expect((refusal as FileTooLargeError).message).toBe(
      'This file is larger than 100 MB. The page has to hold a whole file in memory to hash it, ' +
        'so it stops there: for a larger file use tools/verify_receipt.py.',
    )
    expect(read).toBe(false)
  })
})
