import { describe, expect, it } from 'vitest'
import { concatBytes, equalBytes, fromHex, toHex } from './hex.ts'

describe('toHex', () => {
  it('writes bytes as lowercase hex with the 0x prefix, as a receipt does', () => {
    expect(toHex(new Uint8Array([0x00, 0x0f, 0xa0, 0xff]))).toBe('0x000fa0ff')
  })

  it('writes no bytes as the prefix alone', () => {
    expect(toHex(new Uint8Array())).toBe('0x')
  })
})

describe('fromHex', () => {
  it('reads hex in either case', () => {
    expect(fromHex('000fA0ff')).toEqual(new Uint8Array([0x00, 0x0f, 0xa0, 0xff]))
  })

  it('reads the empty string as no bytes', () => {
    expect(fromHex('')).toEqual(new Uint8Array())
  })

  it.each(['0', '0x00', 'zz', '00 ', ' 00', '0g'])('refuses %j, which is not whole bytes in hex', (text) => {
    expect(() => fromHex(text)).toThrow(TypeError)
  })
})

describe('concatBytes', () => {
  it('joins its parts in order', () => {
    expect(concatBytes(new Uint8Array([1]), new Uint8Array(), new Uint8Array([2, 3]))).toEqual(
      new Uint8Array([1, 2, 3]),
    )
  })
})

describe('equalBytes', () => {
  it('holds for the same bytes in two arrays', () => {
    expect(equalBytes(new Uint8Array([1, 2]), new Uint8Array([1, 2]))).toBe(true)
  })

  it('fails on one different byte', () => {
    expect(equalBytes(new Uint8Array([1, 2]), new Uint8Array([1, 3]))).toBe(false)
  })

  it('fails on another length', () => {
    expect(equalBytes(new Uint8Array([1, 2]), new Uint8Array([1, 2, 0]))).toBe(false)
  })
})
