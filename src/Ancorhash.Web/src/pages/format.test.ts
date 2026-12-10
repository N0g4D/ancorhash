import { describe, expect, it } from 'vitest'
import { fileSize, localTime, utcTime } from './format.ts'

/** The record of docs/examples/reconciliation.receipt.json: 2026-12-02T11:36:12Z. */
const RECORDED_AT = 1796211372

describe('fileSize', () => {
  it.each([
    [0, '0 bytes'],
    [1, '1 byte'],
    [174, '174 bytes'],
    [1023, '1023 bytes'],
    [1024, '1.0 KB'],
    [1536, '1.5 KB'],
    [1024 * 1024, '1.0 MB'],
    [100 * 1024 * 1024, '100.0 MB'],
    [5 * 1024 * 1024 * 1024, '5.0 GB'],
    [3000 * 1024 * 1024 * 1024, '3000.0 GB'],
  ])('writes %i bytes as %j', (bytes, written) => {
    expect(fileSize(bytes)).toBe(written)
  })

  // 100 MB is the limit of the page: a file it refuses must not read as "100.0 MB".
  it('never rounds a size down to the limit it is over', () => {
    expect(fileSize(100 * 1024 * 1024 + 1)).toBe('100.1 MB')
    expect(fileSize(1024 * 1024 + 1)).toBe('1.1 MB')
    expect(fileSize(1025)).toBe('1.1 KB')
  })
})

describe('utcTime', () => {
  it('writes the time of a record in UTC, with the month in words', () => {
    expect(utcTime(RECORDED_AT)).toBe('2 December 2026, 11:36:12 UTC')
  })

  it('writes the hours, the minutes and the seconds with two digits', () => {
    expect(utcTime(0)).toBe('1 January 1970, 00:00:00 UTC')
    expect(utcTime(1782965045)).toBe('2 July 2026, 04:04:05 UTC')
  })
})

describe('localTime', () => {
  it.each([
    [60, '2 December 2026, 12:36:12 UTC+1'],
    [-300, '2 December 2026, 06:36:12 UTC-5'],
    [330, '2 December 2026, 17:06:12 UTC+5:30'],
    [-210, '2 December 2026, 08:06:12 UTC-3:30'],
    [0, '2 December 2026, 11:36:12 UTC+0'],
  ])('writes the same time on a clock %i minutes ahead of UTC', (minutes, written) => {
    expect(localTime(RECORDED_AT, minutes)).toBe(written)
  })

  it('moves to the day of that clock', () => {
    expect(localTime(RECORDED_AT, 13 * 60)).toBe('3 December 2026, 00:36:12 UTC+13')
    expect(localTime(RECORDED_AT, -12 * 60)).toBe('1 December 2026, 23:36:12 UTC-12')
  })

  it('reads the clock of the visitor when it is given none', () => {
    const minutes = -new Date(RECORDED_AT * 1000).getTimezoneOffset()

    expect(localTime(RECORDED_AT)).toBe(localTime(RECORDED_AT, minutes))
  })
})
