/**
 * SHA-256 with Web Crypto. A file is hashed where it is, in the browser: only
 * its digest ever leaves it.
 */

/**
 * The largest file the page hashes: 100 MB. Web Crypto has no way to hash a
 * file piece by piece, so the whole file has to be in memory at once.
 */
export const MAX_FILE_BYTES = 100 * 1024 * 1024

/** A file over {@link MAX_FILE_BYTES}: the page does not read it. */
export class FileTooLargeError extends Error {
  /** The size of the file, in bytes. */
  readonly size: number

  constructor(size: number) {
    super(
      'This file is larger than 100 MB. The page has to hold a whole file in memory to hash it, ' +
        'so it stops there: for a larger file use tools/verify_receipt.py.',
    )
    this.name = 'FileTooLargeError'
    this.size = size
  }
}

export async function sha256(data: Uint8Array): Promise<Uint8Array<ArrayBuffer>> {
  return new Uint8Array(await crypto.subtle.digest('SHA-256', data as Uint8Array<ArrayBuffer>))
}

/** The SHA-256 of a file. Over 100 MB it throws {@link FileTooLargeError} without reading the file. */
export async function sha256OfFile(file: Blob): Promise<Uint8Array<ArrayBuffer>> {
  if (file.size > MAX_FILE_BYTES) {
    throw new FileTooLargeError(file.size)
  }
  return sha256(new Uint8Array(await file.arrayBuffer()))
}
