/**
 * The checks of a verification, in the order they are made. `receipt` comes
 * before the four that the Verify page shows: it is a receipt that cannot be
 * read at all.
 */
export type Check = 'receipt' | 'digest' | 'proof' | 'registry' | 'record'

/**
 * Why a receipt does not verify. The message is the reason in the words of
 * tools/verify_receipt.py, where the script has them, and `check` is the check
 * that stopped: the ones before it passed, the ones after it were not made.
 */
export class VerificationError extends Error {
  readonly check: Check

  constructor(check: Check, message: string) {
    super(message)
    this.name = 'VerificationError'
    this.check = check
  }
}

/**
 * The node could not be asked, or what it answered cannot be read. Nothing
 * was learnt about the record: this says something about the node, not about
 * the receipt.
 */
export class NodeError extends VerificationError {
  constructor(message: string) {
    super('record', message)
    this.name = 'NodeError'
  }
}
