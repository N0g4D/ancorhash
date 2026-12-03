# Ancorhash web app

The web app behind the site of Ancorhash: React, TypeScript and Vite, with
Tailwind for the style. It uses no library for Ethereum and no router: Web
Crypto and `fetch` are enough.

The pages are being rewritten, as
[task 03](../../docs/tasks/03-site-and-demo-online.md) describes: for now the
app shows one placeholder page. What is here and finished is the library the
pages are built on, in [`src/lib`](src/lib), with its tests.

## Run, test, build

The version of Node is in one place, `engines` in `package.json`: the
workflow [`web.yml`](../../.github/workflows/web.yml) reads it from there,
and so does Vercel.

```bash
npm ci
npm run dev      # the development server, on http://localhost:5173
npm run lint
npm test
npm run build    # type-checks the app and the tests, then builds into dist/
```

`npm test` calls nobody and waits for nothing: the library is given `fetch`
and the clock from outside, and the tests give it their own. One test file
runs [`tools/verify_receipt.py`](../../tools/verify_receipt.py), always
offline, and is skipped when `python3` is not on the `PATH`; the workflow
checks that it is there, so that on GitHub the test cannot be skipped
unnoticed.

## Settings

Only the demo has settings, read by `src/lib/config.ts`. The rest of the
site needs none.

| Variable | What |
|---|---|
| `VITE_API_BASE_URL` | The address of the Ancorhash API, without `/api`. Without it the development server calls `http://localhost:7071`, where Azure Functions Core Tools serves the API. A build never does: there the demo is switched off, and says so. |
| `VITE_TURNSTILE_SITEKEY` | The site key of the Cloudflare Turnstile widget. It is public. Without it the demo is switched off, and says so. For local development Cloudflare has a key that always passes, `1x00000000000000000000AA`. |

Both go into a `.env` file here, which git ignores, or into the environment
of the build.

## The library

| Module | What |
|---|---|
| `hash.ts` | The SHA-256 of a file, with Web Crypto. |
| `merkle.ts` | The root an inclusion proof leads to, with the algorithm of RFC 9162, section 2.1.3.2, and the root of a run of one. |
| `receipt.ts` | Reading a receipt: the version, the file against the digest, the proof against the root, the registry against the one the site knows. |
| `chain.ts` | Reading the chain: `eth_chainId` and an `eth_call` of `anchoredAt(bytes32,address)`, as JSON-RPC over `fetch`. |
| `deployments.ts` | What the site knows on its own and never takes from a receipt: where `AncorhashRegistry` is on each chain, the explorer and a public node of that chain, and the addresses it can put a name on. |
| `demo.ts` | The client of the public demo: the networks, one record per request, the receipt to download, and the wait for a record whose transaction is still pending. |
| `config.ts` | The settings of the demo. |

Three rules hold across it:

- **The file stays in the browser, and so does its name.** A request of the
  demo carries the SHA-256 of the file, a chain id, a Turnstile token and
  the fixed name `demo`. The name of the file goes into the receipt in the
  browser.
- **The demo never tries a request again on its own.** A Turnstile token is
  good for one request, and every request that passes Turnstile counts
  against the ceiling of the demo for the day.
- **The demo hands over no receipt it has not checked.** Before a receipt can
  be downloaded, the library checks it against the digest it sent, with the
  rules of the Verify page. If it does not pass, that is an error, and there
  is nothing to download.

When the API answers with an error, the sentence to show is its `detail`,
which is written for whoever calls. The library has sentences of its own
only for when there is no `detail` to show: the network, CORS, a timeout, an
answer it cannot read.

## Verifying, as the script does

[`tools/verify_receipt.py`](../../tools/verify_receipt.py) is the reference.
`checkReceipt` makes the checks that need no chain, and `checkRecord` the
one that does, in the order of the script and with its strictness. The reason
of a refusal is the one the script gives, in its words, apart from what only
one of the two can say: "this page" for "this script", "the node" for "the
RPC", and the name of the script where the script names one of its options.

A table of receipts, good and altered, keeps the two together:
`src/test/receipts.ts`. The unit tests read the expected verdicts from it,
and `differential.test.ts` runs every one of those receipts through the
library and through the script, and fails unless the verdict and the reason
are the same.

### Where the page and the script differ

The page reads the JSON of a receipt with `JSON.parse`, the script with the
`json` module of Python. On a receipt that the API wrote, they agree. They
part on documents that no API writes:

1. **A whole number written with a fraction or an exponent**, such as `1.0`
   or `3e0`. For `JSON.parse` it is the number, so the page takes
   `"version": 1.0` for version 1. For Python it is a float, and the script
   refuses it: `leaf_index is not an integer: 0.0`. This is the one case in
   which the page accepts a receipt that the script refuses, and it is
   accepted on purpose: closing it would take a JSON parser written by hand.
2. **An integer past 2^53** in `leaf_index`, `tree_size`, `chain_id` or
   `anchored_at_unix`. Python reads it exactly. `JSON.parse` does not, and
   the page refuses a number it cannot read exactly, and points to the
   script.
3. **`NaN`, `Infinity` and `-Infinity`**, which are not JSON. Python reads
   them as numbers; `JSON.parse` refuses the whole file.
4. **A document built to reach the limits of a parser**, in a field that no
   check reads: nested thousands of levels deep, or with an integer
   thousands of digits long. `JSON.parse` reads it. What the script does
   depends on the version of Python: some refuse it, some stop with an
   error, some read it.

The first three are pinned by tests, on both sides. In the second and the
third the page is the stricter of the two.

The page has one more limit of its own. Web Crypto hashes a file that is all
in memory, so the library refuses a file over 100 MB, and points to the
script.

## The public node

The site reads Sepolia through `https://ethereum-sepolia-rpc.publicnode.com`,
unless the visitor gives another node. A page can call it only if the node
answers a request from another origin: on 3 December 2026 it answered both
the preflight and a `POST` with `Access-Control-Allow-Origin: *`. The check
is two commands:

```bash
curl -si -X OPTIONS https://ethereum-sepolia-rpc.publicnode.com \
  -H 'Origin: https://example.com' \
  -H 'Access-Control-Request-Method: POST' \
  -H 'Access-Control-Request-Headers: content-type'

curl -si https://ethereum-sepolia-rpc.publicnode.com \
  -H 'Origin: https://example.com' \
  -H 'Content-Type: application/json' \
  --data '{"jsonrpc":"2.0","id":1,"method":"eth_chainId","params":[]}'
```
