import { describe, expect, it, vi } from 'vitest'
import {
  SEPOLIA,
  bodyOf,
  deferred,
  fakeFetch,
  fakeFiles,
  fakeNetwork,
  fakeNode,
  fetchThatKnowsItsReceiver,
  methodsOf,
  networkFailure,
  rpc,
  uint256,
} from '../test/fakes.ts'
import type { Answer, FakeFetch } from '../test/fakes.ts'
import { ANCHORER, DIGEST, validReceipt } from '../test/receipts.ts'
import { inRepository, readBytes } from '../test/repository.ts'
import { RUN_OF_THREE, utf8 } from '../test/vectors.ts'
import { deploymentOf } from '../lib/deployments.ts'
import { MAX_FILE_BYTES } from '../lib/hash.ts'
import { toHex } from '../lib/hex.ts'
import { MAX_RECEIPT_BYTES } from './files.ts'
import type { Store } from './store.ts'
import { createVerifyPage, fileIsAlone, verdictOf } from './verify.ts'
import type { CheckOutcome, VerifyState } from './verify.ts'

const NODE = 'https://ethereum-sepolia-rpc.publicnode.com'
const SEPOLIA_ID = 11155111
const sepolia = deploymentOf(SEPOLIA_ID)!

/** The sample of docs/examples: an output recorded on its own, and the receipt the API gave for it. */
const output = readBytes(inRepository('docs', 'examples', 'reconciliation.csv'))
const receipt = readBytes(inRepository('docs', 'examples', 'reconciliation.receipt.json'))
const example: Record<string, unknown> = JSON.parse(new TextDecoder().decode(receipt))
const RECORDED_AT = 1796211372
const DIGEST_OF_OUTPUT = '0xc192097aec2e34394b364b18dbab3d49c8eeeb1e3c075c0d2065dafe926c4a46'
const ROOT_OF_OUTPUT = '0xb68e06c05c4a93d6203eba707e3e0409694481bd3c7b8807b34fe8db81c255dc'
const RELAYER = '0xA2642Fb7fd209B3d7b875A2B88e2b3BF8d32EA7B'

const NOT_MADE: CheckOutcome = { status: 'not-made' }

function outputFile(name = 'reconciliation.csv'): File {
  return new File([output], name)
}

/** The receipt of the sample, as its file holds it or after a change to its fields. */
function receiptFile(changes?: Record<string, unknown>, name = 'reconciliation.receipt.json'): File {
  return new File([changes === undefined ? receipt : JSON.stringify({ ...example, ...changes })], name)
}

/** Where the sample of the page is, on the site. */
const EXAMPLE = {
  output: { name: 'reconciliation.csv', url: 'https://site.example/assets/reconciliation.csv' },
  receipt: { name: 'reconciliation.receipt.json', url: 'https://site.example/assets/reconciliation.receipt.json' },
}

function pageWith(node: FakeFetch) {
  return createVerifyPage({ fetch: node.fetch, example: EXAMPLE })
}

/** A node of Sepolia whose registry holds the record of the sample. */
function nodeWithTheRecord(): FakeFetch {
  return fakeNode({ eth_chainId: [SEPOLIA], eth_call: [uint256(RECORDED_AT)] })
}

/** A call that stays on its way until the page gives it up. */
const neverAnswered: Answer = (call) =>
  new Promise<Response>((_, reject) => {
    call.init?.signal?.addEventListener('abort', () => reject(call.init?.signal?.reason))
  })

/** Every state a page goes through from now on. */
function statesOf<State>(store: Store<State>): State[] {
  const seen: State[] = []
  store.subscribe(() => seen.push(store.getState()))
  return seen
}

function checksOf(state: VerifyState): readonly CheckOutcome[] {
  if (state.verification === null) throw new Error('the page has made no check')
  return state.verification.checks
}

describe('the Verify page, before anything is handed to it', () => {
  it('shows the node it will call for each chain it knows, and has called nobody', () => {
    const node = fakeFetch()

    const page = pageWith(node)

    expect(page.getState()).toEqual({
      nodes: { [SEPOLIA_ID]: NODE },
      output: null,
      receipt: null,
      question: null,
      refusal: null,
      verification: null,
      search: null,
      example: { status: 'idle' },
    })
    expect(node.calls).toHaveLength(0)
  })
})

describe('the Verify page, with an output and its receipt', () => {
  it('makes the four checks, and says what they proved', async () => {
    const node = nodeWithTheRecord()
    const page = pageWith(node)

    await page.give('output', [outputFile()])
    await page.give('receipt', [receiptFile()])

    const state = page.getState()
    expect(state.output).toMatchObject({ name: 'reconciliation.csv', size: 174, status: 'ready' })
    expect(state.receipt).toMatchObject({ name: 'reconciliation.receipt.json', size: 809, status: 'ready' })
    expect(state.verification).toEqual({
      unreadable: null,
      checks: [
        { status: 'passed', detail: `SHA-256 ${DIGEST_OF_OUTPUT}` },
        { status: 'passed', detail: `root ${ROOT_OF_OUTPUT}` },
        { status: 'passed', detail: '0x929673BD5629c84453aA1d2d733aA31836E62fCE on Ethereum Sepolia, chain 11155111' },
        { status: 'passed', detail: `recorded at 2026-12-02T11:36:12Z under ${RELAYER}` },
      ],
      proved: {
        time: RECORDED_AT,
        deployment: sepolia,
        anchorer: RELAYER,
        anchorerName: 'the relayer of the Ancorhash demo',
        receiptHasTime: true,
      },
    })
  })

  it('reads the record through the node shown on the page, and calls nobody else', async () => {
    const node = nodeWithTheRecord()
    const page = pageWith(node)

    await page.give('receipt', [receiptFile()])
    await page.give('output', [outputFile()])

    expect(methodsOf(node)).toEqual(['eth_chainId', 'eth_call'])
    expect(node.calls.map((call) => call.url)).toEqual([NODE, NODE])
    expect(bodyOf(node.calls[1])).toMatchObject({
      params: [
        {
          to: '0x929673bd5629c84453aa1d2d733aa31836e62fce',
          data: `0x217a828a${ROOT_OF_OUTPUT.slice(2)}000000000000000000000000${RELAYER.slice(2).toLowerCase()}`,
        },
        'latest',
      ],
    })
  })

  it('shows the first three checks as soon as they are made, while the node is asked', async () => {
    const page = pageWith(nodeWithTheRecord())
    const seen = statesOf(page)

    await page.load(outputFile(), receiptFile())

    const whileAsking = seen.find((state) => state.verification?.checks[3].status === 'running')
    expect(whileAsking?.verification?.checks.map(({ status }) => status)).toEqual(['passed', 'passed', 'passed', 'running'])
    expect(whileAsking?.verification?.proved).toBeNull()
  })

  it('takes both at once, in either order, on either area', async () => {
    for (const files of [
      [outputFile(), receiptFile()],
      [receiptFile(), outputFile()],
    ]) {
      for (const slot of ['output', 'receipt'] as const) {
        const page = pageWith(nodeWithTheRecord())

        await page.give(slot, files)

        expect(page.getState().output).toMatchObject({ name: 'reconciliation.csv', status: 'ready' })
        expect(page.getState().receipt).toMatchObject({ name: 'reconciliation.receipt.json', status: 'ready' })
        expect(page.getState().verification?.proved?.time).toBe(RECORDED_AT)
      }
    }
  })

  it('takes an output and its receipt each in its role, as the demo hands them over', async () => {
    const page = pageWith(nodeWithTheRecord())

    // Names that would not tell which is which: the demo knows.
    await page.load(outputFile('summary.json'), receiptFile(undefined, 'totals.json'))

    expect(page.getState().output).toMatchObject({ name: 'summary.json', status: 'ready' })
    expect(page.getState().receipt).toMatchObject({ name: 'totals.json', status: 'ready' })
    expect(page.getState().question).toBeNull()
    expect(page.getState().verification?.proved?.time).toBe(RECORDED_AT)
  })

  it('cannot tell whose address it is when the record is under one it does not know', async () => {
    // The receipt of the worked example of docs/receipts.md, under a test account of anvil.
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: [uint256(1796120130)] })
    const page = pageWith(node)
    const invoice = new File(['invoice-002.pdf contents'], 'invoice-002.pdf')
    const itsReceipt = new File([JSON.stringify(validReceipt())], 'invoice-002.receipt.json')

    await page.load(invoice, itsReceipt)

    expect(checksOf(page.getState())).toEqual([
      { status: 'passed', detail: `SHA-256 ${DIGEST}` },
      { status: 'passed', detail: `root ${RUN_OF_THREE.root}` },
      { status: 'passed', detail: '0x929673BD5629c84453aA1d2d733aA31836E62fCE on Ethereum Sepolia, chain 11155111' },
      {
        status: 'passed',
        detail: `recorded at 2026-12-01T10:15:30Z under ${ANCHORER.toLowerCase()}; the receipt carries no time to compare it with`,
      },
    ])
    expect(page.getState().verification?.proved).toEqual({
      time: 1796120130,
      deployment: sepolia,
      anchorer: ANCHORER.toLowerCase(),
      anchorerName: null,
      receiptHasTime: false,
    })
  })

  it('finds the record of a receipt issued while its transaction was pending, and takes the time from the chain', async () => {
    const page = pageWith(nodeWithTheRecord())

    await page.load(outputFile(), receiptFile({ anchored_at: null, anchored_at_unix: null }))

    expect(checksOf(page.getState())[3]).toEqual({
      status: 'passed',
      detail: `recorded at 2026-12-02T11:36:12Z under ${RELAYER}; the receipt carries no time to compare it with`,
    })
    expect(page.getState().verification?.proved).toMatchObject({ time: RECORDED_AT, receiptHasTime: false })
  })
})

describe('the Verify page, when a check fails', () => {
  it('stops at the first check when the file is not the one of the receipt, and asks no node', async () => {
    const node = fakeFetch()
    const page = pageWith(node)

    await page.load(new File([output, '\n'], 'reconciliation.csv'), receiptFile())

    expect(page.getState().verification).toEqual({
      unreadable: null,
      checks: [
        { status: 'failed', reason: 'the file does not match the digest in the receipt' },
        NOT_MADE,
        NOT_MADE,
        NOT_MADE,
      ],
      proved: null,
    })
    expect(node.calls).toHaveLength(0)
  })

  it('stops at the second check when the proof does not lead to the root', async () => {
    const node = fakeFetch()
    const page = pageWith(node)

    await page.load(outputFile(), receiptFile({ root: RUN_OF_THREE.root }))

    expect(checksOf(page.getState())).toEqual([
      { status: 'passed', detail: `SHA-256 ${DIGEST_OF_OUTPUT}` },
      { status: 'failed', reason: 'the proof does not lead to the root in the receipt' },
      NOT_MADE,
      NOT_MADE,
    ])
    expect(page.getState().verification?.proved).toBeNull()
    expect(node.calls).toHaveLength(0)
  })

  it.each([
    [
      'names another registry',
      { registry: RELAYER },
      'the receipt names the registry 0xa2642fb7fd209b3d7b875a2b88e2b3bf8d32ea7b, ' +
        'but AncorhashRegistry on chain 11155111 is 0x929673bd5629c84453aa1d2d733aa31836e62fce',
    ],
    [
      'is for a chain where the page knows no registry',
      { chain_id: 1 },
      'this page knows no AncorhashRegistry on chain 1: ' +
        'for a deployment of your own, use tools/verify_receipt.py with --registry',
    ],
  ])('stops at the third check when the receipt %s', async (_, changes, reason) => {
    const node = fakeFetch()
    const page = pageWith(node)

    await page.load(outputFile(), receiptFile(changes))

    expect(checksOf(page.getState())).toEqual([
      { status: 'passed', detail: `SHA-256 ${DIGEST_OF_OUTPUT}` },
      { status: 'passed', detail: null },
      { status: 'failed', reason },
      NOT_MADE,
    ])
    expect(node.calls).toHaveLength(0)
  })

  it('fails the fourth check without asking the node when the receipt names no anchorer', async () => {
    const node = fakeFetch()
    const page = pageWith(node)

    await page.load(outputFile(), receiptFile({ anchorer: null }))

    expect(checksOf(page.getState())).toEqual([
      { status: 'passed', detail: `SHA-256 ${DIGEST_OF_OUTPUT}` },
      { status: 'passed', detail: null },
      { status: 'passed', detail: null },
      { status: 'failed', reason: "the receipt has no 'anchorer' field" },
    ])
    expect(node.calls).toHaveLength(0)
  })

  it.each([
    ['is not JSON', new File(['<html>'], 'page.receipt.json'), 'the receipt is not valid JSON: '],
    ['is not UTF-8', new File([new Uint8Array([0x7b, 0xff, 0x7d])], 'bytes.receipt.json'), 'the receipt is not UTF-8 text'],
    ['is of another version', receiptFile({ version: 2 }), 'this page reads receipts of version 1, not 2'],
    ['has no version', receiptFile({ version: undefined }), "the receipt has no 'version' field"],
  ])('makes none of the four checks when the receipt %s', async (_, file, reason) => {
    const node = fakeFetch()
    const page = pageWith(node)

    await page.load(outputFile(), file)

    const { verification } = page.getState()
    expect(verification?.unreadable?.startsWith(reason), verification?.unreadable ?? 'the receipt was read').toBe(true)
    expect(verification?.checks).toEqual([NOT_MADE, NOT_MADE, NOT_MADE, NOT_MADE])
    expect(verification?.proved).toBeNull()
    expect(node.calls).toHaveLength(0)
  })

  it.each([
    ['holds no record of the root', uint256(0), 'the registry has no record of it under this anchorer'],
    ['holds a record at another time', uint256(RECORDED_AT + 12), 'the registry records 1796211384, the receipt says 1796211372'],
  ])('fails the fourth check when the registry %s', async (_, answer, reason) => {
    const page = pageWith(fakeNode({ eth_chainId: [SEPOLIA], eth_call: [answer] }))

    await page.load(outputFile(), receiptFile())

    expect(checksOf(page.getState())).toEqual([
      { status: 'passed', detail: `SHA-256 ${DIGEST_OF_OUTPUT}` },
      { status: 'passed', detail: `root ${ROOT_OF_OUTPUT}` },
      { status: 'passed', detail: '0x929673BD5629c84453aA1d2d733aA31836E62fCE on Ethereum Sepolia, chain 11155111' },
      { status: 'failed', reason },
    ])
    expect(page.getState().verification?.proved).toBeNull()
  })
})

describe('the Verify page, when the node gives nothing to go on', () => {
  it.each([
    ['does not answer', fakeFetch(networkFailure()), 'the node did not answer eth_chainId: Failed to fetch'],
    ['serves another chain', fakeNode({ eth_chainId: ['0x1'] }), 'the node serves chain 1, the receipt is for chain 11155111'],
    [
      'has no contract at the address of the registry',
      fakeNode({ eth_chainId: [SEPOLIA], eth_call: ['0x'] }),
      'there is no registry at 0x929673bd5629c84453aa1d2d733aa31836e62fce on this chain',
    ],
  ])('says that it could not check, not that the check failed, when the node %s', async (_, node, reason) => {
    const page = pageWith(node)

    await page.load(outputFile(), receiptFile())

    expect(checksOf(page.getState()).map(({ status }) => status)).toEqual(['passed', 'passed', 'passed', 'unknown'])
    expect(checksOf(page.getState())[3]).toEqual({ status: 'unknown', reason })
    expect(page.getState().verification?.proved).toBeNull()
  })

  it('repeats the fourth check when asked to: a node may not answer, or be a block behind', async () => {
    const node = fakeNode({
      eth_chainId: [networkFailure(), SEPOLIA, SEPOLIA],
      eth_call: [uint256(0), uint256(RECORDED_AT)],
    })
    const page = pageWith(node)
    await page.load(outputFile(), receiptFile())
    expect(checksOf(page.getState())[3].status).toBe('unknown')

    await page.checkAgain()
    expect(checksOf(page.getState())[3]).toEqual({
      status: 'failed',
      reason: 'the registry has no record of it under this anchorer',
    })

    const seen = statesOf(page)
    await page.checkAgain()

    expect(checksOf(page.getState())[3].status).toBe('passed')
    expect(page.getState().verification?.proved?.time).toBe(RECORDED_AT)
    // The three checks that need no node stay as they were while the fourth is repeated.
    for (const state of seen) {
      expect(checksOf(state).slice(0, 3).map(({ status }) => status)).toEqual(['passed', 'passed', 'passed'])
    }
    expect(seen.map((state) => checksOf(state)[3].status)).toEqual(['running', 'passed'])
  })

  it('reads through the node the visitor gave in place of the public one', async () => {
    const node = fakeNode({ eth_chainId: [networkFailure(), SEPOLIA], eth_call: [uint256(RECORDED_AT)] })
    const page = pageWith(node)
    await page.load(outputFile(), receiptFile())

    page.setNode(SEPOLIA_ID, 'http://localhost:8545')
    expect(page.getState().nodes).toEqual({ [SEPOLIA_ID]: 'http://localhost:8545' })
    // Writing an address calls nobody.
    expect(node.calls).toHaveLength(1)
    await page.checkAgain()

    expect(node.calls.map((call) => call.url)).toEqual([NODE, 'http://localhost:8545', 'http://localhost:8545'])
    expect(checksOf(page.getState())[3].status).toBe('passed')
  })

  it('calls nothing when the address of the node is not an http or https URL', async () => {
    const node = fakeFetch()
    const page = pageWith(node)
    page.setNode(SEPOLIA_ID, 'javascript:alert(1)')

    await page.load(outputFile(), receiptFile())

    expect(checksOf(page.getState())[3]).toEqual({ status: 'unknown', reason: 'the node must be an http or https URL' })
    expect(node.calls).toHaveLength(0)
  })

  it('has nothing to repeat before there are an output and a receipt', async () => {
    const node = fakeFetch()
    const page = pageWith(node)

    await page.checkAgain()

    expect(page.getState().verification).toBeNull()
    expect(node.calls).toHaveLength(0)
  })
})

describe('the Verify page, when what it was given changes', () => {
  it('drops the answer of the node to a check on a file that has been replaced since', async () => {
    const late = deferred<Response>()
    const node = fakeFetch(rpc(SEPOLIA), () => late.promise)
    const page = pageWith(node)

    const first = page.load(outputFile(), receiptFile())
    await vi.waitFor(() => expect(page.getState().verification?.checks[3]).toEqual({ status: 'running' }))
    // The check on the new file is over, since it stops before the node, when the old answer arrives.
    await page.give('output', [new File(['another file'], 'another.txt')])
    late.resolve(rpc(uint256(RECORDED_AT)))
    await first

    expect(page.getState().output).toMatchObject({ name: 'another.txt', status: 'ready' })
    expect(checksOf(page.getState())[0]).toEqual({
      status: 'failed',
      reason: 'the file does not match the digest in the receipt',
    })
    expect(page.getState().verification?.proved).toBeNull()
  })

  it('gives up the call to the node when the file is replaced, and ends the old check quietly', async () => {
    const node = fakeFetch(rpc(SEPOLIA), neverAnswered)
    const page = pageWith(node)

    const first = page.load(outputFile(), receiptFile())
    await vi.waitFor(() => expect(node.calls).toHaveLength(2))
    await page.give('output', [new File(['another file'], 'another.txt')])

    expect(node.calls[1].init?.signal?.aborted).toBe(true)
    await expect(first).resolves.toBeUndefined()
    expect(checksOf(page.getState())[0].status).toBe('failed')
  })

  it('keeps the file that was chosen last when two are hashed at once', async () => {
    const page = pageWith(fakeFetch())

    await Promise.all([
      page.give('output', [new File(['the first one'], 'first.txt')]),
      page.give('output', [new File(['the second one'], 'second.txt')]),
    ])

    expect(page.getState().output).toMatchObject({ name: 'second.txt', size: 14, status: 'ready' })
  })

  it('has no checks left when the receipt is removed, and none when the output is', async () => {
    const page = pageWith(nodeWithTheRecord())
    await page.load(outputFile(), receiptFile())

    page.remove('receipt')

    expect(page.getState().receipt).toBeNull()
    expect(page.getState().output).toMatchObject({ status: 'ready' })
    expect(page.getState().verification).toBeNull()

    page.remove('output')

    expect(page.getState().output).toBeNull()
  })

  it('starts over with nothing, and with the node the visitor gave', async () => {
    const page = pageWith(nodeWithTheRecord())
    page.setNode(SEPOLIA_ID, 'http://localhost:8545')
    await page.load(outputFile(), receiptFile())

    page.startOver()

    expect(page.getState()).toEqual({
      nodes: { [SEPOLIA_ID]: 'http://localhost:8545' },
      output: null,
      receipt: null,
      question: null,
      refusal: null,
      verification: null,
      search: null,
      example: { status: 'idle' },
    })
  })
})

describe('the Verify page, on files it does not take as they come', () => {
  it('asks which of two files is the receipt when their names do not tell, and reads neither', async () => {
    const node = nodeWithTheRecord()
    const page = pageWith(node)
    const first = receiptFile(undefined, 'totals.json')
    const second = outputFile('summary.json')

    await page.give('output', [first, second])

    expect(page.getState().question).toEqual([first, second])
    expect(page.getState().output).toBeNull()
    expect(page.getState().receipt).toBeNull()
    expect(node.calls).toHaveLength(0)

    await page.answer(0)

    expect(page.getState().question).toBeNull()
    expect(page.getState().receipt).toMatchObject({ name: 'totals.json', status: 'ready' })
    expect(page.getState().output).toMatchObject({ name: 'summary.json', status: 'ready' })
    expect(page.getState().verification?.proved?.time).toBe(RECORDED_AT)
  })

  it('takes the other one as the receipt when the visitor says so', async () => {
    const page = pageWith(nodeWithTheRecord())

    await page.give('receipt', [outputFile('summary.json'), receiptFile(undefined, 'totals.json')])
    await page.answer(1)

    expect(page.getState().receipt).toMatchObject({ name: 'totals.json', status: 'ready' })
    expect(page.getState().output).toMatchObject({ name: 'summary.json', status: 'ready' })
  })

  it('forgets the question when the visitor hands over something else', async () => {
    const page = pageWith(fakeFetch())
    await page.give('output', [outputFile('a.json'), outputFile('b.json')])

    await page.give('output', [outputFile()])

    expect(page.getState().question).toBeNull()
    expect(page.getState().output).toMatchObject({ name: 'reconciliation.csv' })
  })

  it('takes nothing of three files, and says why', async () => {
    const page = pageWith(fakeFetch())
    await page.give('output', [outputFile()])

    await page.give('output', [outputFile('a.csv'), outputFile('b.csv'), receiptFile()])

    expect(page.getState().refusal).toBe('Hand over one output and its receipt: two files at most, not 3.')
    expect(page.getState().output).toMatchObject({ name: 'reconciliation.csv' })
    expect(page.getState().receipt).toBeNull()

    await page.give('receipt', [receiptFile()])

    expect(page.getState().refusal).toBeNull()
  })

  it('does not read a receipt over 1 MB', async () => {
    let read = false
    const large = {
      name: 'large.receipt.json',
      size: MAX_RECEIPT_BYTES + 1,
      arrayBuffer: async () => {
        read = true
        return new ArrayBuffer(0)
      },
    } as File
    const page = pageWith(fakeFetch())

    await page.give('receipt', [large])

    expect(page.getState().receipt).toEqual({
      name: 'large.receipt.json',
      size: MAX_RECEIPT_BYTES + 1,
      status: 'refused',
      reason: 'This file is larger than 1 MB. A receipt is a few kilobytes, so the page does not read this one.',
    })
    expect(read).toBe(false)
  })

  it('reads a receipt of exactly 1 MB', async () => {
    const page = pageWith(fakeFetch())
    const padded = new File([receipt, ' '.repeat(MAX_RECEIPT_BYTES - receipt.length)], 'padded.receipt.json')

    await page.give('receipt', [padded])

    expect(page.getState().receipt).toMatchObject({ size: MAX_RECEIPT_BYTES, status: 'ready' })
  })

  it('does not hash an output over 100 MB, and points to the script', async () => {
    const large = { name: 'backup.tar', size: MAX_FILE_BYTES + 1, arrayBuffer: () => Promise.reject(new Error('read')) } as File
    const page = pageWith(fakeFetch())

    await page.load(large, receiptFile())

    expect(page.getState().output).toEqual({
      name: 'backup.tar',
      size: MAX_FILE_BYTES + 1,
      status: 'refused',
      reason:
        'This file is larger than 100 MB. The page has to hold a whole file in memory to hash it, ' +
        'so it stops there: for a larger file use tools/verify_receipt.py.',
    })
    expect(page.getState().verification).toBeNull()
  })

  it.each(['output', 'receipt'] as const)('says so when the %s cannot be read', async (slot) => {
    const folder = { name: 'a folder', size: 0, arrayBuffer: () => Promise.reject(new Error('NotFoundError')) } as File
    const page = pageWith(fakeFetch())

    await page.give(slot, [folder])

    expect(page.getState()[slot]).toEqual({
      name: 'a folder',
      size: 0,
      status: 'refused',
      reason: 'This file could not be read.',
    })
  })
})

describe('the Verify page, with the file alone', () => {
  /** SHA-256(0x00 || digest): what the registry holds for an output recorded on its own. */
  const ROOT_OF_ONE = ROOT_OF_OUTPUT

  it('is the case of an output that is hashed, with no file given as its receipt', async () => {
    const page = pageWith(nodeWithTheRecord())
    expect(fileIsAlone(page.getState())).toBe(false)

    await page.give('output', [outputFile()])
    expect(fileIsAlone(page.getState())).toBe(true)

    // A file that was not taken as a receipt is still in its place: the page shows why, not a search.
    await page.give('receipt', [{ name: 'large.json', size: MAX_RECEIPT_BYTES + 1 } as File])
    expect(page.getState().receipt).toMatchObject({ status: 'refused' })
    expect(fileIsAlone(page.getState())).toBe(false)

    page.remove('receipt')
    expect(fileIsAlone(page.getState())).toBe(true)

    await page.give('receipt', [receiptFile()])
    expect(fileIsAlone(page.getState())).toBe(false)

    page.remove('output')
    expect(fileIsAlone(page.getState())).toBe(false)
  })

  it('does not look for a record on its own: the search starts when the visitor asks', async () => {
    const node = fakeFetch()
    const page = pageWith(node)

    await page.give('output', [outputFile()])

    expect(page.getState().output).toMatchObject({ status: 'ready' })
    expect(toHex((page.getState().output as { digest: Uint8Array }).digest)).toBe(DIGEST_OF_OUTPUT)
    expect(page.getState().search).toBeNull()
    expect(page.getState().verification).toBeNull()
    expect(node.calls).toHaveLength(0)
  })

  it('looks for the root of a run of one, under each address it knows', async () => {
    const node = nodeWithTheRecord()
    const page = pageWith(node)
    await page.give('output', [outputFile()])
    const seen = statesOf(page)

    await page.search()

    expect(seen[0].search).toEqual({ status: 'running' })
    expect(page.getState().search).toEqual({
      status: 'done',
      found: [
        {
          deployment: sepolia,
          anchorer: { address: RELAYER, name: 'the relayer of the Ancorhash demo' },
          time: RECORDED_AT,
        },
      ],
      unread: [],
    })
    expect(methodsOf(node)).toEqual(['eth_chainId', 'eth_call'])
    expect(node.calls.map((call) => call.url)).toEqual([NODE, NODE])
    expect(bodyOf(node.calls[1])).toMatchObject({
      params: [
        {
          to: '0x929673bd5629c84453aa1d2d733aa31836e62fce',
          data: `0x217a828a${ROOT_OF_ONE.slice(2)}000000000000000000000000${RELAYER.slice(2).toLowerCase()}`,
        },
        'latest',
      ],
    })
  })

  it('says that it found no record of the file alone', async () => {
    const page = pageWith(fakeNode({ eth_chainId: [SEPOLIA], eth_call: [uint256(0)] }))
    // An output of the run of docs/examples: the registry holds the root of the run, not a record of this file.
    await page.give('output', [new File([readBytes(inRepository('docs', 'examples', 'run', 'summary.json'))], 'summary.json')])

    await page.search()

    expect(page.getState().search).toEqual({ status: 'done', found: [], unread: [] })
  })

  it.each([
    ['does not answer', fakeFetch(networkFailure()), 'the node did not answer eth_chainId: Failed to fetch'],
    // There is no receipt here: the page says which chain it was looking on.
    ['serves another chain', fakeNode({ eth_chainId: ['0x1'] }), 'the node serves chain 1, not chain 11155111'],
    [
      'answers something that is not a time',
      fakeNode({ eth_chainId: [SEPOLIA], eth_call: [uint256(2n ** 200n)] }),
      `the registry answered ${2n ** 200n}, which is not a time`,
    ],
  ])('says which chain it could not read when its node %s: there may be a record', async (_, node, reason) => {
    const page = pageWith(node)
    await page.give('output', [outputFile()])

    await page.search()

    expect(page.getState().search).toEqual({ status: 'done', found: [], unread: [{ deployment: sepolia, reason }] })
  })

  it('looks again when asked to, through the node the visitor gave', async () => {
    const node = fakeNode({ eth_chainId: [networkFailure(), SEPOLIA], eth_call: [uint256(RECORDED_AT)] })
    const page = pageWith(node)
    await page.give('output', [outputFile()])
    await page.search()

    page.setNode(SEPOLIA_ID, 'http://localhost:8545')
    await page.search()

    expect(page.getState().search).toMatchObject({ status: 'done', found: [{ time: RECORDED_AT }], unread: [] })
    expect(node.calls.map((call) => call.url)).toEqual([NODE, 'http://localhost:8545', 'http://localhost:8545'])
  })

  it('does not search without a file, nor when there is a receipt to check instead', async () => {
    const node = nodeWithTheRecord()
    const page = pageWith(node)

    await page.search()
    expect(page.getState().search).toBeNull()

    await page.load(outputFile(), receiptFile())
    const calls = node.calls.length
    await page.search()

    expect(page.getState().search).toBeNull()
    expect(node.calls).toHaveLength(calls)
  })

  it('leaves the search for the four checks when the receipt arrives', async () => {
    const node = fakeNode({ eth_chainId: [SEPOLIA, SEPOLIA], eth_call: [uint256(RECORDED_AT), uint256(RECORDED_AT)] })
    const page = pageWith(node)
    await page.give('output', [outputFile()])
    await page.search()

    await page.give('receipt', [receiptFile()])

    expect(page.getState().search).toBeNull()
    expect(page.getState().verification?.proved?.time).toBe(RECORDED_AT)
  })

  it('forgets what it found when the file changes', async () => {
    const page = pageWith(nodeWithTheRecord())
    await page.give('output', [outputFile()])
    await page.search()

    await page.give('output', [new File(['another file'], 'another.txt')])

    expect(page.getState().search).toBeNull()
  })

  it('gives up the search when the file is replaced, and ends it quietly', async () => {
    const node = fakeFetch(rpc(SEPOLIA), neverAnswered)
    const page = pageWith(node)
    await page.give('output', [outputFile()])

    const searching = page.search()
    await vi.waitFor(() => expect(node.calls).toHaveLength(2))
    await page.give('output', [new File(['another file'], 'another.txt')])

    expect(node.calls[1].init?.signal?.aborted).toBe(true)
    await expect(searching).resolves.toBeUndefined()
    expect(page.getState().search).toBeNull()
  })

  it('drops what the node answers about a file that has been replaced since', async () => {
    const late = deferred<Response>()
    const page = pageWith(fakeFetch(rpc(SEPOLIA), () => late.promise))
    await page.give('output', [outputFile()])

    const searching = page.search()
    await vi.waitFor(() => expect(page.getState().search).toEqual({ status: 'running' }))
    await page.give('output', [new File(['another file'], 'another.txt')])
    late.resolve(rpc(uint256(RECORDED_AT)))
    await searching

    // The record is of the first file: of the one on the page, nothing was asked.
    expect(page.getState().output).toMatchObject({ name: 'another.txt' })
    expect(page.getState().search).toBeNull()
  })
})

describe('the sample of the Verify page', () => {
  function site(node: FakeFetch) {
    const files = fakeFiles({ [EXAMPLE.output.url]: output, [EXAMPLE.receipt.url]: receipt })
    const network = fakeNetwork({ 'https://site.example/': files, [NODE]: node })
    return { files, network, page: createVerifyPage({ fetch: network.fetch, example: EXAMPLE }) }
  }

  it('is not loaded until the visitor asks for it', () => {
    const { network } = site(nodeWithTheRecord())

    expect(network.calls).toHaveLength(0)
  })

  it('comes from the site as bytes, under the names of docs/examples, and goes through the four checks', async () => {
    const { files, network, page } = site(nodeWithTheRecord())
    const seen = statesOf(page)

    await page.loadExample()

    expect(seen[0].example).toEqual({ status: 'loading' })
    expect(files.calls.map((call) => call.url).sort()).toEqual([EXAMPLE.output.url, EXAMPLE.receipt.url])
    const state = page.getState()
    expect(state.example).toEqual({ status: 'idle' })
    expect(state.output).toMatchObject({ name: 'reconciliation.csv', size: output.length, status: 'ready' })
    expect(state.receipt).toMatchObject({ name: 'reconciliation.receipt.json', size: receipt.length, status: 'ready' })
    expect(checksOf(state).map(({ status }) => status)).toEqual(['passed', 'passed', 'passed', 'passed'])
    expect(state.verification?.proved?.time).toBe(RECORDED_AT)
    // The files of the site, then the node: nothing else.
    expect(network.calls.map((call) => call.url).sort()).toEqual([NODE, NODE, EXAMPLE.output.url, EXAMPLE.receipt.url].sort())
  })

  it('is hashed as the bytes it is made of, not as text read from them', async () => {
    // The same sample saved by an editor that ends lines as Windows does: other bytes, another digest.
    const windows = utf8(new TextDecoder().decode(output).replaceAll('\n', '\r\n'))
    const files = fakeFiles({ [EXAMPLE.output.url]: windows, [EXAMPLE.receipt.url]: receipt })
    const page = createVerifyPage({ fetch: files.fetch, example: EXAMPLE })

    await page.loadExample()

    expect(page.getState().output).toMatchObject({ size: windows.length, status: 'ready' })
    expect(checksOf(page.getState())[0]).toEqual({
      status: 'failed',
      reason: 'the file does not match the digest in the receipt',
    })
  })

  it.each([
    ['is not on the site', fakeFiles({ [EXAMPLE.output.url]: output })],
    ['cannot be reached', fakeFetch(networkFailure(), networkFailure())],
  ])('says so when it %s, and leaves the page as it was', async (_, files) => {
    const page = createVerifyPage({ fetch: files.fetch, example: EXAMPLE })

    await page.loadExample()

    expect(page.getState().example).toEqual({
      status: 'failed',
      reason: 'The sample could not be loaded. Reload the page to try again.',
    })
    expect(page.getState().output).toBeNull()
    expect(page.getState().receipt).toBeNull()
  })

  it('is asked for with fetch called as a function: a browser would refuse a method of another object', async () => {
    const { fetch, seen } = fetchThatKnowsItsReceiver(() => new Response(output))
    const page = createVerifyPage({ fetch, example: EXAMPLE })

    await page.loadExample()

    expect(seen.receiver).toBeUndefined()
  })
})

describe('what the four checks come to', () => {
  async function verdictOn(node: FakeFetch, file: File, itsReceipt: File) {
    const page = pageWith(node)
    await page.load(file, itsReceipt)
    return verdictOf(page.getState().verification!)
  }

  it('is what was proved, when all four passed', async () => {
    expect(await verdictOn(nodeWithTheRecord(), outputFile(), receiptFile())).toEqual({
      kind: 'proved',
      proved: {
        time: RECORDED_AT,
        deployment: sepolia,
        anchorer: RELAYER,
        anchorerName: 'the relayer of the Ancorhash demo',
        receiptHasTime: true,
      },
    })
  })

  it('is the check that failed, by its number, and why', async () => {
    expect(await verdictOn(fakeFetch(), new File([output, '\n'], 'reconciliation.csv'), receiptFile())).toEqual({
      kind: 'failed',
      check: 1,
      reason: 'the file does not match the digest in the receipt',
    })
    expect(await verdictOn(fakeFetch(), outputFile(), receiptFile({ root: RUN_OF_THREE.root }))).toEqual({
      kind: 'failed',
      check: 2,
      reason: 'the proof does not lead to the root in the receipt',
    })
    expect(await verdictOn(fakeFetch(), outputFile(), receiptFile({ chain_id: 1 }))).toMatchObject({ kind: 'failed', check: 3 })
    expect(
      await verdictOn(fakeNode({ eth_chainId: [SEPOLIA], eth_call: [uint256(0)] }), outputFile(), receiptFile()),
    ).toEqual({ kind: 'failed', check: 4, reason: 'the registry has no record of it under this anchorer' })
  })

  it('is that the receipt cannot be read, when none of the four was made', async () => {
    expect(await verdictOn(fakeFetch(), outputFile(), receiptFile({ version: 2 }))).toEqual({
      kind: 'unreadable',
      reason: 'this page reads receipts of version 1, not 2',
    })
  })

  it('is that the record could not be checked, when the node gave nothing to go on', async () => {
    expect(await verdictOn(fakeFetch(networkFailure()), outputFile(), receiptFile())).toEqual({
      kind: 'unchecked',
      reason: 'the node did not answer eth_chainId: Failed to fetch',
    })
  })

  it('is not there yet while the node is asked', async () => {
    const page = pageWith(fakeFetch(rpc(SEPOLIA), neverAnswered))

    void page.load(outputFile(), receiptFile())
    await vi.waitFor(() => expect(page.getState().verification).not.toBeNull())

    expect(verdictOf(page.getState().verification!)).toEqual({ kind: 'checking' })
  })
})
