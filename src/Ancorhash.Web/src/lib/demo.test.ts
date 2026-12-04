import { readFileSync } from 'node:fs'
import { afterEach, beforeAll, describe, expect, it, vi } from 'vitest'
import {
  SEPOLIA,
  bodyOf,
  fakeClock,
  fakeFetch,
  fakeNode,
  fetchThatKnowsItsReceiver,
  json,
  methodsOf,
  networkFailure,
  timeout,
  uint256,
} from '../test/fakes.ts'
import type { Answer } from '../test/fakes.ts'
import { inRepository, readBytes } from '../test/repository.ts'
import { utf8 } from '../test/vectors.ts'
import { checkRecord } from './chain.ts'
import {
  DemoError,
  MAX_WAIT_MS,
  POLL_INTERVAL_MS,
  demoChains,
  notarizeDemo,
  receiptFileName,
  receiptText,
  systemClock,
  waitForRecord,
} from './demo.ts'
import { NodeError, VerificationError } from './errors.ts'
import { sha256 } from './hash.ts'
import { toHex } from './hex.ts'
import { checkReceipt, decodeReceipt } from './receipt.ts'
import type { Receipt } from './receipt.ts'

const API = 'https://api.example'
const SEPOLIA_ID = 11155111

/**
 * docs/examples/reconciliation.receipt.json is what the API answered when
 * reconciliation.csv was recorded on Sepolia: the response of /notarize as it
 * came, with status and already_anchored. The demo answers in the same shape.
 */
const output = readBytes(inRepository('docs', 'examples', 'reconciliation.csv'))
const digest = await sha256(output)
const example: Record<string, unknown> = JSON.parse(
  readFileSync(inRepository('docs', 'examples', 'reconciliation.receipt.json'), 'utf8'),
)
const RECORDED_AT = 1796211372

/** What the demo answers for the file: its receipt is for "demo", the only name the API is given. */
function answer(changes: Record<string, unknown> = {}): Record<string, unknown> {
  return { ...example, document_id: 'demo', ...changes }
}

function pendingAnswer(changes: Record<string, unknown> = {}): Record<string, unknown> {
  return answer({ status: 'pending', anchored_at: null, anchored_at_unix: null, ...changes })
}

const request = { digest, chainId: SEPOLIA_ID, turnstileToken: 'a-turnstile-token', fileName: 'reconciliation.csv' }

/** Why the client stopped: the error itself when it is not one of the demo. */
async function failureOf(attempt: Promise<unknown>): Promise<DemoError> {
  const failure = await attempt.then(
    () => {
      throw new Error('the request succeeded')
    },
    (error: unknown) => error,
  )
  if (!(failure instanceof DemoError)) throw failure
  return failure
}

/** A request that stays on its way until its signal stops it. */
const neverAnswered: Answer = (call) =>
  new Promise<Response>((_, reject) => {
    call.init?.signal?.addEventListener('abort', () => reject(call.init?.signal?.reason))
  })

describe('demoChains', () => {
  const chains = {
    status: 'success',
    chains: [{ chain_id: SEPOLIA_ID, name: 'Ethereum Sepolia', estimated_cost_usd: 0, is_free: true }],
  }

  it('asks the API for the networks of the demo', async () => {
    const api = fakeFetch(json(chains))

    expect(await demoChains(API, api)).toEqual([{ chainId: SEPOLIA_ID, name: 'Ethereum Sepolia' }])

    const [call] = api.calls
    expect(call.url).toBe('https://api.example/api/v1/demo/chains')
    expect(call.init?.method).toBeUndefined()
    expect(call.init?.body).toBeUndefined()
    expect(call.init?.signal).toBeInstanceOf(AbortSignal)
  })

  it('leaves out a network where the site knows no registry: its receipt could not be checked', async () => {
    const api = fakeFetch(
      json({
        status: 'success',
        chains: [
          { chain_id: 17000, name: 'Another test network', estimated_cost_usd: 0, is_free: true },
          ...chains.chains,
        ],
      }),
    )

    expect(await demoChains(API, api)).toEqual([{ chainId: SEPOLIA_ID, name: 'Ethereum Sepolia' }])
  })

  it('returns no network when the API has none', async () => {
    expect(await demoChains(API, fakeFetch(json({ status: 'success', chains: [] })))).toEqual([])
  })

  it.each([
    ['is not JSON', new Response('<html>')],
    ['is not an object', json([])],
    ['has no chains', json({ status: 'success' })],
    ['has chains that are not a list', json({ status: 'success', chains: {} })],
    ['has a chain without a name', json({ status: 'success', chains: [{ chain_id: SEPOLIA_ID }] })],
    ['has a chain whose id is a string', json({ status: 'success', chains: [{ chain_id: '11155111', name: 'Sepolia' }] })],
  ])('says that it cannot read an answer that %s', async (_, response) => {
    const api = fakeFetch(response)

    const failure = await failureOf(demoChains(API, api))

    expect(failure.kind).toBe('unreadable')
    expect(failure.status).toBe(200)
    expect(failure.message).toBe(
      'The Ancorhash API answered with something this page cannot read. Reload the page to try again.',
    )
  })

  it('says what to do when the API cannot be reached', async () => {
    const api = fakeFetch(networkFailure())

    const failure = await failureOf(demoChains(API, api))

    expect(failure.kind).toBe('network')
    expect(failure.status).toBeUndefined()
    expect(failure.message).toBe('The Ancorhash API cannot be reached. Check your connection and reload the page.')
    expect(api.calls).toHaveLength(1)
  })

  it('says what to do when the API takes too long', async () => {
    const api = fakeFetch(timeout())

    const failure = await failureOf(demoChains(API, api))

    expect(failure.kind).toBe('timeout')
    expect(failure.message).toBe('The Ancorhash API did not answer in time. Reload the page to try again.')
    expect(api.calls).toHaveLength(1)
  })

  it('says what the API says when it answers with an error', async () => {
    const api = fakeFetch(json({ status: 'error', detail: 'Internal error. Sending the same request again is safe.' }, 500))

    const failure = await failureOf(demoChains(API, api))

    expect(failure.kind).toBe('api')
    expect(failure.status).toBe(500)
    expect(failure.message).toBe('Internal error. Sending the same request again is safe.')
    expect(api.calls).toHaveLength(1)
  })
})

describe('notarizeDemo, on what it sends', () => {
  it('sends the digest, the chain id, the token and "demo", and nothing else', async () => {
    const api = fakeFetch(json(answer()))

    await notarizeDemo(API, request, api)

    const [call] = api.calls
    expect(call.url).toBe('https://api.example/api/v1/demo/notarize')
    expect(call.init?.method).toBe('POST')
    expect(call.init?.headers).toEqual({ 'Content-Type': 'application/json' })
    expect(bodyOf(call)).toEqual({
      document_id: 'demo',
      document_hash: '0xc192097aec2e34394b364b18dbab3d49c8eeeb1e3c075c0d2065dafe926c4a46',
      chain_id: SEPOLIA_ID,
      turnstile_token: 'a-turnstile-token',
    })
    expect(call.init?.signal).toBeInstanceOf(AbortSignal)
  })

  it('calls fetch as a function, never as a method of the options: a browser would refuse', async () => {
    const { fetch, seen } = fetchThatKnowsItsReceiver(() => json(answer()))

    await notarizeDemo(API, request, { fetch })

    expect(seen.receiver).toBeUndefined()
  })

  it('keeps the name of the file in the browser', async () => {
    const api = fakeFetch(json(answer()))

    await notarizeDemo(API, { ...request, fileName: 'payroll of March.xlsx' }, api)

    const [call] = api.calls
    expect(call.url).not.toContain('payroll')
    expect(call.init?.body).not.toContain('payroll')
    expect(JSON.stringify(call.init?.headers)).not.toContain('payroll')
  })
})

describe('notarizeDemo, on a record', () => {
  it('gives the receipt to download: the answer without status and already_anchored, under the name of the file', async () => {
    const outcome = await notarizeDemo(API, request, fakeFetch(json(answer())))

    // The receipt of the repository is the answer of the API as it came: without
    // the two fields that describe the request, it is the receipt to download.
    const { status: _, already_anchored: __, ...receipt } = example
    expect(outcome).toEqual({ status: 'recorded', receipt, alreadyAnchored: false })
    expect(Object.keys(outcome.receipt)).toEqual(Object.keys(receipt))
    expect(outcome.receipt.document_id).toBe('reconciliation.csv')
  })

  it('says when the file was already recorded: there is no transaction, and the time is the first one', async () => {
    const api = fakeFetch(json(answer({ already_anchored: true, tx_hash: null, explorer_url: null })))

    const outcome = await notarizeDemo(API, request, api)

    expect(outcome.status).toBe('recorded')
    expect(outcome).toMatchObject({ alreadyAnchored: true })
    expect(outcome.receipt.tx_hash).toBeNull()
    expect(outcome.receipt.anchored_at_unix).toBe(RECORDED_AT)
  })

  it('names the receipt after any file, also one whose name JSON has to escape', async () => {
    const fileName = 'a "quoted" name\\with\ttabs — and ünicode.pdf'

    const outcome = await notarizeDemo(API, { ...request, fileName }, fakeFetch(json(answer())))

    const saved = decodeReceipt(utf8(receiptText(outcome.receipt))) as Receipt
    expect(saved.document_id).toBe(fileName)
    await checkReceipt(saved, digest)
  })

  it('gives a receipt without a time when the transaction is still pending', async () => {
    const outcome = await notarizeDemo(API, request, fakeFetch(json(pendingAnswer(), 202)))

    expect(outcome.status).toBe('pending')
    expect(outcome.receipt.anchored_at).toBeNull()
    expect(outcome.receipt.anchored_at_unix).toBeNull()
    expect(outcome.receipt.tx_hash).toBe(example.tx_hash)
    expect(outcome.receipt.document_id).toBe('reconciliation.csv')
    expect(outcome.receipt).not.toHaveProperty('status')
    expect(outcome.receipt).not.toHaveProperty('already_anchored')
  })
})

describe('notarizeDemo, on a receipt that does not pass the checks of the page', () => {
  it.each([
    [
      'is for another file',
      { digest: '0x550c155c0bf2de10ae14412b0085913e4cc7adb020fbd09ae893844954cc62ed' },
      'the file does not match the digest in the receipt',
    ],
    ['is of another version', { version: 2 }, 'this page reads receipts of version 1, not 2'],
    ['has no proof', { proof: null }, 'the receipt has no proof'],
    [
      'has a proof that does not lead to its root',
      { root: '0x8daa911e4e145d7e020e1bdc2085c6752ca1dbb00ba4a959b920627b78445eb2' },
      'the proof does not lead to the root in the receipt',
    ],
    [
      'has the digest as it is for a root',
      { root: '0xc192097aec2e34394b364b18dbab3d49c8eeeb1e3c075c0d2065dafe926c4a46' },
      'the proof does not lead to the root in the receipt',
    ],
    [
      'names another registry',
      { registry: '0xA2642Fb7fd209B3d7b875A2B88e2b3BF8d32EA7B' },
      'the receipt names the registry 0xa2642fb7fd209b3d7b875a2b88e2b3bf8d32ea7b, ' +
        'but AncorhashRegistry on chain 11155111 is 0x929673bd5629c84453aa1d2d733aa31836e62fce',
    ],
    [
      'is for a chain where the page knows no registry',
      { chain_id: 1 },
      'this page knows no AncorhashRegistry on chain 1: ' +
        'for a deployment of your own, use tools/verify_receipt.py with --registry',
    ],
    ['has no anchorer', { anchorer: null }, "the receipt has no 'anchorer' field"],
  ])('gives nothing to download when the receipt %s', async (_, changes, reason) => {
    for (const response of [json(answer(changes)), json(pendingAnswer(changes), 202)]) {
      const api = fakeFetch(response)

      const failure = await failureOf(notarizeDemo(API, request, api))

      expect(failure.kind).toBe('receipt')
      expect(failure.status).toBe(response.status)
      expect(failure.message).toBe(
        `The receipt that the Ancorhash API returned does not pass the checks of this page (${reason}), ` +
          'so there is nothing to download.',
      )
      expect(api.calls).toHaveLength(1)
    }
  })
})

describe('notarizeDemo, on an answer it cannot read', () => {
  it.each([
    ['is not JSON', new Response('<html>')],
    ['is a list', json([answer()])],
    ['is empty', new Response(null, { status: 204 })],
    ['says that the record is there and has no time', json(answer({ anchored_at: null, anchored_at_unix: null }))],
    ['has a time that is a string', json(answer({ anchored_at_unix: '1796211372' }))],
    ['has a time that is not a whole number of seconds', json(answer({ anchored_at_unix: 1796211372.5 }))],
    ['has zero for a time, which is what the registry holds when there is no record', json(answer({ anchored_at_unix: 0 }))],
    ['has a time in words that is not a string', json(answer({ anchored_at: 1796211372 }))],
    ['does not say whether the file was already recorded', json(answer({ already_anchored: undefined }))],
    ['has a transaction that is not a hash', json(answer({ tx_hash: 'javascript:alert(1)' }))],
    ['has no tx_hash, which is null when there is no transaction', json(answer({ tx_hash: undefined }))],
    ['has a link that is not a string', json(answer({ explorer_url: 42 }))],
    ['says that the transaction is pending and has a time', json(pendingAnswer({ anchored_at_unix: RECORDED_AT }), 202)],
    ['has a status the page does not expect', json(answer(), 201)],
  ])('says so when the answer %s', async (_, response) => {
    const api = fakeFetch(response)

    const failure = await failureOf(notarizeDemo(API, request, api))

    expect(failure.kind).toBe('unreadable')
    expect(failure.status).toBe(response.status)
    expect(failure.message).toBe(
      'The Ancorhash API answered with something this page cannot read, so there is no receipt to download. ' +
        'Try again: a file that is already recorded is not recorded twice.',
    )
    expect(api.calls).toHaveLength(1)
  })

  // The receipt is a good one, of a record that is there: but the page asked
  // for a record on one network, and this is not the answer to its request.
  it.each([
    ['a record', () => json(answer())],
    ['a transaction that is still pending', () => json(pendingAnswer(), 202)],
  ])('says so when the answer is %s on another network than the one it asked for', async (_, response) => {
    const api = fakeFetch(response())
    const onAnotherNetwork = { ...request, chainId: 17000 }

    const failure = await failureOf(notarizeDemo(API, onAnotherNetwork, api))

    expect(failure.kind).toBe('unreadable')
    expect(failure.message).toBe(
      'The Ancorhash API answered with something this page cannot read, so there is no receipt to download. ' +
        'Try again: a file that is already recorded is not recorded twice.',
    )
    expect(api.calls).toHaveLength(1)
  })
})

describe('notarizeDemo, on an error', () => {
  // The sentences of the API, as src/Ancorhash.Api writes them: the page shows them as they are.
  it.each([
    [429, 'Too many requests from this address. Try again in a minute.'],
    [429, 'The demo has reached its daily limit. Try again later.'],
    [403, 'The anti-bot check failed. Reload the page and try again.'],
    [400, 'chain_id is required and must be a positive integer (EIP-155).'],
    [413, 'The request body is too large: the limit is 16384 bytes.'],
    [500, 'The transaction failed. Sending the same request again is safe.'],
    [500, 'Internal error. Sending the same request again is safe.'],
    [502, 'The blockchain node could not be reached. Try again later.'],
  ])('says what the API says: HTTP %i, %s', async (status, detail) => {
    const api = fakeFetch(json({ status: 'error', detail }, status))

    const failure = await failureOf(notarizeDemo(API, request, api))

    expect(failure.kind).toBe('api')
    expect(failure.status).toBe(status)
    expect(failure.message).toBe(detail)
    expect(api.calls).toHaveLength(1)
  })

  it.each([
    ['an HTML page', new Response('<html>Service Unavailable</html>', { status: 503 })],
    ['nothing', new Response(null, { status: 503 })],
    ['JSON without a detail', json({ status: 'error' }, 503)],
    ['an empty detail', json({ status: 'error', detail: '  ' }, 503)],
    ['a detail that is not a sentence', json({ status: 'error', detail: { code: 503 } }, 503)],
    ['a list', json(['error'], 503)],
  ])('has a sentence of its own when the error comes with %s', async (_, response) => {
    const api = fakeFetch(response)

    const failure = await failureOf(notarizeDemo(API, request, api))

    expect(failure.kind).toBe('api')
    expect(failure.status).toBe(503)
    expect(failure.message).toBe(
      'The Ancorhash API answered HTTP 503 and did not say why. Try again in a few minutes.',
    )
    expect(api.calls).toHaveLength(1)
  })

  it('has a sentence of its own when no answer comes: the network, or CORS', async () => {
    const api = fakeFetch(networkFailure())

    const failure = await failureOf(notarizeDemo(API, request, api))

    expect(failure.kind).toBe('network')
    expect(failure.status).toBeUndefined()
    expect(failure.message).toBe(
      'The request did not reach the Ancorhash API, or its answer was lost. ' +
        'Check your connection and try again: a file that is already recorded is not recorded twice.',
    )
  })

  it('has a sentence of its own when the answer takes too long', async () => {
    const api = fakeFetch(timeout())

    const failure = await failureOf(notarizeDemo(API, request, api))

    expect(failure.kind).toBe('timeout')
    expect(failure.status).toBeUndefined()
    expect(failure.message).toBe(
      'The Ancorhash API did not answer in time. The file may have been recorded all the same: ' +
        'try again in a few minutes, a file that is already recorded is not recorded twice.',
    )
  })

  // A token is good for one request, and each request that passes Turnstile
  // counts against the ceiling of the day: trying again is for the visitor.
  it.each([
    ['the network fails', networkFailure()],
    ['the answer takes too long', timeout()],
    ['the API fails', json({ status: 'error', detail: 'Internal error.' }, 500)],
    ['the node of the API cannot be reached', json({ status: 'error', detail: 'Try again later.' }, 502)],
    ['the address is over its limit', json({ status: 'error', detail: 'Try again in a minute.' }, 429)],
  ])('never tries again on its own when %s', async (_, response) => {
    const api = fakeFetch(response)

    await failureOf(notarizeDemo(API, request, api))

    expect(api.calls).toHaveLength(1)
  })

  it('stops with the reason of the page when the page gives the request up', async () => {
    const page = new AbortController()
    const api = fakeFetch(neverAnswered)

    const sending = notarizeDemo(API, request, { ...api, signal: page.signal })
    page.abort(new Error('the visitor left'))

    await expect(sending).rejects.toThrow('the visitor left')
    await expect(sending).rejects.not.toBeInstanceOf(DemoError)
  })
})

describe('waitForRecord', () => {
  const NOT_YET = uint256(0)
  /** The receipt of a transaction that is still pending, and the one the API gives once the record is there. */
  let pending: Receipt
  let recorded: Receipt

  beforeAll(async () => {
    pending = (await notarizeDemo(API, request, fakeFetch(json(pendingAnswer(), 202)))).receipt
    recorded = (await notarizeDemo(API, request, fakeFetch(json(answer())))).receipt
  })

  it('reads anchoredAt from the node every few seconds, and completes the receipt with the time it reads', async () => {
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: [NOT_YET, NOT_YET, uint256(RECORDED_AT)] })
    const clock = fakeClock()

    const outcome = await waitForRecord(pending, { ...node, clock })

    // The receipt the API gives for the same record, once it is there.
    expect(outcome).toEqual({ status: 'recorded', receipt: recorded })
    expect(methodsOf(node)).toEqual(['eth_chainId', 'eth_call', 'eth_call', 'eth_call'])
    expect(clock.slept).toEqual([POLL_INTERVAL_MS, POLL_INTERVAL_MS])
    expect(POLL_INTERVAL_MS).toBe(5_000)
  })

  it('writes the time as the API does, without milliseconds, and leaves the rest as it is', async () => {
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: [uint256(RECORDED_AT)] })

    const outcome = await waitForRecord(pending, { ...node, clock: fakeClock() })

    expect(outcome.status).toBe('recorded')
    const completed = (outcome as { receipt: Receipt }).receipt
    expect(completed.anchored_at).toBe('2026-12-02T11:36:12Z')
    expect(completed.anchored_at_unix).toBe(RECORDED_AT)
    expect(Object.keys(completed)).toEqual(Object.keys(pending))
    expect(receiptText(completed)).toBe(receiptText(recorded))
  })

  it('does not wait when the record is already there', async () => {
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: [uint256(RECORDED_AT)] })
    const clock = fakeClock()

    await waitForRecord(pending, { ...node, clock })

    expect(clock.slept).toEqual([])
  })

  it('reads the record of the receipt, on its registry, through the public node of its chain', async () => {
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: [uint256(RECORDED_AT)] })

    await waitForRecord(pending, { ...node, clock: fakeClock() })

    const [, call] = node.calls
    expect(call.url).toBe('https://ethereum-sepolia-rpc.publicnode.com')
    expect(bodyOf(call)).toMatchObject({
      method: 'eth_call',
      params: [
        {
          to: '0x929673bd5629c84453aa1d2d733aa31836e62fce',
          data:
            '0x217a828a' +
            'b68e06c05c4a93d6203eba707e3e0409694481bd3c7b8807b34fe8db81c255dc' +
            '000000000000000000000000a2642fb7fd209b3d7b875a2b88e2b3bf8d32ea7b',
        },
        'latest',
      ],
    })
  })

  it('reads through another node when it is given one', async () => {
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: [uint256(RECORDED_AT)] })

    await waitForRecord(pending, { ...node, clock: fakeClock(), nodeUrl: 'http://localhost:8545' })

    expect(node.calls.map((call) => call.url)).toEqual(['http://localhost:8545', 'http://localhost:8545'])
  })

  it('gives up after two minutes without a record', async () => {
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: Array.from({ length: 30 }, () => NOT_YET) })
    const clock = fakeClock()

    const outcome = await waitForRecord(pending, { ...node, clock })

    expect(outcome).toEqual({ status: 'timeout', lastError: undefined })
    expect(MAX_WAIT_MS).toBe(120_000)
    expect(clock.now()).toBe(MAX_WAIT_MS)
    // One read at the start, then one every five seconds up to the two minutes.
    expect(methodsOf(node).filter((method) => method === 'eth_call')).toHaveLength(25)
  })

  it('counts the time the node takes to answer', async () => {
    const clock = fakeClock()
    const slow = () => {
      clock.pass(56_000)
      return json({ jsonrpc: '2.0', id: 1, result: NOT_YET })
    }
    const node = fakeFetch(json({ jsonrpc: '2.0', id: 1, result: SEPOLIA }), slow, slow, slow)

    const outcome = await waitForRecord(pending, { ...node, clock })

    // 56 seconds, a pause of 5, 56 seconds: the next read would start after the two minutes.
    expect(outcome.status).toBe('timeout')
    expect(node.calls).toHaveLength(3)
    expect(clock.slept).toEqual([POLL_INTERVAL_MS])
  })

  it('goes on when the node fails for a while', async () => {
    const node = fakeNode({
      eth_chainId: [networkFailure(), SEPOLIA],
      eth_call: [new Response('slow down', { status: 429 }), timeout(), uint256(RECORDED_AT)],
    })
    const clock = fakeClock()

    const outcome = await waitForRecord(pending, { ...node, clock })

    expect(outcome).toEqual({ status: 'recorded', receipt: recorded })
    expect(methodsOf(node)).toEqual(['eth_chainId', 'eth_chainId', 'eth_call', 'eth_call', 'eth_call'])
    expect(clock.slept).toHaveLength(3)
  })

  it('says why, when it gives up on a node that never answered', async () => {
    const node = fakeFetch(...Array.from({ length: 30 }, () => networkFailure()))

    const outcome = await waitForRecord(pending, { ...node, clock: fakeClock() })

    expect(outcome.status).toBe('timeout')
    const { lastError } = outcome as { lastError: NodeError }
    expect(lastError).toBeInstanceOf(NodeError)
    expect(lastError.message).toBe('the node did not answer eth_chainId: Failed to fetch')
  })

  it('never reads a record from the node of another chain', async () => {
    const node = fakeNode({ eth_chainId: Array.from({ length: 30 }, () => '0x1') })

    const outcome = await waitForRecord(pending, { ...node, clock: fakeClock() })

    expect(outcome.status).toBe('timeout')
    expect((outcome as { lastError: NodeError }).lastError.message).toBe(
      'the node serves chain 1, the receipt is for chain 11155111',
    )
    expect(methodsOf(node)).not.toContain('eth_call')
  })

  it('stops with the reason of the page when the page gives the wait up', async () => {
    const page = new AbortController()
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: [NOT_YET, NOT_YET] })
    const clock = fakeClock()
    const sleep = async (ms: number, signal?: AbortSignal) => {
      page.abort(new Error('the visitor chose another file'))
      await clock.sleep(ms, signal)
    }

    const waiting = waitForRecord(pending, { ...node, clock: { now: clock.now, sleep }, signal: page.signal })

    await expect(waiting).rejects.toThrow('the visitor chose another file')
    expect(methodsOf(node)).toEqual(['eth_chainId', 'eth_call'])
  })

  it('stops with the reason of the page when the page gives up while the node is answering', async () => {
    const page = new AbortController()
    const node = fakeFetch(json({ jsonrpc: '2.0', id: 1, result: SEPOLIA }), neverAnswered)

    const waiting = waitForRecord(pending, { ...node, clock: fakeClock(), signal: page.signal })
    await vi.waitFor(() => expect(node.calls).toHaveLength(2))
    page.abort(new Error('the visitor left'))

    await expect(waiting).rejects.toThrow('the visitor left')
    expect(node.calls).toHaveLength(2)
  })

  it('stops when the registry answers something that is not a time: waiting would not change it', async () => {
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: [uint256(2n ** 200n)] })
    const clock = fakeClock()

    const waiting = waitForRecord(pending, { ...node, clock })

    await expect(waiting).rejects.toThrow(`the registry answered ${2n ** 200n}, which is not a time`)
    await expect(waiting).rejects.not.toBeInstanceOf(NodeError)
    expect(clock.slept).toEqual([])
  })

  it('asks no node about a receipt that does not pass the checks of the page', async () => {
    const node = fakeFetch()
    const another = { ...pending, root: '0x8daa911e4e145d7e020e1bdc2085c6752ca1dbb00ba4a959b920627b78445eb2' }

    const waiting = waitForRecord(another, { ...node, clock: fakeClock() })

    await expect(waiting).rejects.toThrow(VerificationError)
    await expect(waiting).rejects.toThrow('the proof does not lead to the root in the receipt')
    expect(node.calls).toHaveLength(0)
  })

  it('completes a receipt that then verifies against the chain, time included', async () => {
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: [uint256(RECORDED_AT)] })
    const outcome = await waitForRecord(pending, { ...node, clock: fakeClock() })
    const saved = decodeReceipt(utf8(receiptText((outcome as { receipt: Receipt }).receipt)))

    const verifier = fakeNode({ eth_chainId: [SEPOLIA], eth_call: [uint256(RECORDED_AT)] })
    const time = await checkRecord(await checkReceipt(saved, digest), 'https://node.example', verifier)

    expect(time).toBe(RECORDED_AT)
  })
})

describe('the receipt to download', () => {
  it('is JSON as the examples of the repository are written', async () => {
    const { receipt } = await notarizeDemo(API, request, fakeFetch(json(answer())))

    const text = receiptText(receipt)

    expect(text.endsWith('}\n')).toBe(true)
    expect(text).toBe(JSON.stringify(receipt, null, 2) + '\n')
    expect(text).toContain('\n  "document_id": "reconciliation.csv",\n')
    expect(toHex(await sha256(output))).toBe((decodeReceipt(utf8(text)) as Receipt).digest)
  })

  it('is saved under the name of the file, with .receipt.json after it', () => {
    expect(receiptFileName('reconciliation.csv')).toBe('reconciliation.csv.receipt.json')
    expect(receiptFileName('summary.json')).toBe('summary.json.receipt.json')
    expect(receiptFileName('README')).toBe('README.receipt.json')
  })
})

describe('systemClock', () => {
  afterEach(() => {
    vi.useRealTimers()
  })

  it('tells the time of the system', () => {
    vi.useFakeTimers({ now: 1796211372000 })

    expect(systemClock.now()).toBe(1796211372000)
  })

  it('sleeps for as long as it is asked', async () => {
    vi.useFakeTimers()
    let awake = false
    const sleeping = systemClock.sleep(5_000).then(() => {
      awake = true
    })

    await vi.advanceTimersByTimeAsync(4_999)
    expect(awake).toBe(false)
    await vi.advanceTimersByTimeAsync(1)
    await sleeping
    expect(awake).toBe(true)
  })

  it('wakes with the reason of the page when the page gives the wait up', async () => {
    vi.useFakeTimers()
    const page = new AbortController()

    const sleeping = systemClock.sleep(5_000, page.signal)
    page.abort(new Error('the visitor left'))

    await expect(sleeping).rejects.toThrow('the visitor left')
    expect(vi.getTimerCount()).toBe(0)
  })

  it('does not sleep at all when the page has already given up', async () => {
    vi.useFakeTimers()

    await expect(systemClock.sleep(5_000, AbortSignal.abort(new Error('too late')))).rejects.toThrow('too late')
    expect(vi.getTimerCount()).toBe(0)
  })
})
