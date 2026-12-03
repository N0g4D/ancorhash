/** Bytes as lowercase hex with the 0x prefix: the form of every hash in a receipt. */
export function toHex(bytes: Uint8Array): string {
  let hex = '0x'
  for (const byte of bytes) {
    hex += byte.toString(16).padStart(2, '0')
  }
  return hex
}

const WHOLE_BYTES = /^(?:[0-9a-fA-F]{2})*$/

/** The bytes of a hex string, in either case and without the 0x prefix. */
export function fromHex(hex: string): Uint8Array<ArrayBuffer> {
  if (!WHOLE_BYTES.test(hex)) {
    throw new TypeError(`not whole bytes in hex: ${JSON.stringify(hex)}`)
  }
  const bytes = new Uint8Array(hex.length / 2)
  for (let i = 0; i < bytes.length; i++) {
    bytes[i] = Number.parseInt(hex.slice(2 * i, 2 * i + 2), 16)
  }
  return bytes
}

export function concatBytes(...parts: Uint8Array[]): Uint8Array<ArrayBuffer> {
  const joined = new Uint8Array(parts.reduce((length, part) => length + part.length, 0))
  let offset = 0
  for (const part of parts) {
    joined.set(part, offset)
    offset += part.length
  }
  return joined
}

export function equalBytes(a: Uint8Array, b: Uint8Array): boolean {
  return a.length === b.length && a.every((byte, i) => byte === b[i])
}
