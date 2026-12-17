# Ancorhash web app

The site of Ancorhash: React, TypeScript and Vite, with Tailwind for the
style. It uses no library for Ethereum and no router: Web Crypto, `fetch` and
the History API are enough.

It has two pages, as
[task 03](../../docs/tasks/03-site-and-demo-online.md) describes them:

- `/` says what Ancorhash is and has the demo: a file is hashed in the
  browser, its fingerprint is recorded on a test network, and the visitor
  gets a receipt.
- `/verify` checks an output against its receipt, in the browser and without
  the Ancorhash API: the file, the proof, the registry, and the record on the
  chain.

Any other path shows a "not found" page with links to the two.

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

`npm test` calls nobody and waits for nothing: the library and the pages are
given `fetch` and the clock from outside, and the tests give them their own.
No test needs a DOM. One test file runs
[`tools/verify_receipt.py`](../../tools/verify_receipt.py), always offline,
and is skipped when `python3` is not on the `PATH`; the workflow checks that
it is there, so that on GitHub the test cannot be skipped unnoticed.

## Settings

Only the demo has settings, read by `src/lib/config.ts`. The rest of the
site, the Verify page included, needs none.

| Variable | What |
|---|---|
| `VITE_API_BASE_URL` | The address of the Ancorhash API, without `/api`. Without it the development server calls `http://localhost:7071`, where Azure Functions Core Tools serves the API. A build never does: there the demo is switched off, and says so. |
| `VITE_TURNSTILE_SITEKEY` | The site key of the Cloudflare Turnstile widget. It is public. Without it the demo is switched off, and says so. For local development Cloudflare has a key that always passes, `1x00000000000000000000AA`. |

Both go into a `.env` file here, which git ignores, or into the environment
of the build. The build takes these two from there and nothing else:
`main.tsx` names them one by one, so that no other `VITE_` variable ends up
in the script.

## How it is made

| Folder | What |
|---|---|
| [`src/lib`](src/lib) | The library: hashing, the Merkle proof, reading a receipt, reading the chain, the client of the demo. It knows nothing of the pages. |
| [`src/pages`](src/pages) | What the two pages hold and do, in plain TypeScript: the states of the demo and of a verification, and what each one shows. No React, and every module has its tests. |
| [`src/components`](src/components) | React. The components show the state of a page and pass on what the visitor does: what to do about it is decided in `src/pages`. |

`App.tsx` chooses the page from the path, and moves between the two through
the History API. What the pages hold is created once, in `main.tsx`, and
lives outside React: each page is as it was when the visitor comes back to
it.

### The pages

| Module | What |
|---|---|
| `pages/demo.ts` | The demo: the networks, the file, Turnstile, one request, the wait after an HTTP 202, the receipt to download. |
| `pages/verify.ts` | The Verify page: the two files, the node, the four checks and what they come to, the search with the file alone, the sample. |
| `pages/files.ts` | Which of two files handed over together is the receipt. |
| `pages/route.ts` | The page of a path, and when a click on a link is for the page to handle. |
| `pages/format.ts` | Sizes and times as the pages write them. |
| `pages/store.ts` | The store a page keeps its state in. |

### The library

| Module | What |
|---|---|
| `hash.ts` | The SHA-256 of a file, with Web Crypto. |
| `merkle.ts` | The root an inclusion proof leads to, with the algorithm of RFC 9162, section 2.1.3.2, and the root of a run of one. |
| `receipt.ts` | Reading a receipt: the version, the file against the digest, the proof against the root, the registry against the one the site knows. |
| `chain.ts` | Reading the chain: `eth_chainId` and an `eth_call` of `anchoredAt(bytes32,address)`, as JSON-RPC over `fetch`. |
| `deployments.ts` | What the site knows on its own and never takes from a receipt: where `AncorhashRegistry` is on each chain, the explorer and a public node of that chain, and the addresses it can put a name on. |
| `demo.ts` | The client of the public demo: the networks, one record per request, the receipt to download, and the wait for a record whose transaction is still pending. |
| `config.ts` | The settings of the demo. |

## What holds across it

- **The file stays in the browser, and so does its name.** A request of the
  demo carries the SHA-256 of the file, a chain id, a Turnstile token and
  the fixed name `demo`. The name of the file goes into the receipt in the
  browser.
- **The demo never tries a request again on its own.** A Turnstile token is
  good for one request, and every request that passes Turnstile counts
  against the ceiling of the demo for the day. Each request has a widget of
  its own: the next one waits for a new token.
- **The demo hands over no receipt it has not checked, and none without a
  time.** Before a receipt can be downloaded, the library checks it against
  the digest it sent, with the rules of the Verify page. After an HTTP 202
  the page reads the chain through the public node for two minutes. If the
  record is still not there, it gives no receipt: it shows the transaction,
  and a button that reads the chain once more, without the API.
- **The Verify page never calls the Ancorhash API**, not even for the list
  of the networks. That call leaves from the home page, when it opens, and
  from nowhere else. The Verify page asks the node shown on it, and its own
  site for the sample.
- **What comes from the API or from a receipt is text.** It never becomes a
  link or HTML. The links to the explorer are made by the site, with
  `transactionUrl` and `addressUrl` and the explorer it knows for the chain:
  the `explorer_url` of a response is never one of them.
- **No request goes to anyone the privacy note does not name.** The typeface
  is the one of the system, and there is no script or font from another
  site. Turnstile is loaded from Cloudflare only once a file is chosen.

When the API answers with an error, the sentence to show is its `detail`,
which is written for whoever calls. The library has sentences of its own
only for when there is no `detail` to show: the network, CORS, a timeout, an
answer it cannot read.

## The receipt of the demo

The demo saves a receipt as the name of the file with `.receipt.json` after
it, as a detached signature is `file.pdf.sig`: `summary.json` and
`summary.csv` then have receipts with different names,
`summary.json.receipt.json` and `summary.csv.receipt.json`. The examples of
[`docs/examples`](../../docs/examples) are named the other way,
`summary.receipt.json` for `summary.json`, and the Verify page takes both.

When two files are handed to the Verify page together, the receipt is the
one whose name ends in `.receipt.json`. If neither ends so, it is the only
`.json`. Otherwise the page asks which of the two it is: an output can be a
`.json` too. A file over 1 MB is not read as a receipt.

## Verifying, as the script does

[`tools/verify_receipt.py`](../../tools/verify_receipt.py) is the reference.
`checkReceipt` makes the checks that need no chain, and `checkRecord` the
one that does, in the order of the script and with its strictness. The reason
of a refusal is the one the script gives, in its words, apart from what only
one of the two can say: "this page" for "this script", "the node" for "the
RPC", and the name of the script where the script names one of its options.

The page tells apart two things that the script reports alike. When the node
does not answer, serves another chain or answers something that cannot be
read, the fourth check was not made: the page says that it could not check,
not that the check failed, and the check can be repeated. A node may also be
a block behind, so the check can be repeated when it failed as well.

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

The page has two more limits of its own. Web Crypto hashes a file that is
all in memory, so the library refuses a file over 100 MB, and points to the
script. And the Verify page does not read a receipt over 1 MB.

## The sample of the Verify page

The Verify page can load a sample: `reconciliation.csv` and its receipt,
from [`docs/examples`](../../docs/examples). The build takes the two files
from there, with the `?url` import of Vite in `src/example.ts`: they are
never copied into the web app. The page fetches them as bytes, because a
digest is of the bytes of a file, not of its text.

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

## On Vercel

- Vercel's GitHub app must have access to the repository before the project
  can be connected to it.
- The root directory of the project is `src/Ancorhash.Web`, with "Include
  files outside the root directory in the Build Step" on: the build reads
  the sample from `docs/examples`.
- The domain is `ancorhash.io`, with `www.ancorhash.io` redirecting to it.
  At the registrar that takes an A record for the domain and a CNAME record
  for `www`, with the values that Vercel shows, once the parking records of
  the registrar are removed.
- [`vercel.json`](vercel.json) rewrites every path to `/index.html`, so that
  `/verify` opens directly, and sets `X-Content-Type-Options`,
  `Referrer-Policy` and `X-Frame-Options` on every response. A file that
  exists is served before the rewrite applies.
- `public/og.png` is the image of the Open Graph tags in `index.html`:
  1200×630, black on white, with the title. It was made once, as a
  screenshot of a page with that text, and is not built: nothing in
  `package.json` is there for it.
- `public/favicon.svg` is the icon of the site: the mark of Ancorhash, in
  white on a black tile. The mark in the header is the component `Mark`.
  The drawings and the short form are described in
  [`docs/brand`](../../docs/brand).
