import { describe, expect, it } from 'vitest'
import { MAX_RECEIPT_BYTES, handed, receiptOfTwo } from './files.ts'

describe('receiptOfTwo', () => {
  it.each([
    // The examples of docs/examples: an output and the receipt next to it.
    ['reconciliation.csv', 'reconciliation.receipt.json', 1],
    ['reconciliation.receipt.json', 'reconciliation.csv', 0],
    // In the run of the examples summary.json is an output.
    ['summary.json', 'summary.receipt.json', 1],
    ['summary.receipt.json', 'summary.json', 0],
    // What the demo saves: the name of the file, with .receipt.json after it.
    ['report.pdf', 'report.pdf.receipt.json', 1],
    ['summary.json', 'summary.json.receipt.json', 1],
    ['REPORT.PDF', 'REPORT.PDF.RECEIPT.JSON', 1],
  ] as const)('takes for the receipt, of %j and %j, the one whose name ends in .receipt.json', (first, second, receipt) => {
    expect(receiptOfTwo(first, second)).toBe(receipt)
  })

  it.each([
    ['invoice.pdf', 'invoice.json', 1],
    ['proof.json', 'invoice.pdf', 0],
    ['data.csv', 'receipt.json', 1],
    ['scan.png', 'Scan.JSON', 1],
  ] as const)('takes for the receipt, of %j and %j, the only .json when none ends in .receipt.json', (first, second, receipt) => {
    expect(receiptOfTwo(first, second)).toBe(receipt)
  })

  it.each([
    ['two .json files', 'summary.json', 'totals.json'],
    ['no .json file', 'invoice.pdf', 'invoice.csv'],
    ['two files that end in .receipt.json', 'a.receipt.json', 'b.receipt.json'],
    ['a receipt and the receipt of that receipt', 'a.receipt.json', 'a.receipt.json.receipt.json'],
    ['two files with no extension', 'README', 'LICENSE'],
    ['a name that only contains .receipt.json', 'a.receipt.json.bak', 'a.txt'],
  ])('cannot tell with %s', (_, first, second) => {
    expect(receiptOfTwo(first, second)).toBeNull()
  })
})

describe('handed', () => {
  const csv = { name: 'reconciliation.csv' }
  const receipt = { name: 'reconciliation.receipt.json' }

  it('takes one file for what the area it was given to is for, whatever its name', () => {
    expect(handed('output', [csv])).toEqual({ kind: 'output', file: csv })
    expect(handed('receipt', [receipt])).toEqual({ kind: 'receipt', file: receipt })
    // The receipt of a receipt is a file like any other: the visitor said which is which.
    expect(handed('output', [receipt])).toEqual({ kind: 'output', file: receipt })
    expect(handed('receipt', [csv])).toEqual({ kind: 'receipt', file: csv })
  })

  it.each(['output', 'receipt'] as const)('sorts two files by their names, whichever area they were given to (%s)', (slot) => {
    expect(handed(slot, [csv, receipt])).toEqual({ kind: 'both', output: csv, receipt })
    expect(handed(slot, [receipt, csv])).toEqual({ kind: 'both', output: csv, receipt })
  })

  it('asks which is the receipt when the names of two files do not tell', () => {
    const summary = { name: 'summary.json' }
    const totals = { name: 'totals.json' }

    expect(handed('output', [summary, totals])).toEqual({ kind: 'which', files: [summary, totals] })
  })

  it('takes nothing of three files or more', () => {
    expect(handed('output', [csv, receipt, { name: 'matched.csv' }])).toEqual({ kind: 'too-many', count: 3 })
  })

  it('takes nothing when there is nothing', () => {
    expect(handed('receipt', [])).toEqual({ kind: 'nothing' })
  })
})

describe('the largest receipt the page reads', () => {
  it('is 1 MB', () => {
    expect(MAX_RECEIPT_BYTES).toBe(1024 * 1024)
  })
})
