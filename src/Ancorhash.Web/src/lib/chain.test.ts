import { describe, expect, it } from 'vitest'
import {
  SEPOLIA,
  bodyOf,
  fakeFetch,
  fakeNode,
  fetchThatKnowsItsReceiver,
  json,
  methodsOf,
  networkFailure,
  timeout,
  uint256,
} from '../test/fakes.ts'
import { ANCHORER } from '../test/receipts.ts'
import { inRepository, readBytes } from '../test/repository.ts'
import { FILE_THAT_PASSES_AS_A_NODE, forgedReceipt, utf8 } from '../test/vectors.ts'
import { anchoredAt, checkRecord, servedChain, timeOfRecord } from './chain.ts'
import { NodeError, VerificationError } from './errors.ts'
import { sha256, sha256OfFile } from './hash.ts'
import { fromHex } from './hex.ts'
import { checkReceipt, decodeReceipt } from './receipt.ts'
import type { CheckedReceipt } from './receipt.ts'

const NODE = 'https://node.example/rpc'
const REGISTRY = '0x929673bd5629c84453aa1d2d733aa31836e62fce'
const RELAYER = '0xa2642fb7fd209b3d7b875a2b88e2b3bf8d32ea7b'

/** The record of docs/examples/reconciliation.receipt.json: its root, and the time of its block. */
const ROOT = 'b68e06c05c4a93d6203eba707e3e0409694481bd3c7b8807b34fe8db81c255dc'
const RECORDED_AT = 1796211372

/** The receipt of docs/examples/reconciliation.csv, checked offline, with its time set to `time`. */
async function example(time?: unknown): Promise<CheckedReceipt> {
  const output = readBytes(inRepository('docs', 'examples', 'reconciliation.csv'))
  const receipt = decodeReceipt(readBytes(inRepository('docs', 'examples', 'reconciliation.receipt.json')))
  const checked = await checkReceipt(receipt, await sha256OfFile(new Blob([output])))
  return time === undefined ? checked : { ...checked, anchoredAtUnix: time }
}

/** Why a check stopped: the error itself when it is not one of the library. */
async function refusalOf(check: Promise<unknown>): Promise<VerificationError> {
  const refusal = await check.then(
    () => {
      throw new Error('the check passed')
    },
    (error: unknown) => error,
  )
  if (!(refusal instanceof VerificationError)) throw refusal
  return refusal
}

describe('servedChain', () => {
  it('asks the node for eth_chainId', async () => {
    const node = fakeFetch(json({ jsonrpc: '2.0', id: 1, result: SEPOLIA }))

    expect(await servedChain(NODE, node)).toBe(11155111n)

    const [call] = node.calls
    expect(call.url).toBe(NODE)
    expect(call.init?.method).toBe('POST')
    expect(call.init?.headers).toEqual({ 'Content-Type': 'application/json' })
    expect(bodyOf(call)).toEqual({ jsonrpc: '2.0', id: 1, method: 'eth_chainId', params: [] })
    expect(call.init?.signal).toBeInstanceOf(AbortSignal)
  })
})

describe('a call to the node', () => {
  it('calls fetch as a function, never as a method of the options: a browser would refuse', async () => {
    const { fetch, seen } = fetchThatKnowsItsReceiver(() => json({ jsonrpc: '2.0', id: 1, result: SEPOLIA }))

    await servedChain(NODE, { fetch })

    expect(seen.receiver).toBeUndefined()
  })
})

describe('anchoredAt', () => {
  const key = { registry: REGISTRY, root: fromHex(ROOT), anchorer: RELAYER }

  it('calls anchoredAt(bytes32,address) on the registry, with the root and the anchorer', async () => {
    const node = fakeFetch(json({ jsonrpc: '2.0', id: 1, result: uint256(RECORDED_AT) }))

    expect(await anchoredAt(NODE, key, node)).toBe(BigInt(RECORDED_AT))

    expect(bodyOf(node.calls[0])).toEqual({
      jsonrpc: '2.0',
      id: 1,
      method: 'eth_call',
      params: [
        {
          to: REGISTRY,
          data: `0x217a828a${ROOT}000000000000000000000000a2642fb7fd209b3d7b875a2b88e2b3bf8d32ea7b`,
        },
        'latest',
      ],
    })
  })

  it('is zero when the registry has no record', async () => {
    expect(await anchoredAt(NODE, key, fakeNode({ eth_call: [uint256(0)] }))).toBe(0n)
    expect(await anchoredAt(NODE, key, fakeNode({ eth_call: ['0x0'] }))).toBe(0n)
  })

  it.each([['0x'], [''], [null]])('says that there is no registry when eth_call returns %j', async (result) => {
    const refusal = await refusalOf(anchoredAt(NODE, key, fakeNode({ eth_call: [result] })))

    expect(refusal).toBeInstanceOf(NodeError)
    expect(refusal.message).toBe(`there is no registry at ${REGISTRY} on this chain`)
  })

  // A key in another form would ask the registry about another record, and "no record" would be the answer.
  it.each([
    ['an anchorer without the 0x prefix', { ...key, anchorer: RELAYER.slice(2) }],
    ['an anchorer that is not an address', { ...key, anchorer: '0x1234' }],
    ['a registry without the 0x prefix', { ...key, registry: REGISTRY.slice(2) }],
    ['a root of 31 bytes', { ...key, root: fromHex(ROOT).slice(1) }],
    ['a root of 33 bytes', { ...key, root: new Uint8Array(33) }],
  ])('asks nothing for %s: that is a mistake of the page, not an answer of the chain', async (_, wrong) => {
    const node = fakeFetch()

    await expect(anchoredAt(NODE, wrong, node)).rejects.toThrow(TypeError)
    expect(node.calls).toHaveLength(0)
  })

  it('takes an address in either case', async () => {
    const node = fakeNode({ eth_call: [uint256(RECORDED_AT)] })

    await anchoredAt(NODE, { ...key, anchorer: '0xA2642Fb7fd209B3d7b875A2B88e2b3BF8d32EA7B' }, node)

    expect((bodyOf(node.calls[0]) as { params: [{ data: string }] }).params[0].data).toBe(
      `0x217a828a${ROOT}000000000000000000000000a2642fb7fd209b3d7b875a2b88e2b3bf8d32ea7b`,
    )
  })

  it('reads a uint256 that no number holds exactly', async () => {
    const node = fakeNode({ eth_call: [uint256(2n ** 256n - 1n)] })

    expect(await anchoredAt(NODE, key, node)).toBe(2n ** 256n - 1n)
  })
})

describe('checkRecord, on what a node answers', () => {
  it('returns the time of the record when it is the time of the receipt', async () => {
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: [uint256(RECORDED_AT)] })

    expect(await checkRecord(await example(), NODE, node)).toBe(RECORDED_AT)
    expect(methodsOf(node)).toEqual(['eth_chainId', 'eth_call'])
  })

  it('refuses the node of another chain, and asks it nothing else', async () => {
    const node = fakeNode({ eth_chainId: ['0x1'] })

    const refusal = await refusalOf(checkRecord(await example(), NODE, node))

    expect(refusal).toBeInstanceOf(NodeError)
    expect(refusal.message).toBe('the node serves chain 1, the receipt is for chain 11155111')
    expect(methodsOf(node)).toEqual(['eth_chainId'])
  })

  it('says that there is no registry when the address holds no contract', async () => {
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: ['0x'] })

    const refusal = await refusalOf(checkRecord(await example(), NODE, node))

    expect(refusal).toBeInstanceOf(NodeError)
    expect(refusal.message).toBe(`there is no registry at ${REGISTRY} on this chain`)
  })

  it('fails when the registry has no record', async () => {
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: [uint256(0)] })

    const refusal = await refusalOf(checkRecord(await example(), NODE, node))

    expect(refusal).not.toBeInstanceOf(NodeError)
    expect(refusal.check).toBe('record')
    expect(refusal.message).toBe('the registry has no record of it under this anchorer')
  })

  it('fails when the time of the record is not the time of the receipt', async () => {
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: [uint256(RECORDED_AT + 1)] })

    const refusal = await refusalOf(checkRecord(await example(), NODE, node))

    expect(refusal).not.toBeInstanceOf(NodeError)
    expect(refusal.check).toBe('record')
    expect(refusal.message).toBe('the registry records 1796211373, the receipt says 1796211372')
  })

  it.each([[null], [undefined]])('finds the record of a receipt whose time is %j', async (time) => {
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: [uint256(RECORDED_AT)] })
    const pending = { ...(await example()), anchoredAtUnix: time }

    expect(await checkRecord(pending, NODE, node)).toBe(RECORDED_AT)
  })

  it.each([
    ['a string', '1796211372', 'anchored_at_unix is not an integer: "1796211372"'],
    ['a fraction', 1796211372.5, 'anchored_at_unix is not an integer: 1796211372.5'],
    ['true', true, 'anchored_at_unix is not an integer: true'],
    [
      'past 2^53',
      2 ** 53,
      'anchored_at_unix is a number this page cannot read exactly: for a receipt like this use tools/verify_receipt.py',
    ],
  ])('fails on a time in the receipt that is %s', async (_, time, message) => {
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: [uint256(RECORDED_AT)] })

    const refusal = await refusalOf(checkRecord(await example(time), NODE, node))

    expect(refusal).not.toBeInstanceOf(NodeError)
    expect(refusal.message).toBe(message)
  })

  it('looks for the record before it reads the time of the receipt', async () => {
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: [uint256(0)] })

    const refusal = await refusalOf(checkRecord(await example('1796211372'), NODE, node))

    expect(refusal.message).toBe('the registry has no record of it under this anchorer')
  })

  it('reads the time of the chain exactly, also past what a number holds', async () => {
    // 2^53 + 1 is a uint256 like any other, and as a number it would be 2^53.
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: [uint256(2n ** 53n + 1n)] })

    const refusal = await refusalOf(checkRecord(await example(Number.MAX_SAFE_INTEGER), NODE, node))

    expect(refusal.message).toBe('the registry records 9007199254740993, the receipt says 9007199254740991')
  })

  it('fails when the registry answers something that is not a time', async () => {
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: [uint256(2n ** 255n)] })

    const refusal = await refusalOf(checkRecord(await example(null), NODE, node))

    expect(refusal.message).toBe(`the registry answered ${2n ** 255n}, which is not a time`)
  })

  it('fails the forged receipt of appendix D: the registry has no record of its root', async () => {
    const claimed = await sha256(utf8(FILE_THAT_PASSES_AS_A_NODE.claimedContent))
    const forged = await checkReceipt(forgedReceipt(ANCHORER), claimed)
    const node = fakeNode({ eth_chainId: [SEPOLIA], eth_call: [uint256(0)] })

    const refusal = await refusalOf(checkRecord(forged, NODE, node))

    expect(refusal.message).toBe('the registry has no record of it under this anchorer')
    const [, call] = node.calls
    expect((bodyOf(call) as { params: [{ data: string }] }).params[0].data).toBe(
      `0x217a828a${FILE_THAT_PASSES_AS_A_NODE.digest.slice(2)}000000000000000000000000${ANCHORER.slice(2).toLowerCase()}`,
    )
  })
})

describe('timeOfRecord', () => {
  it('takes a time up to the last second of the year 9999, as the script does', () => {
    expect(timeOfRecord(BigInt(RECORDED_AT))).toBe(RECORDED_AT)
    expect(timeOfRecord(253402300799n)).toBe(253402300799)
  })

  it('refuses what comes after', () => {
    expect(() => timeOfRecord(253402300800n)).toThrow('the registry answered 253402300800, which is not a time')
  })
})

describe('a node that does not answer', () => {
  it.each([
    ['the network fails, or CORS refuses the page', networkFailure(), 'the node did not answer eth_chainId: Failed to fetch'],
    ['it takes too long', timeout(), 'the node did not answer eth_chainId: no answer in 30 seconds'],
    ['it limits the requests', json({ error: 'slow down' }, 429), 'the node did not answer eth_chainId: HTTP 429'],
    ['it fails', new Response('Bad Gateway', { status: 502 }), 'the node did not answer eth_chainId: HTTP 502'],
  ])('is a NodeError when %s', async (_, answer, message) => {
    const node = fakeFetch(answer)

    const refusal = await refusalOf(servedChain(NODE, node))

    expect(refusal).toBeInstanceOf(NodeError)
    expect(refusal.check).toBe('record')
    expect(refusal.message).toBe(message)
    expect(node.calls).toHaveLength(1)
  })

  it('is a NodeError when the answer is not JSON', async () => {
    const refusal = await refusalOf(servedChain(NODE, fakeFetch(new Response('<html>'))))

    expect(refusal).toBeInstanceOf(NodeError)
    expect(refusal.message.startsWith('the node did not answer eth_chainId: ')).toBe(true)
  })

  it.each([
    [{ jsonrpc: '2.0', id: 1, error: { code: -32601, message: 'no such method' } }, 'eth_chainId failed: {"code":-32601,"message":"no such method"}'],
    [{ jsonrpc: '2.0', id: 1 }, 'eth_chainId failed: null'],
    [[], 'eth_chainId failed: []'],
    ['sepolia', 'eth_chainId failed: "sepolia"'],
    [null, 'eth_chainId failed: null'],
  ])('is a NodeError when the answer %j has no result', async (reply, message) => {
    const refusal = await refusalOf(servedChain(NODE, fakeFetch(json(reply))))

    expect(refusal).toBeInstanceOf(NodeError)
    expect(refusal.message).toBe(message)
  })

  it.each([
    ['sepolia', 'eth_chainId returned "sepolia", not a number'],
    ['aa36a7', 'eth_chainId returned "aa36a7", not a number'],
    ['0x', 'eth_chainId returned "0x", not a number'],
    ['-0x1', 'eth_chainId returned "-0x1", not a number'],
    [null, 'eth_chainId returned null, not a number'],
  ])('is a NodeError when the result %j is not a number', async (result, message) => {
    const refusal = await refusalOf(servedChain(NODE, fakeNode({ eth_chainId: [result] })))

    expect(refusal).toBeInstanceOf(NodeError)
    expect(refusal.message).toBe(message)
  })

  it('is a NodeError when the result is a JSON number, not hex', async () => {
    const node = fakeFetch(json({ jsonrpc: '2.0', id: 1, result: 11155111 }))

    const refusal = await refusalOf(servedChain(NODE, node))

    expect(refusal.message).toBe('eth_chainId returned 11155111, not a number')
  })
})

describe('the URL of the node', () => {
  it.each(['', 'node.example', 'ftp://node.example', 'javascript:alert(1)', 'file:///etc/hosts'])(
    'is not called when it is %j, which is not an http or https URL',
    async (url) => {
      const node = fakeFetch()

      const refusal = await refusalOf(servedChain(url, node))

      expect(refusal).toBeInstanceOf(NodeError)
      expect(refusal.message).toBe('the node must be an http or https URL')
      expect(node.calls).toHaveLength(0)
    },
  )

  it.each(['http://localhost:8545', 'HTTPS://node.example/rpc?key=1'])('is called as it is when it is %j', async (url) => {
    const node = fakeNode({ eth_chainId: [SEPOLIA] })

    await servedChain(url, node)

    expect(node.calls[0].url).toBe(url)
  })
})

describe('a call that the page gives up', () => {
  it('stops with the reason of the page, not with a NodeError', async () => {
    const page = new AbortController()
    const node = fakeFetch(
      (call) =>
        new Promise<Response>((_, reject) => {
          call.init?.signal?.addEventListener('abort', () => reject(call.init?.signal?.reason))
        }),
    )

    const reading = servedChain(NODE, { ...node, signal: page.signal })
    page.abort(new Error('the visitor chose another file'))

    await expect(reading).rejects.toThrow('the visitor chose another file')
    await expect(reading).rejects.not.toBeInstanceOf(NodeError)
  })
})
