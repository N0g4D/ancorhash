/**
 * Receipts, good and altered, with the verdict the library must give on each.
 * The unit tests of the library read the verdicts from here, and the
 * differential test runs the same receipts through tools/verify_receipt.py:
 * a reason written here is also the reason of the script.
 */

import type { Check } from '../lib/errors.ts'
import { fromHex, toHex } from '../lib/hex.ts'
import { rootFromProof } from '../lib/merkle.ts'
import { RUN_OF_THREE, utf8 } from './vectors.ts'

export const REGISTRY = '0x929673BD5629c84453aA1d2d733aA31836E62fCE'

/** A test account of anvil: the placeholder of the worked example in docs/receipts.md. */
export const ANCHORER = '0x70997970C51812dc3A010C7d01b50e0d17dc79C8'

const INVOICE = RUN_OF_THREE.outputs[1]

/** The digest every receipt here is checked against: the SHA-256 of `invoice-002.pdf contents`. */
export const DIGEST = INVOICE.digest

/** The receipt of the worked example of docs/receipts.md: leaf 0 of the run of appendix B. */
export function validReceipt() {
  return {
    version: 1,
    document_id: 'invoice-002.pdf',
    digest: INVOICE.digest,
    proof: {
      algorithm: 'rfc9162-sha256',
      leaf_index: 0,
      tree_size: 3,
      audit_path: [...INVOICE.auditPath],
    },
    root: RUN_OF_THREE.root,
    chain_id: 11155111,
    registry: REGISTRY,
    anchorer: ANCHORER,
  }
}

export interface Refusal {
  /** The check that stops. */
  check: Check
  /** Why, in the words of the library. */
  message: string
  /** False when the message goes on with words of the JSON parser, which differ from one engine to another. */
  exact: boolean
}

export interface ReceiptCase {
  name: string
  /** The receipt as its file holds it. */
  bytes: Uint8Array<ArrayBuffer>
  /** Null when the receipt passes. */
  refusal: Refusal | null
}

type Fields = Record<string, unknown>

/** The valid receipt as text, after a change to its fields. */
function changed(change: (receipt: Fields, proof: Fields) => void): string {
  const receipt: Fields = validReceipt()
  change(receipt, receipt.proof as Fields)
  return JSON.stringify(receipt, null, 2)
}

/** The valid receipt as text, with one piece of its JSON written in another way. */
function rewritten(piece: string, replacement: string): string {
  const text = JSON.stringify(validReceipt(), null, 2)
  if (!text.includes(piece)) {
    throw new Error(`the valid receipt has no ${piece}`)
  }
  return text.replace(piece, replacement)
}

function passes(name: string, text: string | Uint8Array<ArrayBuffer>): ReceiptCase {
  return { name, bytes: typeof text === 'string' ? utf8(text) : text, refusal: null }
}

function refused(check: Check, message: string, name: string, text: string | Uint8Array<ArrayBuffer>): ReceiptCase {
  return {
    name,
    bytes: typeof text === 'string' ? utf8(text) : text,
    refusal: { check, message, exact: true },
  }
}

function notJson(name: string, text: string | Uint8Array<ArrayBuffer>): ReceiptCase {
  return {
    name,
    bytes: typeof text === 'string' ? utf8(text) : text,
    refusal: { check: 'receipt', message: 'the receipt is not valid JSON: ', exact: false },
  }
}

const BOM = [0xef, 0xbb, 0xbf]
const NO_VERSION = "the receipt has no 'version' field"
const UNKNOWN_CHAIN = (chainId: number) =>
  `this page knows no AncorhashRegistry on chain ${chainId}: ` +
  'for a deployment of your own, use tools/verify_receipt.py with --registry'
const ANOTHER_DIGEST = RUN_OF_THREE.outputs[0].digest
const DIGEST_IN_BASE64 = btoa(String.fromCharCode(...fromHex(DIGEST.slice(2))))
const HEX_OF_31_BYTES = '0x' + 'ab'.repeat(31)
const HEX_OF_33_BYTES = '0x' + 'ab'.repeat(33)

/** Every receipt on which the library and the script must agree, verdict and reason. */
export async function receiptCases(): Promise<ReceiptCase[]> {
  const valid = JSON.stringify(validReceipt(), null, 2)

  // A leaf whose index does not fit in 32 bits: the last one of a tree of 2^32 + 2 leaves.
  const farPath = [new Uint8Array(32).fill(0xaa), new Uint8Array(32).fill(0xbb)]
  const farRoot = await rootFromProof(fromHex(DIGEST.slice(2)), 2n ** 32n + 1n, 2n ** 32n + 2n, farPath)

  return [
    // What passes.
    passes('the receipt of the worked example', valid),
    passes('on one line', JSON.stringify(validReceipt())),
    passes('with a byte order mark', new Uint8Array([...BOM, ...utf8(valid)])),
    passes('with white space around it', `\r\n\t ${valid} \n\n`),
    passes(
      'as the API returns it, with status and already_anchored',
      changed((receipt) => {
        receipt.status = 'success'
        receipt.already_anchored = false
      }),
    ),
    passes(
      'with fields the format does not have',
      changed((receipt, proof) => {
        receipt.note = { any: ['thing'] }
        proof.note = null
      }),
    ),
    passes(
      'issued while its transaction was pending, without a time',
      changed((receipt) => {
        receipt.anchored_at = null
        receipt.anchored_at_unix = null
        receipt.tx_hash = '0x' + '12'.repeat(32)
      }),
    ),
    passes(
      'with a time that is not a number: only the check against the chain reads it',
      changed((receipt) => {
        receipt.anchored_at_unix = '1796120130'
      }),
    ),
    passes(
      'without document_id, which is a label',
      changed((receipt) => {
        delete receipt.document_id
      }),
    ),
    passes(
      'with hashes in upper case',
      changed((receipt, proof) => {
        receipt.digest = '0x' + DIGEST.slice(2).toUpperCase()
        receipt.root = '0x' + RUN_OF_THREE.root.slice(2).toUpperCase()
        proof.audit_path = INVOICE.auditPath.map((node) => '0x' + node.slice(2).toUpperCase())
      }),
    ),
    passes(
      'with hashes and addresses without the 0x prefix',
      changed((receipt, proof) => {
        receipt.digest = DIGEST.slice(2)
        receipt.root = RUN_OF_THREE.root.slice(2)
        proof.audit_path = INVOICE.auditPath.map((node) => node.slice(2))
        receipt.registry = REGISTRY.slice(2)
        receipt.anchorer = ANCHORER.slice(2)
      }),
    ),
    passes(
      'with addresses in lower case',
      changed((receipt) => {
        receipt.registry = REGISTRY.toLowerCase()
        receipt.anchorer = ANCHORER.toLowerCase()
      }),
    ),
    passes(
      'with another tree_size that gives the leaf a path of the same shape',
      changed((_, proof) => {
        proof.tree_size = 4
      }),
    ),
    passes('with a field written twice, where the last one is good', rewritten('"version": 1,', '"version": 2, "version": 1,')),
    passes('with -0 for a leaf_index', rewritten('"leaf_index": 0,', '"leaf_index": -0,')),
    passes(
      'for a leaf whose index does not fit in 32 bits',
      changed((receipt, proof) => {
        proof.leaf_index = 2 ** 32 + 1
        proof.tree_size = 2 ** 32 + 2
        proof.audit_path = farPath.map(toHex)
        receipt.root = toHex(farRoot)
      }),
    ),

    // A file that is not a receipt.
    refused('receipt', 'the receipt is not UTF-8 text', 'bytes that are not UTF-8', new Uint8Array([0x7b, 0xff, 0x7d])),
    refused(
      'receipt',
      'the receipt is not UTF-8 text',
      'UTF-16',
      new Uint8Array([0xff, 0xfe, ...[...valid].flatMap((character) => [character.charCodeAt(0), 0x00])]),
    ),
    refused(
      'receipt',
      'the receipt is not UTF-8 text',
      'text cut in the middle of a character',
      new Uint8Array([...utf8('{"document_id": "'), 0xe2, 0x82]),
    ),
    notJson('an empty file', ''),
    notJson('white space only', ' \n'),
    notJson('half a receipt', valid.slice(0, valid.length / 2)),
    notJson('a comma too many', rewritten('"registry"', ',"registry"')),
    notJson('single quotes', valid.replaceAll('"', "'")),
    notJson('two receipts', valid + valid),
    notJson('two byte order marks', new Uint8Array([...BOM, ...BOM, ...utf8(valid)])),
    notJson('a number with a leading zero', rewritten('"version": 1,', '"version": 01,')),
    refused('receipt', NO_VERSION, 'a list', `[${valid}]`),
    refused('receipt', NO_VERSION, 'a string', JSON.stringify(valid)),
    refused('receipt', NO_VERSION, 'a number', '1'),
    refused('receipt', NO_VERSION, 'null', 'null'),

    // The version.
    refused(
      'receipt',
      NO_VERSION,
      'no version',
      changed((receipt) => {
        delete receipt.version
      }),
    ),
    refused(
      'receipt',
      NO_VERSION,
      'a null version',
      changed((receipt) => {
        receipt.version = null
      }),
    ),
    ...(
      [
        [2, '2'],
        [0, '0'],
        [-1, '-1'],
        ['1', '"1"'],
        [true, 'true'],
        [1.5, '1.5'],
        [[1], '[1]'],
        [{ major: 1 }, '{"major":1}'],
      ] as const
    ).map(([version, shown]) =>
      refused(
        'receipt',
        `this page reads receipts of version 1, not ${shown}`,
        `version ${shown}`,
        changed((receipt) => {
          receipt.version = version
        }),
      ),
    ),
    refused(
      'receipt',
      'this page reads receipts of version 1, not 2',
      'a version written twice, where the last one is another',
      rewritten('"version": 1,', '"version": 1, "version": 2,'),
    ),

    // The digest.
    refused(
      'digest',
      "the receipt has no 'digest' field",
      'no digest',
      changed((receipt) => {
        delete receipt.digest
      }),
    ),
    refused(
      'digest',
      "the receipt has no 'digest' field",
      'a null digest',
      changed((receipt) => {
        receipt.digest = null
      }),
    ),
    ...(
      [
        ['a number', 123, '123'],
        ['31 bytes', HEX_OF_31_BYTES, JSON.stringify(HEX_OF_31_BYTES)],
        ['33 bytes', HEX_OF_33_BYTES, JSON.stringify(HEX_OF_33_BYTES)],
        ['half a byte more', DIGEST + '0', JSON.stringify(DIGEST + '0')],
        ['a character that is not hex', 'g' + DIGEST.slice(3), JSON.stringify('g' + DIGEST.slice(3))],
        ['the 0X prefix', '0X' + DIGEST.slice(2), JSON.stringify('0X' + DIGEST.slice(2))],
        ['a space before', ' ' + DIGEST, JSON.stringify(' ' + DIGEST)],
        ['a newline after', DIGEST + '\n', JSON.stringify(DIGEST + '\n')],
        ['Base64, which the API takes in a request', DIGEST_IN_BASE64, JSON.stringify(DIGEST_IN_BASE64)],
        ['a list', [DIGEST], JSON.stringify([DIGEST])],
        ['true', true, 'true'],
      ] as const
    ).map(([name, digest, shown]) =>
      refused(
        'digest',
        `digest is not 32 bytes in hex: ${shown}`,
        `a digest that is ${name}`,
        changed((receipt) => {
          receipt.digest = digest
        }),
      ),
    ),
    refused(
      'digest',
      'the file does not match the digest in the receipt',
      'the digest of another file',
      changed((receipt) => {
        receipt.digest = ANOTHER_DIGEST
      }),
    ),

    // The proof.
    ...(
      [
        ['no proof', undefined],
        ['a null proof', null],
        ['a proof that is a string', 'rfc9162-sha256'],
        ['a proof that is a list', []],
        ['a proof that is a number', 1],
      ] as const
    ).map(([name, proof]) =>
      refused(
        'proof',
        'the receipt has no proof',
        name,
        changed((receipt) => {
          receipt.proof = proof
        }),
      ),
    ),
    ...(
      [
        ['no algorithm', undefined, 'null'],
        ['a null algorithm', null, 'null'],
        ['another algorithm', 'rfc6962-sha256', '"rfc6962-sha256"'],
        ['the algorithm in upper case', 'RFC9162-SHA256', '"RFC9162-SHA256"'],
        ['an algorithm that is a number', 9162, '9162'],
      ] as const
    ).map(([name, algorithm, shown]) =>
      refused(
        'proof',
        `unknown proof algorithm: ${shown}`,
        name,
        changed((_, proof) => {
          proof.algorithm = algorithm
        }),
      ),
    ),
    ...(
      [
        ['no audit_path', undefined],
        ['a null audit_path', null],
        ['an audit_path that is an object', {}],
        ['an audit_path that is one hash, not a list', INVOICE.auditPath[0]],
      ] as const
    ).map(([name, auditPath]) =>
      refused(
        'proof',
        'the proof has no audit_path list',
        name,
        changed((_, proof) => {
          proof.audit_path = auditPath
        }),
      ),
    ),
    ...(['leaf_index', 'tree_size'] as const).flatMap((field) => [
      refused(
        'proof',
        `the receipt has no '${field}' field`,
        `no ${field}`,
        changed((_, proof) => {
          delete proof[field]
        }),
      ),
      refused(
        'proof',
        `the receipt has no '${field}' field`,
        `a null ${field}`,
        changed((_, proof) => {
          proof[field] = null
        }),
      ),
      ...(
        [
          ['a string', '1', '"1"'],
          ['true', true, 'true'],
          ['a fraction', 1.5, '1.5'],
          ['a list', [1], '[1]'],
        ] as const
      ).map(([name, value, shown]) =>
        refused(
          'proof',
          `${field} is not an integer: ${shown}`,
          `a ${field} that is ${name}`,
          changed((_, proof) => {
            proof[field] = value
          }),
        ),
      ),
    ]),
    ...(
      [
        ['a number', 1, '1'],
        ['null', null, 'null'],
        ['31 bytes', HEX_OF_31_BYTES, JSON.stringify(HEX_OF_31_BYTES)],
        ['a list', [INVOICE.auditPath[1]], JSON.stringify([INVOICE.auditPath[1]])],
      ] as const
    ).map(([name, element, shown]) =>
      refused(
        'proof',
        `an audit_path element is not 32 bytes in hex: ${shown}`,
        `an audit_path element that is ${name}`,
        changed((_, proof) => {
          proof.audit_path = [INVOICE.auditPath[0], element]
        }),
      ),
    ),
    ...(
      [
        ['leaf_index equal to tree_size', 3, 3],
        ['leaf_index past tree_size', 4, 3],
        ['a negative leaf_index', -1, 3],
        ['a tree of no leaves', 0, 0],
        ['a negative tree_size', 0, -3],
      ] as const
    ).map(([name, leafIndex, treeSize]) =>
      refused(
        'proof',
        'leaf_index is outside the tree',
        name,
        changed((_, proof) => {
          proof.leaf_index = leafIndex
          proof.tree_size = treeSize
        }),
      ),
    ),
    refused(
      'proof',
      'the audit path is too long for the tree',
      'an element more in the audit path',
      changed((_, proof) => {
        proof.audit_path = [...INVOICE.auditPath, INVOICE.auditPath[0]]
      }),
    ),
    refused(
      'proof',
      'the audit path is too long for the tree',
      'a tree_size that makes the path of the leaf shorter',
      changed((_, proof) => {
        proof.tree_size = 2
      }),
    ),
    refused(
      'proof',
      'the audit path is too long for the tree',
      'a path for a tree of one leaf',
      changed((_, proof) => {
        proof.tree_size = 1
      }),
    ),
    refused(
      'proof',
      'the audit path is too short for the tree',
      'an element less in the audit path',
      changed((_, proof) => {
        proof.audit_path = [INVOICE.auditPath[0]]
      }),
    ),
    refused(
      'proof',
      'the audit path is too short for the tree',
      'an empty audit path in a tree of three',
      changed((_, proof) => {
        proof.audit_path = []
      }),
    ),
    refused(
      'proof',
      'the audit path is too short for the tree',
      'a tree_size that makes the path of the leaf longer',
      changed((_, proof) => {
        proof.tree_size = 5
      }),
    ),
    refused(
      'proof',
      "the receipt has no 'root' field",
      'no root',
      changed((receipt) => {
        delete receipt.root
      }),
    ),
    refused(
      'proof',
      `root is not 32 bytes in hex: ${JSON.stringify(HEX_OF_31_BYTES)}`,
      'a root of 31 bytes',
      changed((receipt) => {
        receipt.root = HEX_OF_31_BYTES
      }),
    ),
    ...(
      [
        [
          'the root of another tree',
          (receipt: Fields) => {
            receipt.root = ANOTHER_DIGEST
          },
        ],
        [
          'one bit of the audit path changed',
          (_: Fields, proof: Fields) => {
            proof.audit_path = [INVOICE.auditPath[0], INVOICE.auditPath[1].slice(0, -1) + '3']
          },
        ],
        [
          'the audit path in another order',
          (_: Fields, proof: Fields) => {
            proof.audit_path = [INVOICE.auditPath[1], INVOICE.auditPath[0]]
          },
        ],
        [
          'another leaf_index',
          (_: Fields, proof: Fields) => {
            proof.leaf_index = 1
          },
        ],
        [
          'the digest in place of the root, as in a record made before every record was a root',
          (receipt: Fields, proof: Fields) => {
            proof.tree_size = 1
            proof.audit_path = []
            receipt.root = DIGEST
          },
        ],
      ] as const
    ).map(([name, change]) =>
      refused('proof', 'the proof does not lead to the root in the receipt', name, changed(change)),
    ),

    // The registry.
    refused(
      'registry',
      "the receipt has no 'chain_id' field",
      'no chain_id',
      changed((receipt) => {
        delete receipt.chain_id
      }),
    ),
    ...(
      [
        ['a string', '11155111', '"11155111"'],
        ['a fraction', 11155111.5, '11155111.5'],
        ['true', true, 'true'],
      ] as const
    ).map(([name, chainId, shown]) =>
      refused(
        'registry',
        `chain_id is not an integer: ${shown}`,
        `a chain_id that is ${name}`,
        changed((receipt) => {
          receipt.chain_id = chainId
        }),
      ),
    ),
    refused(
      'registry',
      "the receipt has no 'registry' field",
      'no registry',
      changed((receipt) => {
        delete receipt.registry
      }),
    ),
    ...(
      [
        ['19 bytes', '0x' + 'ab'.repeat(19), JSON.stringify('0x' + 'ab'.repeat(19))],
        ['21 bytes', '0x' + 'ab'.repeat(21), JSON.stringify('0x' + 'ab'.repeat(21))],
        ['a name', 'ancorhash.eth', '"ancorhash.eth"'],
        ['a number', 929673, '929673'],
      ] as const
    ).map(([name, registry, shown]) =>
      refused(
        'registry',
        `registry is not an address: ${shown}`,
        `a registry that is ${name}`,
        changed((receipt) => {
          receipt.registry = registry
        }),
      ),
    ),
    ...([1, 31337, 0, -11155111] as const).map((chainId) =>
      refused(
        'registry',
        UNKNOWN_CHAIN(chainId),
        `chain ${chainId}, where the page knows no registry`,
        changed((receipt) => {
          receipt.chain_id = chainId
        }),
      ),
    ),
    refused(
      'registry',
      `the receipt names the registry ${ANCHORER.toLowerCase()}, ` +
        `but AncorhashRegistry on chain 11155111 is ${REGISTRY.toLowerCase()}`,
      'a registry that is not AncorhashRegistry',
      changed((receipt) => {
        receipt.registry = ANCHORER
      }),
    ),

    // The anchorer.
    refused(
      'record',
      "the receipt has no 'anchorer' field",
      'no anchorer',
      changed((receipt) => {
        delete receipt.anchorer
      }),
    ),
    refused(
      'record',
      'anchorer is not an address: "0x…"',
      'the anchorer left as the documents write it',
      changed((receipt) => {
        receipt.anchorer = '0x…'
      }),
    ),
    refused(
      'record',
      `anchorer is not an address: ${JSON.stringify(DIGEST)}`,
      'an anchorer of 32 bytes',
      changed((receipt) => {
        receipt.anchorer = DIGEST
      }),
    ),

    // The checks are made in the order of the script: the first that fails is the one reported.
    refused(
      'receipt',
      'this page reads receipts of version 1, not 2',
      'another version and the digest of another file',
      changed((receipt) => {
        receipt.version = 2
        receipt.digest = ANOTHER_DIGEST
      }),
    ),
    refused(
      'digest',
      'the file does not match the digest in the receipt',
      'the digest of another file and no proof',
      changed((receipt) => {
        receipt.digest = ANOTHER_DIGEST
        delete receipt.proof
      }),
    ),
    refused(
      'proof',
      'unknown proof algorithm: "sha256"',
      'another algorithm and no audit_path',
      changed((_, proof) => {
        proof.algorithm = 'sha256'
        delete proof.audit_path
      }),
    ),
    refused(
      'proof',
      'the proof has no audit_path list',
      'no audit_path and no leaf_index',
      changed((_, proof) => {
        delete proof.audit_path
        delete proof.leaf_index
      }),
    ),
    refused(
      'proof',
      'leaf_index is not an integer: "0"',
      'a leaf_index and a tree_size that are strings',
      changed((_, proof) => {
        proof.leaf_index = '0'
        proof.tree_size = '3'
      }),
    ),
    refused(
      'proof',
      'tree_size is not an integer: "3"',
      'a tree_size that is a string and an audit_path element that is not a hash',
      changed((_, proof) => {
        proof.tree_size = '3'
        proof.audit_path = [1]
      }),
    ),
    refused(
      'proof',
      'an audit_path element is not 32 bytes in hex: 1',
      'an audit_path element that is not a hash and a leaf_index outside the tree',
      changed((_, proof) => {
        proof.leaf_index = 7
        proof.audit_path = [1]
      }),
    ),
    refused(
      'proof',
      'leaf_index is outside the tree',
      'a leaf_index outside the tree and a root that is not a hash',
      changed((receipt, proof) => {
        proof.leaf_index = 7
        receipt.root = 'root'
      }),
    ),
    refused(
      'proof',
      'the proof does not lead to the root in the receipt',
      'the root of another tree and a chain where the page knows no registry',
      changed((receipt) => {
        receipt.root = ANOTHER_DIGEST
        receipt.chain_id = 1
      }),
    ),
    refused(
      'registry',
      'registry is not an address: "registry"',
      'a registry that is not an address, on a chain where the page knows no registry',
      changed((receipt) => {
        receipt.registry = 'registry'
        receipt.chain_id = 1
      }),
    ),
    refused(
      'registry',
      UNKNOWN_CHAIN(1),
      'a chain where the page knows no registry and no anchorer',
      changed((receipt) => {
        receipt.chain_id = 1
        delete receipt.anchorer
      }),
    ),
  ]
}

export interface Difference {
  name: string
  bytes: Uint8Array<ArrayBuffer>
  /** What the library says: null when the receipt passes. */
  library: Refusal | null
  /** What tools/verify_receipt.py says after "FAILED: ": null when the receipt passes. */
  script: string | null
}

/**
 * The receipts on which the library and the script do not agree, all of them
 * because JSON.parse and the json module of Python read a number differently.
 * No API writes a receipt like these.
 */
export async function differences(): Promise<Difference[]> {
  const tooLarge = (field: string): Refusal => ({
    check: field === 'chain_id' ? 'registry' : 'proof',
    message: `${field} is a number this page cannot read exactly: for a receipt like this use tools/verify_receipt.py`,
    exact: true,
  })
  const invalidJson: Refusal = { check: 'receipt', message: 'the receipt is not valid JSON: ', exact: false }

  // A proof that holds in a tree of 2^53 + 2 leaves: 54 elements for leaf 0.
  const hugeSize = 2n ** 53n + 2n
  const hugePath = Array.from({ length: 54 }, (_, i) => new Uint8Array(32).fill(i + 1))
  const hugeRoot = await rootFromProof(fromHex(DIGEST.slice(2)), 0n, hugeSize, hugePath)
  const huge = changed((receipt, proof) => {
    proof.tree_size = 'TREE_SIZE'
    proof.audit_path = hugePath.map(toHex)
    receipt.root = toHex(hugeRoot)
  }).replace('"TREE_SIZE"', hugeSize.toString())

  return [
    // 1. A whole number written with a fraction or an exponent: JSON.parse
    //    gives the number, Python a float, which the script does not take for
    //    an integer.
    {
      name: 'version 1.0',
      bytes: utf8(rewritten('"version": 1,', '"version": 1.0,')),
      library: null,
      script: 'this script reads receipts of version 1, not 1.0',
    },
    {
      name: 'leaf_index 0.0',
      bytes: utf8(rewritten('"leaf_index": 0,', '"leaf_index": 0.0,')),
      library: null,
      script: 'leaf_index is not an integer: 0.0',
    },
    {
      name: 'leaf_index -0.0',
      bytes: utf8(rewritten('"leaf_index": 0,', '"leaf_index": -0.0,')),
      library: null,
      script: 'leaf_index is not an integer: -0.0',
    },
    {
      name: 'tree_size 3e0',
      bytes: utf8(rewritten('"tree_size": 3,', '"tree_size": 3e0,')),
      library: null,
      script: 'tree_size is not an integer: 3.0',
    },
    {
      name: 'chain_id 11155111.0',
      bytes: utf8(rewritten('"chain_id": 11155111,', '"chain_id": 11155111.0,')),
      library: null,
      script: 'chain_id is not an integer: 11155111.0',
    },

    // 2. An integer past 2^53: Python reads it exactly, JSON.parse does not,
    //    and the library refuses what it cannot read exactly.
    {
      name: 'a proof that holds in a tree of 2^53 + 2 leaves',
      bytes: utf8(huge),
      library: tooLarge('tree_size'),
      script: null,
    },
    {
      name: 'a leaf_index past 2^53',
      bytes: utf8(rewritten('"leaf_index": 0,', '"leaf_index": 9007199254740993,')),
      library: tooLarge('leaf_index'),
      script: 'leaf_index is outside the tree',
    },
    {
      name: 'a chain_id past 2^53',
      bytes: utf8(rewritten('"chain_id": 11155111,', '"chain_id": 9007199254740993,')),
      library: tooLarge('chain_id'),
      script:
        'this script knows no AncorhashRegistry on chain 9007199254740993: ' +
        'for a deployment of your own, pass its address with --registry',
    },

    // 3. NaN and Infinity are not JSON: JSON.parse refuses them, Python reads
    //    them as numbers.
    {
      name: 'NaN in a field no check reads',
      bytes: utf8(rewritten('"document_id": "invoice-002.pdf",', '"document_id": NaN,')),
      library: invalidJson,
      script: null,
    },
    {
      name: 'Infinity in a field no check reads',
      bytes: utf8(rewritten('"document_id": "invoice-002.pdf",', '"document_id": -Infinity,')),
      library: invalidJson,
      script: null,
    },
    {
      name: 'NaN for the version',
      bytes: utf8(rewritten('"version": 1,', '"version": NaN,')),
      library: invalidJson,
      script: 'this script reads receipts of version 1, not nan',
    },
  ]
}
