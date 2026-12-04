/**
 * The files a visitor hands to the Verify page, by choosing or by dropping
 * them: which one is the output and which one its receipt.
 */

/**
 * The largest file the page reads as a receipt: 1 MB. A receipt is a few
 * kilobytes, also for an output of a run of a thousand.
 */
export const MAX_RECEIPT_BYTES = 1024 * 1024

/** How the name of a receipt ends, in docs/examples and in what the demo saves. */
const RECEIPT_SUFFIX = '.receipt.json'

/**
 * Which of two files handed over together is the receipt, from their names:
 * the one that ends in `.receipt.json`, or, when neither does, the only
 * `.json`. An output can be a `.json` too, as summary.json in docs/examples,
 * so one `.json` next to a `.receipt.json` is an output.
 *
 * @returns the position of the receipt, or null when the names do not tell
 */
export function receiptOfTwo(first: string, second: string): 0 | 1 | null {
  const names = [first.toLowerCase(), second.toLowerCase()]
  for (const suffix of [RECEIPT_SUFFIX, '.json']) {
    const [isFirst, isSecond] = names.map((name) => name.endsWith(suffix))
    if (isFirst !== isSecond) return isFirst ? 0 : 1
    // Both end so: the names do not tell, and a weaker rule would only guess.
    if (isFirst) return null
  }
  return null
}

/** The two areas of the Verify page. */
export type Slot = 'output' | 'receipt'

/** What to do with the files that were handed over. */
export type Handed<F> =
  | { kind: 'nothing' }
  | { kind: 'output'; file: F }
  | { kind: 'receipt'; file: F }
  | { kind: 'both'; output: F; receipt: F }
  /** Two files whose names do not tell which is the receipt: the page asks. */
  | { kind: 'which'; files: readonly [F, F] }
  | { kind: 'too-many'; count: number }

/**
 * Sorts the files handed to one of the two areas. One file is what its area
 * is for, whatever its name: the visitor said which is which. Two files are
 * an output and its receipt, whichever area they landed on.
 */
export function handed<F extends { name: string }>(slot: Slot, files: readonly F[]): Handed<F> {
  if (files.length === 0) return { kind: 'nothing' }
  if (files.length === 1) return { kind: slot, file: files[0] }
  if (files.length > 2) return { kind: 'too-many', count: files.length }
  const [first, second] = files
  const receipt = receiptOfTwo(first.name, second.name)
  if (receipt === null) return { kind: 'which', files: [first, second] }
  return receipt === 0 ? { kind: 'both', output: second, receipt: first } : { kind: 'both', output: first, receipt: second }
}
