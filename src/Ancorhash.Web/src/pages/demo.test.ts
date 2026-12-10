import { describe, expect, it, vi } from 'vitest'
import {
  SEPOLIA,
  bodyOf,
  deferred,
  fakeClock,
  fakeFetch,
  fakeNetwork,
  fakeNode,
  json,
  methodsOf,
  networkFailure,
  timeout,
  uint256,
} from '../test/fakes.ts'
import type { Answer, FakeFetch } from '../test/fakes.ts'
import { inRepository, readBytes } from '../test/repository.ts'
import type { DemoConfig } from '../lib/config.ts'
import { MAX_WAIT_MS, POLL_INTERVAL_MS } from '../lib/demo.ts'
import type { Clock } from '../lib/demo.ts'
import { deploymentOf } from '../lib/deployments.ts'
import { MAX_FILE_BYTES, sha256 } from '../lib/hash.ts'
import { toHex } from '../lib/hex.ts'
import { checkReceipt, decodeReceipt } from '../lib/receipt.ts'
import type { Receipt } from '../lib/receipt.ts'
import { createDemoPage, receiptFile, receiptToDownload, recordView, waitingSentence, whatIsMissing } from './demo.ts'
import type { DemoPage, DemoState, DemoStep } from './demo.ts'

const API = 'https://api.example'
const NODE = 'https://ethereum-sepolia-rpc.publicnode.com'
const SEPOLIA_ID = 11155111
const sepolia = deploymentOf(SEPOLIA_ID)!
// The site key of Cloudflare that always passes, for tests.
const SITE_KEY = '1x00000000000000000000AA'
const CONFIG: DemoConfig = { enabled: true, apiBaseUrl: API, turnstileSiteKey: SITE_KEY }

/**
 * docs/examples/reconciliation.receipt.json is what the API answered when
 * reconciliation.csv was recorded on Sepolia. The demo answers in the same
 * shape, for "demo", the only name it is given.
 */
const output = readBytes(inRepository('docs', 'examples', 'reconciliation.csv'))
const digest = await sha256(output)
const DIGEST = '0xc192097aec2e34394b364b18dbab3d49c8eeeb1e3c075c0d2065dafe926c4a46'
const example: Record<string, unknown> = JSON.parse(
  new TextDecoder().decode(readBytes(inRepository('docs', 'examples', 'reconciliation.receipt.json'))),
)
const RECORDED_AT = 1796211372
const RELAYER = '0xA2642Fb7fd209B3d7b875A2B88e2b3BF8d32EA7B'
const TRANSACTION = '0xe39643143f41b7064b3d6816edb6b1d01977e8238838b02dc72700e1d24ab5ab'

/** What GET /api/v1/demo/chains answers. The name is the API's: the page has its own. */
const chains = {
  status: 'success',
  chains: [{ chain_id: SEPOLIA_ID, name: 'Sepolia, as the API calls it', estimated_cost_usd: 0, is_free: true }],
}

function answer(changes: Record<string, unknown> = {}): Record<string, unknown> {
  return { ...example, document_id: 'demo', ...changes }
}

function pendingAnswer(changes: Record<string, unknown> = {}): Record<string, unknown> {
  return answer({ status: 'pending', anchored_at: null, anchored_at_unix: null, ...changes })
}

/** The receipt of the example as the demo gives it for the file: without status and already_anchored. */
function receiptOf(changes: Record<string, unknown> = {}): Receipt {
  const { status: _, already_anchored: __, ...receipt } = { ...example, ...changes }
  return receipt as unknown as Receipt
}

function csv(name = 'reconciliation.csv'): File {
  return new File([output], name)
}

/** A demo whose API gives these answers in order, the first one to the question about its networks. */
function demoWith(options: { api: Answer[]; node?: FakeFetch; clock?: Clock }) {
  const api = fakeFetch(...options.api)
  const node = options.node ?? fakeFetch()
  const clock = options.clock ?? fakeClock()
  const network = fakeNetwork({ [API]: api, [NODE]: node })
  const page = createDemoPage({ config: CONFIG, fetch: network.fetch, clock })
  return { page, api, node, network }
}

/** The home page is open, a file is chosen and Turnstile gave its token: one click from a request. */
async function readyToRecord(page: DemoPage, file = csv()): Promise<void> {
  await page.open()
  await page.choose([file])
  page.tokenIssued('a-turnstile-token')
}

function on(page: DemoPage): Extract<DemoState, { status: 'on' }> {
  const state = page.getState()
  if (state.status !== 'on') throw new Error(`the demo is off: ${state.reason}`)
  return state
}

function stepOf<Name extends DemoStep['step']>(page: DemoPage, name: Name): Extract<DemoStep, { step: Name }> {
  const { step } = on(page)
  if (step.step !== name) throw new Error(`the demo is at "${step.step}", not at "${name}"`)
  return step as Extract<DemoStep, { step: Name }>
}

/** The steps a demo goes through from now on, each one once. */
function stepsOf(page: DemoPage): string[] {
  const seen: string[] = []
  page.subscribe(() => {
    const state = page.getState()
    const step = state.status === 'on' ? state.step.step : 'off'
    if (seen.at(-1) !== step) seen.push(step)
  })
  return seen
}

/** A clock whose sleep lasts until the page gives the wait up. */
function clockThatNeverWakes(): Clock {
  return {
    now: () => 0,
    sleep: (_, signal) =>
      new Promise<void>((_resolve, reject) => {
        signal?.addEventListener('abort', () => reject(signal.reason))
      }),
  }
}

describe('the demo, in a build without its settings', () => {
  const reason = 'The demo is switched off: this build of the site was made without VITE_API_BASE_URL.'

  it('is off, says why in place of the demo, and calls nobody', async () => {
    const network = fakeFetch()
    const page = createDemoPage({ config: { enabled: false, reason }, fetch: network.fetch, clock: fakeClock() })

    await page.open()

    expect(page.getState()).toEqual({ status: 'off', reason })
    expect(network.calls).toHaveLength(0)
  })

  it('takes no file, no token and no request', async () => {
    const network = fakeFetch()
    const page = createDemoPage({ config: { enabled: false, reason }, fetch: network.fetch, clock: fakeClock() })

    await page.choose([csv()])
    page.tokenIssued('a-turnstile-token')
    await page.record()
    await page.readAgain()

    expect(page.getState()).toEqual({ status: 'off', reason })
    expect(network.calls).toHaveLength(0)
  })
})

describe('the demo, when the home page opens', () => {
  it('has called nobody until then: the Verify page opens without a call to the API', () => {
    const { page, network } = demoWith({ api: [json(chains)] })

    expect(page.getState()).toEqual({
      status: 'on',
      siteKey: SITE_KEY,
      networks: null,
      network: null,
      antiBot: { status: 'waiting' },
      attempt: 0,
      step: { step: 'choose', refusal: null },
    })
    expect(network.calls).toHaveLength(0)
  })

  it('asks the API which networks the demo uses, once, however many times the page is opened', async () => {
    const { page, api } = demoWith({ api: [json(chains)] })

    await Promise.all([page.open(), page.open()])
    await page.open()

    expect(api.calls.map((call) => call.url)).toEqual([`${API}/api/v1/demo/chains`])
    expect(on(page).networks).toEqual([sepolia])
    expect(on(page).network).toEqual(sepolia)
  })

  it('names a network as the site does, not as the API does', async () => {
    const { page } = demoWith({ api: [json(chains)] })

    await page.open()

    expect(on(page).network?.name).toBe('Ethereum Sepolia')
    expect(JSON.stringify(page.getState())).not.toContain('as the API calls it')
  })

  it.each([
    [
      'cannot be reached',
      networkFailure(),
      'The Ancorhash API cannot be reached. Check your connection and reload the page.',
    ],
    ['takes too long', timeout(), 'The Ancorhash API did not answer in time. Reload the page to try again.'],
    [
      'answers with an error',
      json({ status: 'error', detail: 'Internal error. Sending the same request again is safe.' }, 500),
      'Internal error. Sending the same request again is safe.',
    ],
    [
      'answers something the page cannot read',
      new Response('<html>'),
      'The Ancorhash API answered with something this page cannot read. Reload the page to try again.',
    ],
  ])('is off, with a sentence in place of the demo, when the API %s', async (_, response, reason) => {
    const { page, api } = demoWith({ api: [response] })

    await page.open()
    await page.open()

    expect(page.getState()).toEqual({ status: 'off', reason })
    expect(api.calls).toHaveLength(1)
  })

  it.each([
    ['no network', []],
    ['only networks where the site knows no registry', [{ chain_id: 17000, name: 'Another test network' }]],
  ])('is off when the API lists %s', async (_, listed) => {
    const { page } = demoWith({ api: [json({ status: 'success', chains: listed })] })

    await page.open()

    expect(page.getState()).toEqual({
      status: 'off',
      reason: 'The demo has no network to record on: the Ancorhash API lists none that this site knows.',
    })
  })

  it('lets the visitor choose a file while the API is waking, and sends nothing until the networks are there', async () => {
    const waking = deferred<Response>()
    const { page, api } = demoWith({ api: [() => waking.promise, json(answer())] })

    const opening = page.open()
    await page.choose([csv()])
    page.tokenIssued('a-turnstile-token')
    await page.record()

    expect(stepOf(page, 'ready').file.name).toBe('reconciliation.csv')
    expect(api.calls).toHaveLength(1)

    waking.resolve(json(chains))
    await opening
    await page.record()

    expect(on(page).step.step).toBe('recorded')
    expect(api.calls).toHaveLength(2)
  })

  it('stays off when a file was being hashed while the API failed', async () => {
    const waking = deferred<Response>()
    const { page } = demoWith({ api: [() => waking.promise] })

    const opening = page.open()
    const choosing = page.choose([csv()])
    waking.resolve(json({ status: 'error', detail: 'Try again later.' }, 503))
    await Promise.all([opening, choosing])
    page.tokenIssued('a-turnstile-token')

    expect(page.getState()).toEqual({ status: 'off', reason: 'Try again later.' })
  })
})

describe('the demo, on a file', () => {
  it('hashes the file in the browser, and sends nothing', async () => {
    const { page, api } = demoWith({ api: [json(chains)] })
    await page.open()
    const seen = stepsOf(page)
    const file = csv()

    await page.choose([file])

    expect(seen).toEqual(['hashing', 'ready'])
    const step = stepOf(page, 'ready')
    expect(step.file).toBe(file)
    expect(step.file.size).toBe(174)
    expect(toHex(step.digest)).toBe(DIGEST)
    expect(step.failure).toBeNull()
    expect(api.calls).toHaveLength(1)
  })

  it('refuses a file over 100 MB without reading it, and points to the script', async () => {
    const large = { name: 'backup.tar', size: MAX_FILE_BYTES + 1, arrayBuffer: () => Promise.reject(new Error('read')) } as File
    const { page } = demoWith({ api: [json(chains)] })

    await page.choose([large])

    expect(on(page).step).toEqual({
      step: 'choose',
      refusal:
        'This file is larger than 100 MB. The page has to hold a whole file in memory to hash it, ' +
        'so it stops there: for a larger file use tools/verify_receipt.py.',
    })
  })

  it('says so when the file cannot be read', async () => {
    const folder = { name: 'a folder', size: 0, arrayBuffer: () => Promise.reject(new Error('NotFoundError')) } as File
    const { page } = demoWith({ api: [json(chains)] })

    await page.choose([folder])

    expect(on(page).step).toEqual({ step: 'choose', refusal: 'This file could not be read.' })
  })

  it('keeps the file that was chosen last when two are hashed at once', async () => {
    const { page } = demoWith({ api: [json(chains)] })

    await Promise.all([page.choose([new File(['the first one'], 'first.txt')]), page.choose([csv()])])

    expect(stepOf(page, 'ready').file.name).toBe('reconciliation.csv')
    expect(toHex(stepOf(page, 'ready').digest)).toBe(DIGEST)
  })

  it('takes none of several files dropped together: the demo records one at a time', async () => {
    const { page } = demoWith({ api: [json(chains)] })
    await page.choose([csv()])

    await page.choose([csv('first.csv'), csv('second.csv')])

    expect(on(page).step).toEqual({ step: 'choose', refusal: 'The demo records one file at a time: choose one.' })
  })

  it('stays as it is when nothing was dropped', async () => {
    const { page } = demoWith({ api: [json(chains)] })
    await page.choose([csv()])
    const before = page.getState()

    await page.choose([])

    expect(page.getState()).toBe(before)
  })

  it('forgets a refusal when the next file is taken', async () => {
    const folder = { name: 'a folder', size: 0, arrayBuffer: () => Promise.reject(new Error('NotFoundError')) } as File
    const { page } = demoWith({ api: [json(chains)] })
    await page.choose([folder])

    await page.choose([csv()])

    expect(on(page).step.step).toBe('ready')
  })
})

describe('the demo, on the anti-bot check', () => {
  it('holds the token Turnstile gives, and lets go of it when Turnstile takes it back', async () => {
    const { page } = demoWith({ api: [json(chains)] })

    page.tokenIssued('a-turnstile-token')
    expect(on(page).antiBot).toEqual({ status: 'passed', token: 'a-turnstile-token' })

    page.tokenLost()
    expect(on(page).antiBot).toEqual({ status: 'waiting' })
  })

  it('says when Turnstile could not run, and goes on when it runs after all', async () => {
    const { page } = demoWith({ api: [json(chains)] })

    page.antiBotFailed()
    expect(on(page).antiBot).toEqual({ status: 'failed' })

    page.tokenIssued('a-turnstile-token')
    expect(on(page).antiBot).toEqual({ status: 'passed', token: 'a-turnstile-token' })
  })

  it('sends nothing without a token', async () => {
    const { page, api } = demoWith({ api: [json(chains), json(answer())] })
    await page.open()
    await page.choose([csv()])

    await page.record()
    page.antiBotFailed()
    await page.record()

    expect(on(page).step.step).toBe('ready')
    expect(api.calls).toHaveLength(1)
  })

  it('sends nothing without a file', async () => {
    const { page, api } = demoWith({ api: [json(chains), json(answer())] })
    await page.open()
    page.tokenIssued('a-turnstile-token')

    await page.record()

    expect(api.calls).toHaveLength(1)
  })
})

describe('the demo, on a request', () => {
  it('sends the digest, the network, the token and "demo": neither the file nor its name', async () => {
    const { page, api } = demoWith({ api: [json(chains), json(answer())] })
    await readyToRecord(page, csv('payroll of March.csv'))

    await page.record()

    const [, call] = api.calls
    expect(call.url).toBe(`${API}/api/v1/demo/notarize`)
    expect(call.init?.method).toBe('POST')
    expect(bodyOf(call)).toEqual({
      document_id: 'demo',
      document_hash: DIGEST,
      chain_id: SEPOLIA_ID,
      turnstile_token: 'a-turnstile-token',
    })
    expect(JSON.stringify([call.url, call.init?.headers, call.init?.body])).not.toContain('payroll')
  })

  it('shows the record, and holds the receipt under the name of the file', async () => {
    const { page, api, node } = demoWith({ api: [json(chains), json(answer())] })
    await readyToRecord(page)
    const seen = stepsOf(page)

    await page.record()

    expect(seen).toEqual(['sending', 'recorded'])
    const step = stepOf(page, 'recorded')
    expect(step.alreadyAnchored).toBe(false)
    expect(step.receipt).toEqual(receiptOf())
    expect(step.receipt.document_id).toBe('reconciliation.csv')
    expect(step.file.name).toBe('reconciliation.csv')
    // One request to the API, and no need of a node.
    expect(api.calls).toHaveLength(2)
    expect(node.calls).toHaveLength(0)
  })

  it('says when the file was already recorded: the record keeps its first time, and there is no transaction', async () => {
    const already = answer({ already_anchored: true, tx_hash: null, explorer_url: null })
    const { page } = demoWith({ api: [json(chains), json(already)] })
    await readyToRecord(page)

    await page.record()

    const step = stepOf(page, 'recorded')
    expect(step.alreadyAnchored).toBe(true)
    expect(step.receipt.anchored_at_unix).toBe(RECORDED_AT)
    expect(recordView(step.receipt).transaction).toBeNull()
  })

  it('spends the token on the request: it is good for one', async () => {
    const { page } = demoWith({ api: [json(chains), json(answer())] })
    await readyToRecord(page)
    const tokens: unknown[] = []
    page.subscribe(() => tokens.push(on(page).antiBot))

    await page.record()

    // Spent as the request leaves, not when its answer comes.
    expect(tokens[0]).toEqual({ status: 'waiting' })
    expect(on(page).antiBot).toEqual({ status: 'waiting' })
  })

  it('counts each request, so that the page gives the next one a new Turnstile widget', async () => {
    const failure = json({ status: 'error', detail: 'Try again later.' }, 502)
    const { page } = demoWith({ api: [json(chains), failure, json(answer())] })
    await readyToRecord(page)
    expect(on(page).attempt).toBe(0)

    await page.record()
    expect(on(page).attempt).toBe(1)

    page.tokenIssued('another-token')
    await page.record()
    expect(on(page).attempt).toBe(2)
  })

  it('sends one request for two clicks', async () => {
    const { page, api } = demoWith({ api: [json(chains), json(answer())] })
    await readyToRecord(page)

    await Promise.all([page.record(), page.record()])

    expect(api.calls).toHaveLength(2)
    expect(on(page).step.step).toBe('recorded')
  })

  it('does not take another file while a request is on its way', async () => {
    const slow = deferred<Response>()
    const { page } = demoWith({ api: [json(chains), () => slow.promise] })
    await readyToRecord(page)

    const recording = page.record()
    await page.choose([new File(['another file'], 'another.txt')])
    expect(stepOf(page, 'sending').file.name).toBe('reconciliation.csv')
    slow.resolve(json(answer()))
    await recording

    expect(stepOf(page, 'recorded').file.name).toBe('reconciliation.csv')
  })

  it('is as it was when the home page opens again', async () => {
    const { page, api } = demoWith({ api: [json(chains), json(answer())] })
    await readyToRecord(page)
    await page.record()
    const before = page.getState()

    await page.open()

    expect(page.getState()).toBe(before)
    expect(api.calls).toHaveLength(2)
  })
})

describe('the demo, on a request that gives no record', () => {
  // The sentences of the API, as src/Ancorhash.Api writes them: the page shows them as they are.
  it.each([
    [429, 'Too many requests from this address. Try again in a minute.'],
    [429, 'The demo has reached its daily limit. Try again later.'],
    [403, 'The anti-bot check failed. Reload the page and try again.'],
    [400, 'chain_id is required and must be a positive integer (EIP-155).'],
    [500, 'The transaction failed. Sending the same request again is safe.'],
    [500, 'Internal error. Sending the same request again is safe.'],
    [502, 'The blockchain node could not be reached. Try again later.'],
  ])('says what the API says: HTTP %i, %s', async (status, detail) => {
    const { page } = demoWith({ api: [json(chains), json({ status: 'error', detail }, status)] })
    await readyToRecord(page)
    const seen = stepsOf(page)

    await page.record()

    expect(seen).toEqual(['sending', 'ready'])
    const step = stepOf(page, 'ready')
    expect(step.failure).toBe(detail)
    expect(step.file.name).toBe('reconciliation.csv')
    expect(toHex(step.digest)).toBe(DIGEST)
  })

  it.each([
    [
      'the network, or CORS, gives no answer',
      networkFailure(),
      'The request did not reach the Ancorhash API, or its answer was lost. ' +
        'Check your connection and try again: a file that is already recorded is not recorded twice.',
    ],
    [
      'the answer takes too long',
      timeout(),
      'The Ancorhash API did not answer in time. The file may have been recorded all the same: ' +
        'try again in a few minutes, a file that is already recorded is not recorded twice.',
    ],
    [
      'the error says nothing',
      new Response('<html>Service Unavailable</html>', { status: 503 }),
      'The Ancorhash API answered HTTP 503 and did not say why. Try again in a few minutes.',
    ],
    [
      'the receipt is for another file',
      json(answer({ digest: '0x550c155c0bf2de10ae14412b0085913e4cc7adb020fbd09ae893844954cc62ed' })),
      'The receipt that the Ancorhash API returned does not pass the checks of this page ' +
        '(the file does not match the digest in the receipt), so there is nothing to download.',
    ],
  ])('has a sentence of the page when %s', async (_, response, sentence) => {
    const { page } = demoWith({ api: [json(chains), response] })
    await readyToRecord(page)

    await page.record()

    expect(stepOf(page, 'ready').failure).toBe(sentence)
  })

  it('never tries again on its own, and wants a new token for the next request', async () => {
    const failure = json({ status: 'error', detail: 'The blockchain node could not be reached. Try again later.' }, 502)
    const { page, api } = demoWith({ api: [json(chains), failure, json(answer())] })
    await readyToRecord(page)

    await page.record()
    // The token of the first request is spent: a click is not enough.
    await page.record()

    expect(api.calls).toHaveLength(2)
    expect(on(page).antiBot).toEqual({ status: 'waiting' })

    page.tokenIssued('another-token')
    await page.record()

    expect(api.calls).toHaveLength(3)
    expect(bodyOf(api.calls[2])).toMatchObject({ turnstile_token: 'another-token' })
    expect(on(page).step.step).toBe('recorded')
  })

  it('forgets the failure when another file is chosen', async () => {
    const { page } = demoWith({ api: [json(chains), json({ status: 'error', detail: 'Try again later.' }, 502)] })
    await readyToRecord(page)
    await page.record()

    await page.choose([new File(['another file'], 'another.txt')])

    expect(stepOf(page, 'ready').failure).toBeNull()
  })
})

describe('the demo, after an HTTP 202', () => {
  const NOT_YET = uint256(0)

  it('reads the chain through the public node until the record is there, and never asks the API again', async () => {
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: [NOT_YET, NOT_YET, uint256(RECORDED_AT)] })
    const clock = fakeClock()
    const { page, api } = demoWith({ api: [json(chains), json(pendingAnswer(), 202)], node, clock })
    await readyToRecord(page)
    const seen = stepsOf(page)

    await page.record()

    expect(seen).toEqual(['sending', 'waiting', 'recorded'])
    const step = stepOf(page, 'recorded')
    // The receipt the API gives for the same record once it is there: the time is the one of the chain.
    expect(step.receipt).toEqual(receiptOf())
    expect(step.receipt.anchored_at).toBe('2026-12-02T11:36:12Z')
    expect(step.alreadyAnchored).toBe(false)
    expect(api.calls).toHaveLength(2)
    expect(methodsOf(node)).toEqual(['eth_chainId', 'eth_call', 'eth_call', 'eth_call'])
    expect(node.calls.every((call) => call.url === NODE)).toBe(true)
    expect(clock.slept).toEqual([POLL_INTERVAL_MS, POLL_INTERVAL_MS])
  })

  it('holds the receipt without a time while it waits, for the link to the transaction', async () => {
    const { page } = demoWith({ api: [json(chains), json(pendingAnswer(), 202)], clock: clockThatNeverWakes() })
    await readyToRecord(page)

    void page.record()
    await vi.waitFor(() => expect(on(page).step.step).toBe('waiting'))

    const step = stepOf(page, 'waiting')
    expect(step.receipt.anchored_at_unix).toBeNull()
    expect(recordView(step.receipt).transaction?.hash).toBe(TRANSACTION)
    expect(on(page).antiBot).toEqual({ status: 'waiting' })
    expect(on(page).attempt).toBe(1)
  })

  it('stops after two minutes without a record', async () => {
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: Array.from({ length: 30 }, () => NOT_YET) })
    const clock = fakeClock()
    const { page, api } = demoWith({ api: [json(chains), json(pendingAnswer(), 202)], node, clock })
    await readyToRecord(page)

    await page.record()

    const step = stepOf(page, 'overdue')
    expect(step.reading).toBe(false)
    expect(step.nodeError).toBeNull()
    expect(step.receipt.anchored_at_unix).toBeNull()
    expect(clock.now()).toBe(MAX_WAIT_MS)
    expect(api.calls).toHaveLength(2)
  })

  it('says why, when the node never answered in those two minutes: the record may be there', async () => {
    const node = fakeFetch(...Array.from({ length: 30 }, () => networkFailure()))
    const { page } = demoWith({ api: [json(chains), json(pendingAnswer(), 202)], node })
    await readyToRecord(page)

    await page.record()

    expect(stepOf(page, 'overdue').nodeError).toBe('the node did not answer eth_chainId: Failed to fetch')
  })

  it('reads the chain once more when the visitor asks, without the API and without waiting', async () => {
    const node = fakeNode({
      eth_chainId: [SEPOLIA, SEPOLIA, SEPOLIA],
      eth_call: [...Array.from({ length: 25 }, () => NOT_YET), NOT_YET, uint256(RECORDED_AT)],
    })
    const clock = fakeClock()
    const { page, api } = demoWith({ api: [json(chains), json(pendingAnswer(), 202)], node, clock })
    await readyToRecord(page)
    await page.record()
    const reads = node.calls.length
    const slept = clock.slept.length
    const seen: boolean[] = []
    const stop = page.subscribe(() => seen.push(stepOf(page, 'overdue').reading))

    await page.readAgain()
    stop()

    // Still nothing: one look at the chain, and the page says so at once.
    expect(seen).toEqual([true, false])
    expect(stepOf(page, 'overdue').nodeError).toBeNull()
    expect(methodsOf(node).slice(reads)).toEqual(['eth_chainId', 'eth_call'])
    expect(clock.slept).toHaveLength(slept)

    const steps = stepsOf(page)
    await page.readAgain()

    expect(steps).toEqual(['overdue', 'recorded'])
    expect(stepOf(page, 'recorded').receipt).toEqual(receiptOf())
    expect(stepOf(page, 'recorded').alreadyAnchored).toBe(false)
    expect(methodsOf(node).slice(reads)).toEqual(['eth_chainId', 'eth_call', 'eth_chainId', 'eth_call'])
    expect(api.calls).toHaveLength(2)
  })

  it('says why, when the node does not answer the read the visitor asked for', async () => {
    const node = fakeNode({
      eth_chainId: [SEPOLIA, networkFailure()],
      eth_call: Array.from({ length: 25 }, () => NOT_YET),
    })
    const { page } = demoWith({ api: [json(chains), json(pendingAnswer(), 202)], node })
    await readyToRecord(page)
    await page.record()

    await page.readAgain()

    expect(stepOf(page, 'overdue')).toMatchObject({
      reading: false,
      nodeError: 'the node did not answer eth_chainId: Failed to fetch',
    })
  })

  it('reads once for two clicks', async () => {
    const node = fakeNode({
      eth_chainId: [SEPOLIA, SEPOLIA],
      eth_call: [...Array.from({ length: 25 }, () => NOT_YET), uint256(RECORDED_AT)],
    })
    const { page } = demoWith({ api: [json(chains), json(pendingAnswer(), 202)], node })
    await readyToRecord(page)
    await page.record()
    const reads = node.calls.length

    await Promise.all([page.readAgain(), page.readAgain()])

    expect(node.calls).toHaveLength(reads + 2)
    expect(on(page).step.step).toBe('recorded')
  })

  it('stops, and says why, when the registry answers something that is not a time', async () => {
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: [uint256(2n ** 200n)] })
    const { page } = demoWith({ api: [json(chains), json(pendingAnswer(), 202)], node })
    await readyToRecord(page)

    await page.record()

    expect(stepOf(page, 'overdue').nodeError).toBe(`the registry answered ${2n ** 200n}, which is not a time`)
  })

  it('gives the wait up when the visitor chooses another file', async () => {
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: [NOT_YET] })
    const { page } = demoWith({
      api: [json(chains), json(pendingAnswer(), 202)],
      node,
      clock: clockThatNeverWakes(),
    })
    await readyToRecord(page)

    const recording = page.record()
    await vi.waitFor(() => expect(node.calls).toHaveLength(2))
    const seen = stepsOf(page)
    await page.choose([new File(['another file'], 'another.txt')])
    await recording

    // Nothing of the wait that was given up shows on the page, not even for a moment.
    expect(seen).toEqual(['hashing', 'ready'])
    expect(stepOf(page, 'ready').file.name).toBe('another.txt')
    expect(node.calls).toHaveLength(2)
  })

  it('does not read again when there is nothing overdue', async () => {
    const { page, node } = demoWith({ api: [json(chains), json(answer())] })
    await readyToRecord(page)

    await page.readAgain()
    await page.record()
    await page.readAgain()

    expect(node.calls).toHaveLength(0)
    expect(on(page).step.step).toBe('recorded')
  })
})

describe('the receipt to download', () => {
  it('is there once the record is, under the name of the file with .receipt.json after it', async () => {
    const { page } = demoWith({ api: [json(chains), json(answer())] })
    await readyToRecord(page)
    await page.record()

    const file = receiptToDownload(on(page).step)

    expect(file?.name).toBe('reconciliation.csv.receipt.json')
    expect(file?.type).toBe('application/json')
    const saved = decodeReceipt(new Uint8Array(await file!.arrayBuffer()))
    expect(saved).toEqual(receiptOf())
    await checkReceipt(saved, digest)
  })

  it('is not offered without a time: not while the page waits, and not after the two minutes', async () => {
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: Array.from({ length: 30 }, () => uint256(0)) })
    const { page } = demoWith({ api: [json(chains), json(pendingAnswer(), 202)], node })
    await readyToRecord(page)
    const offered: (File | null)[] = []
    page.subscribe(() => offered.push(receiptToDownload(on(page).step)))

    await page.record()

    expect(on(page).step.step).toBe('overdue')
    expect(offered.length).toBeGreaterThan(2)
    expect(offered.every((file) => file === null)).toBe(true)
  })

  it('is not offered before there is a record', async () => {
    const { page } = demoWith({ api: [json(chains)] })

    expect(receiptToDownload(on(page).step)).toBeNull()
    await readyToRecord(page)
    expect(receiptToDownload(on(page).step)).toBeNull()
  })

  it('is written as the examples of the repository are', async () => {
    const file = receiptFile('reconciliation.csv', receiptOf())

    expect(await file.text()).toBe(JSON.stringify(receiptOf(), null, 2) + '\n')
  })
})

describe('what the page shows of a record', () => {
  it('is the network, the time, the address with its name and the transaction, each with a link the page made', () => {
    expect(recordView(receiptOf())).toEqual({
      network: sepolia,
      time: RECORDED_AT,
      anchorer: {
        address: RELAYER,
        name: 'the relayer of the Ancorhash demo',
        url: `https://sepolia.etherscan.io/address/${RELAYER}`,
      },
      transaction: { hash: TRANSACTION, url: `https://sepolia.etherscan.io/tx/${TRANSACTION}` },
    })
  })

  it('never takes a link from the answer of the API', () => {
    const view = recordView(receiptOf({ explorer_url: 'https://explorer.example/phishing' }))

    expect(view.transaction?.url).toBe(`https://sepolia.etherscan.io/tx/${TRANSACTION}`)
    expect(JSON.stringify(view)).not.toContain('explorer.example')
  })

  it('has no transaction when the record was already there, and no time while the transaction is pending', () => {
    expect(recordView(receiptOf({ tx_hash: null, explorer_url: null })).transaction).toBeNull()
    expect(recordView(receiptOf({ anchored_at: null, anchored_at_unix: null })).time).toBeNull()
  })

  it('has no name for an address the page does not know', () => {
    const other = '0x70997970C51812dc3A010C7d01b50e0d17dc79C8'

    expect(recordView(receiptOf({ anchorer: other })).anchorer).toEqual({
      address: other,
      name: null,
      url: `https://sepolia.etherscan.io/address/${other}`,
    })
  })
})

describe('what the page says while a request is on its way', () => {
  it('is that a block on Sepolia takes about 12 seconds', () => {
    expect(waitingSentence(sepolia)).toBe('Recording. A block on Ethereum Sepolia takes about 12 seconds.')
  })

  it('says no number for a network whose blocks the page knows nothing about', () => {
    expect(waitingSentence({ ...sepolia, chainId: 17000, name: 'Another test network' })).toBe(
      'Recording on Another test network.',
    )
  })
})

describe('what the page says under its button, when a click would send nothing yet', () => {
  it('is that the file is being hashed', async () => {
    const { page } = demoWith({ api: [json(chains)] })
    await page.open()
    const said: (string | null)[] = []
    page.subscribe(() => said.push(whatIsMissing(on(page))))

    await page.choose([csv()])

    expect(said[0]).toBe('Computing the SHA-256 of the file.')
  })

  it('is that the API is still asked for its networks: it may be waking up', async () => {
    const waking = deferred<Response>()
    const { page } = demoWith({ api: [() => waking.promise] })
    void page.open()
    await page.choose([csv()])
    page.tokenIssued('a-turnstile-token')

    expect(whatIsMissing(on(page))).toBe(
      'Waiting for the Ancorhash API, which may be waking up: its first answer can take a few seconds.',
    )
  })

  it('is that the anti-bot check is not over, or could not run', async () => {
    const { page } = demoWith({ api: [json(chains)] })
    await page.open()
    await page.choose([csv()])

    expect(whatIsMissing(on(page))).toBe('Waiting for the anti-bot check.')

    page.antiBotFailed()

    expect(whatIsMissing(on(page))).toBe(
      'The anti-bot check could not run. If your browser blocks challenges.cloudflare.com, ' +
        'allow it for this page and reload.',
    )
  })

  it('is nothing when a click records, and nothing when there is no file to record', async () => {
    const { page } = demoWith({ api: [json(chains), json(answer())] })
    await page.open()

    expect(whatIsMissing(on(page))).toBeNull()

    await page.choose([csv()])
    page.tokenIssued('a-turnstile-token')

    expect(whatIsMissing(on(page))).toBeNull()

    await page.record()

    expect(whatIsMissing(on(page))).toBeNull()
  })
})
