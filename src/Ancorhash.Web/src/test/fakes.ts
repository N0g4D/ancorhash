/**
 * What the library is given in place of the network and of the clock: a test
 * waits for nothing and calls nobody.
 */

export interface FakeCall {
  url: string
  init: RequestInit | undefined
}

/** A response, a failure of the network, or either one made from the call, now or later. */
export type Answer = Response | Error | ((call: FakeCall) => Response | Error | Promise<Response>)

export interface FakeFetch {
  fetch: typeof fetch
  calls: FakeCall[]
}

/** A fetch that gives its answers in order, and fails on a call it has no answer for. */
export function fakeFetch(...answers: Answer[]): FakeFetch {
  const calls: FakeCall[] = []
  const fetch = async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const call = { url: String(input), init }
    calls.push(call)
    const answer = answers[calls.length - 1]
    if (answer === undefined) {
      throw new Error(`the test has no answer for call ${calls.length}, to ${call.url}`)
    }
    const given = typeof answer === 'function' ? await answer(call) : answer
    if (given instanceof Error) throw given
    return given
  }
  return { fetch, calls }
}

/**
 * A fetch that remembers what it was called on. In a browser fetch works only
 * when it is called as a function, or on the window: called as the method of
 * another object, as in `options.fetch(url)`, it throws "Illegal invocation".
 * Node does not mind, so only a test like this can tell.
 */
export function fetchThatKnowsItsReceiver(answer: () => Response) {
  const seen: { receiver: unknown } = { receiver: 'fetch was not called' }
  const fetch = function (this: unknown) {
    seen.receiver = this
    return Promise.resolve(answer())
  } as typeof globalThis.fetch
  return { fetch, seen }
}

export function json(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  })
}

/** The JSON body a call was sent with. */
export function bodyOf(call: FakeCall): unknown {
  return JSON.parse(call.init?.body as string)
}

/** What fetch throws when the network, or CORS, gives no response: the words are Chrome's. */
export function networkFailure(): Error {
  return new TypeError('Failed to fetch')
}

/** What fetch throws when the signal of AbortSignal.timeout fires. */
export function timeout(): Error {
  return new DOMException('The operation timed out.', 'TimeoutError')
}

/** A uint256 as eth_call returns it: 32 bytes in hex. */
export function uint256(value: bigint | number): string {
  return '0x' + BigInt(value).toString(16).padStart(64, '0')
}

/** The chain id of Ethereum Sepolia, as eth_chainId returns it. */
export const SEPOLIA = '0xaa36a7'

/** An answer of a node: the result of a JSON-RPC call, or what to give in place of it. */
export type NodeAnswer = string | null | Response | Error

/**
 * A node that answers each method from its own list, in order: a string or
 * null is the result of the call, anything else takes the place of the whole
 * answer.
 */
export function fakeNode(answers: { eth_chainId?: NodeAnswer[]; eth_call?: NodeAnswer[] }): FakeFetch {
  const calls: FakeCall[] = []
  const given: Record<string, number> = {}
  const fetch = async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const call = { url: String(input), init }
    calls.push(call)
    const { method } = bodyOf(call) as { method: 'eth_chainId' | 'eth_call' }
    const position = given[method] ?? 0
    given[method] = position + 1
    const answer = answers[method]?.[position]
    if (answer === undefined) {
      throw new Error(`the test has no answer for ${method} number ${position + 1}`)
    }
    if (answer instanceof Error) throw answer
    if (answer instanceof Response) return answer
    return json({ jsonrpc: '2.0', id: 1, result: answer })
  }
  return { fetch, calls }
}

/** The JSON-RPC methods a fake node was asked, in order. */
export function methodsOf(node: FakeFetch): string[] {
  return node.calls.map((call) => (bodyOf(call) as { method: string }).method)
}

/** A clock that does not wait: a sleep moves its time forward at once. */
export function fakeClock(start = 0) {
  let time = start
  const slept: number[] = []
  return {
    slept,
    now: () => time,
    sleep: async (ms: number, signal?: AbortSignal) => {
      signal?.throwIfAborted()
      slept.push(ms)
      time += ms
    },
    /** Time that passes on its own, as while a request is on its way. */
    pass: (ms: number) => {
      time += ms
    },
  }
}

/**
 * One fetch for a whole page, which talks to more than one server: each call
 * goes to the fake whose address its URL starts with. A call to any other
 * address fails as a network does, and stays in `calls` for the test to see.
 */
export function fakeNetwork(servers: Record<string, { fetch: typeof fetch }>): FakeFetch {
  const calls: FakeCall[] = []
  const fetch = async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const call = { url: String(input), init }
    calls.push(call)
    const address = Object.keys(servers).find((server) => call.url.startsWith(server))
    if (address === undefined) {
      throw new Error(`the test expects no call to ${call.url}`)
    }
    const { fetch: server } = servers[address]
    return server(input, init)
  }
  return { fetch, calls }
}

/** A server of files: a URL it knows answers with the bytes of its file, any other with HTTP 404. */
export function fakeFiles(files: Record<string, Uint8Array<ArrayBuffer>>): FakeFetch {
  const calls: FakeCall[] = []
  const fetch = async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const call = { url: String(input), init }
    calls.push(call)
    const bytes = files[call.url]
    return bytes === undefined ? new Response('Not Found', { status: 404 }) : new Response(bytes)
  }
  return { fetch, calls }
}

/** The answer of a node to a JSON-RPC call, as a response. */
export function rpc(result: string | null): Response {
  return json({ jsonrpc: '2.0', id: 1, result })
}

/** A promise that the test settles when it chooses to. */
export function deferred<T>(): { promise: Promise<T>; resolve: (value: T) => void } {
  let resolve!: (value: T) => void
  const promise = new Promise<T>((settle) => {
    resolve = settle
  })
  return { promise, resolve }
}
