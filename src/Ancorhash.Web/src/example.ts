/**
 * The sample of the Verify page: an output of docs/examples and its receipt,
 * taken from there by the build and never copied into the web app. The page
 * fetches them as bytes, since a digest is of the bytes: read as text and
 * written again, a file may not be the same file.
 *
 * `no-inline` keeps them files of the site: without it a file this small
 * would become a data URL inside the script.
 */

import outputUrl from '../../../docs/examples/reconciliation.csv?url&no-inline'
import receiptUrl from '../../../docs/examples/reconciliation.receipt.json?url&no-inline'

export const EXAMPLE = {
  output: { name: 'reconciliation.csv', url: outputUrl },
  receipt: { name: 'reconciliation.receipt.json', url: receiptUrl },
}
