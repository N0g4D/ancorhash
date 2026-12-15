# Task 03: the site and the demo online

Start after PR 1 of task 02 is merged: the Verify page reads receipts, and
their format is settled there. PR 2 of task 02, the records under an
organisation's key, does not block this task and can come after it.

## Why

The repository proves that the idea works, and nobody can try it. The web app
still shows the first product: a checkout that simulates a payment, an
extraction with Azure AI that uploads the file, and Italian text. This task
puts a site at ancorhash.io that says in one page what Ancorhash is, lets
anyone record a file on a test network without installing anything, and lets
anyone verify a receipt in the browser, without Ancorhash.

## Decisions already taken

1. **The API runs on Azure Functions, Flex Consumption plan, in North
   Europe**, the region of the Key Vault. .NET 10 on the isolated worker,
   instances of 2,048 MB, no always-ready instances, and **one instance at
   most** (`maximumInstanceCount: 1`). The rate limits, the memory of pending
   transactions and the lock on the relayer's nonce all live in the memory of
   one instance, and one instance is also a ceiling on the cost. Microsoft's
   documentation gives 1 as the lowest value; if the deployment refuses it,
   stop and say so, because with more instances those limits must be thought
   again. The plan scales to zero: the first request after a quiet period
   waits for a cold start.
2. **Nothing sits in front of the API**: no Front Door, no CDN, no proxy. The
   limit per IP of the demo needs the caller's address, and behind a proxy
   the Function App sees only the proxy.
3. **The site is the web app in `src/Ancorhash.Web`, on Vercel**, built from
   `main`, at `ancorhash.io`, with `www.ancorhash.io` redirecting to it.
4. **The site is in English**: two pages, `/` and `/verify`.
5. **The demo records one output per request, on Sepolia only.** The file
   never leaves the browser, and neither does its name: the request carries
   the digest and a fixed `document_id`.
6. **Verifying happens in the browser and never calls the Ancorhash API.** The
   page follows the same rules as `tools/verify_receipt.py` (decision 7 of
   task 02): it reads only receipts of version 1, wants a proof, accepts only
   the registry it knows for the receipt's chain, and reads the chain through
   a public node that the visitor can replace with their own.
7. **What does not belong to the product goes away**: the extraction with
   Azure AI Document Intelligence, in the API and in the web app, and the
   simulated checkout. The cost estimate of `GET /api/v1/chains` stays: the
   integrations use it.
8. **The API answers in English.** Every message that reaches a client is in
   English. Comments and log messages stay in Italian, as `CLAUDE.md` says.
9. **Infrastructure as code, in one Bicep file.** It creates everything the
   API needs except the Key Vault and the relayer key, which exist already. A
   new key, or a new version of it, would be a new relayer address: the
   template only refers to them.
10. **The Function App has a user-assigned managed identity**, as in
    Microsoft's sample for this plan. On its own storage account it has the
    roles the sample gives it. On the vault it has two and no others: Key
    Vault Crypto User on the relayer key, to read the public key and sign,
    and Key Vault Secrets User on the vault. The secrets of the app are
    secrets of the vault, loaded through `KeyVault__Uri`: `Api--KeyHashes`,
    `Turnstile--SecretKey`, and the RPC URL of each network, which carries a
    provider key (`Blockchain--Networks--11155111--RpcUrl`). The vault holds
    nothing else: the app reads every secret in it.
11. **The site sets no cookies of its own and has no analytics.** Its only
    third parties are Cloudflare Turnstile, on the demo once a file is
    chosen, and the public node: on the Verify page, and on the demo while it
    waits for a record. The typeface is the one of the system, and no script
    or font comes from another site.

## Work, in four pull requests

Keep them separate and in this order. The first three do not depend on
Azure: each one builds and passes its tests on its own. The fourth comes
after the checks on the deployed app.

### PR 1: the API, ready for the public

- **Remove the extraction.** `POST /api/v1/extract`, its service, options,
  exceptions and models, the `Azure.AI.DocumentIntelligence` package, and
  every mention in the README. The API must start without any `AI__*`
  setting.
- **English responses.** Every `detail` of an error and every validation
  message, in the functions, in the middleware and in Core.
- **Errors that say nothing about the inside.**
  - A failed transaction (`BlockchainTransactionException`) is HTTP 500 with a
    fixed message. Today the response carries the message of the inner
    exception.
  - Any other exception in a notarization endpoint is HTTP 500 with a fixed
    message, logged with the exception. This is where a Key Vault that
    refuses a signature ends up.
- **Limits on what comes in.**
  - A request body over 1 MB on the endpoints for integrations, or over
    16 KB on the demo, is HTTP 413. The limit holds while reading, also when
    the request has no `Content-Length`. A run of 1,000 items with the
    longest identifiers is under 400 KB.
  - A `document_id` longer than 256 characters is HTTP 400.
- **A ceiling on the demo for the whole day.** New setting
  `Demo:MaxRequestsPerDay` (default 500, from 1 to 100,000, validated at
  startup). Requests to `/api/v1/demo/notarize` that pass Turnstile count
  against it, in a window of 24 hours; over it, HTTP 429 with `Retry-After`.
  It protects the relayer's funds from many addresses at once. The counter is
  in memory like the others: it starts again when the instance is recycled,
  and the README says so.
- **Telemetry.** With `APPLICATIONINSIGHTS_CONNECTION_STRING` set, the worker
  exports to Azure Monitor (`UseAzureMonitorExporter`, already referenced in
  `Program.cs`); without it, to the console as today. `host.json` keeps
  `telemetryMode: OpenTelemetry`.
- README: the endpoint table and the section on security.

### PR 2: the web app

Rewrite `src/Ancorhash.Web`. Keep React, TypeScript, Vite, Tailwind and the
Turnstile component. Add no library for Ethereum and no router: Web Crypto,
`fetch`, and a switch on the path are enough. The switch reads the path of
the address, and a link between the two pages moves through the History API.
A path that is neither `/` nor `/verify` shows a "not found" page with links
to the two.

What the two pages hold and do, the states of the demo and of a
verification, is in functions without React, with unit tests: the components
only show it.

**Look.** Black on white, minimal and with high contrast, as the app was
before: Tailwind's neutral greys, the system typeface, and monospace for
hashes and addresses, which break at the end of a line and never widen the
page. One theme, light. No gradients, no illustrations, no icon library, no
animation beyond the spinner. It must read well on a phone too. It should
read like documentation, not like a landing page for a token.

**Library, in `src/lib`, with unit tests (Vitest)**

- SHA-256 of a file, as today. Web Crypto needs the whole file in memory:
  over 100 MB the library refuses the file, with a clear error that points
  to `tools/verify_receipt.py`.
- The Merkle proof: the root from a digest, `leaf_index`, `tree_size` and the
  audit path, with the algorithm of RFC 9162 section 2.1.3.2, and the root of
  a run of one. In JavaScript the bitwise operators work on 32 bits: the
  algorithm takes `leaf_index` and `tree_size` as BigInt.
- Reading a receipt: the same checks, in the same order and with the same
  strictness as `tools/verify_receipt.py`, which is the reference. Numbers
  are JSON numbers, not strings; hashes are exactly 32 bytes in hex.
  - The file is decoded as strict UTF-8 (`TextDecoder` with `fatal`), with
    or without a byte order mark, as the script does.
  - The JSON is read with `JSON.parse`: no parser is written by hand. A
    number written `1.0` is 1 for `JSON.parse` and a float for the script,
    so the library accepts it and the script does not. It is the one
    difference that is accepted, and the README of the web app says so,
    with the other points where `JSON.parse` and Python read a number
    differently.
  - An integer that is not a safe integer is refused: past 2^53 the library
    would not be reading the number that is in the file.
- The known deployments: AncorhashRegistry on Sepolia
  (`0x929673BD5629c84453aA1d2d733aA31836E62fCE`), the explorer of each chain,
  and the known anchorers. Today there is one, the relayer of the demo:
  `0xA2642Fb7fd209B3d7b875A2B88e2b3BF8d32EA7B`.
- Reading the chain: `eth_chainId` and `eth_call` of `anchoredAt(bytes32,
  address)` (selector `0x217a828a`) with `fetch`, against a node URL. What
  the registry returns is a uint256: it is read, and compared with
  `anchored_at_unix`, as a BigInt. The default for Sepolia is
  `https://ethereum-sepolia-rpc.publicnode.com`. It must answer a request
  from another origin: on 3 December 2026, with curl, it answered the
  preflight (`OPTIONS` with `Origin` and `Access-Control-Request-Headers:
  content-type`) and a `POST` with `Origin`, and the library read a record
  through it from a page in Chrome. If it stops, choose a public endpoint
  that does and say which in the pull request.
- The client of the demo: `GET /api/v1/demo/chains`, `POST
  /api/v1/demo/notarize`, the receipt to download and the wait after an
  HTTP 202, as the page `/` describes them below. `fetch` and the clock are
  passed in from outside: the tests wait for nothing and call nobody.

**Page `/`**

1. Header: the name, and links to the demo, to Verify and to GitHub.
2. Opening, with the text of the appendix.
3. How it works, in three steps, with the text of the appendix.
4. The demo:
   - a file is chosen or dropped; the page shows its name, its size and its
     SHA-256, computed in the browser;
   - Turnstile, then one button. The widget is on the page only once a file
     is chosen, and each request has a widget of its own: a token is good
     for one request. The request to `/api/v1/demo/notarize` carries the
     digest, the chain id of Sepolia, the token and `document_id: "demo"`;
   - while it waits, the page says that a block on Sepolia takes about 12
     seconds;
   - HTTP 200: the time of the record in UTC and in local time, whether the
     file was already recorded, the address it is under, a link to the
     transaction when there is one, a button that downloads the receipt and a
     link to Verify. That link carries the file and its receipt with it, in
     memory: the Verify page opens with both loaded and makes its checks.
     Going back, the demo is as it was;
   - HTTP 202: the page does not ask the API again. It reads `anchoredAt`
     from the chain through the public node every few seconds, for two
     minutes at most, and completes the receipt with the time it reads, in
     the form the API gives it: `2026-12-02T11:36:12Z`, without
     milliseconds. When the two minutes pass without a record, the page
     offers no receipt without a time: it shows the link to the transaction
     and a button that reads the chain again, without calling the API;
   - the receipt it downloads is the response without `status` and
     `already_anchored`, with `document_id` set to the name of the file, in
     the browser. It is saved as `<file name>.receipt.json`, as a detached
     signature is `file.pdf.sig`: the receipts of `summary.json` and
     `summary.csv` then have different names. Before giving it, the page
     verifies it with its own rules against the digest it sent: the version,
     the digest, the proof, the registry. If it does not pass, that is an
     error, and there is nothing to download;
   - HTTP 429, 403, 400, 5xx and a network that does not answer each get a
     sentence that says what to do. Since PR 1 the API answers in English,
     with sentences written for whoever calls: when a response has a
     `detail`, the page shows that. It has sentences of its own only when
     there is none to show: the network, CORS, a timeout. The two HTTP 429,
     for an address and for the ceiling of the day, differ only in their
     `detail`: `Retry-After` cannot be read from another origin;
   - the page never tries a request again on its own. Every request that
     passes Turnstile counts against the ceiling of the day, and a token is
     good for one request.
   - The networks still come from `GET /api/v1/demo/chains`, called when the
     page `/` opens, and from nowhere else: it also wakes the API before the
     visitor chooses a file. With one network the page shows no selector.
5. What a record proves, and what it does not: the text of the appendix.
6. Built for the Microsoft stack, the state of the project, and how to reach
   the author: the text of the appendix.
7. Footer: licence, GitHub, and the privacy note of the appendix.

**Page `/verify`**

- Two inputs, by choosing or dropping: the output and its receipt. Dropping
  both at once works: the receipt is the file whose name ends in
  `.receipt.json`; if neither ends so, the only `.json`; otherwise the page
  asks which of the two is the receipt. In `docs/examples`, `summary.json`
  is an output. A receipt over 1 MB is not read.
- The node the page will call is on the page before any call, with a way to
  replace it.
- The page never calls the Ancorhash API, not even for the list of the
  networks.
- With both, four checks, shown one under the other with their outcome:
  1. the file matches the digest of the receipt;
  2. the proof leads to the root of the receipt;
  3. the registry is AncorhashRegistry on the receipt's chain;
  4. that registry holds a record of the root under the receipt's anchorer,
     at the receipt's time.
  The first check that fails stops the others and says why, in the words of
  the script where it has them. The page tells "could not check" from "the
  check failed": when the node does not answer, or what it answers cannot be
  read, nothing was learnt about the record. The fourth check has a button
  to repeat it: a node may not answer, or be a block behind.
- When all four pass, the page says what was proved and no more: this file
  existed, in this exact form, no later than the time of the record, in UTC.
  Then the address the record is under, with its name when the page knows it
  and, when it does not, a sentence saying that the page cannot tell whose
  address it is. Then the network, saying that it is a test network when it
  is.
- With the file alone, the page looks for a record of the file on its own: the
  root of a run of one, under each known anchorer. The search starts from a
  button, not by itself. It says when and under whom it was recorded, or
  that it found no record of the file alone and that an output of a larger
  run needs its receipt.
- A link loads the sample output and its receipt of `docs/examples`. The
  build takes them from there: they are not copied by hand into the web app.
  The page gets them as bytes (`?url` and `fetch`), not as text: a digest is
  of the bytes. On Vercel this needs the project setting that includes
  files outside the root directory in the build step.
- A link to `tools/verify_receipt.py` and one to `docs/receipts.md`, for
  those who want to check without this page.

**Around the pages**

- `index.html`: `lang="en"`, title, description, Open Graph tags, and the
  favicon at `/favicon.svg` (today it points to `/public/favicon.svg`, which
  does not exist in a build). The Open Graph tags include an image: a PNG of
  1200×630, black on white, with the title, made once and saved in
  `public/`, with no new dependency in the project. `og:url` is
  `https://ancorhash.io/`.
- `vercel.json` in `src/Ancorhash.Web`: the rewrite to `/index.html` that
  Vercel documents for single-page apps built with Vite, so that `/verify`
  opens directly, and the headers `X-Content-Type-Options: nosniff`,
  `Referrer-Policy: strict-origin-when-cross-origin` and `X-Frame-Options:
  DENY`.
- Environment: `VITE_API_BASE_URL` and `VITE_TURNSTILE_SITEKEY`. Without
  `VITE_API_BASE_URL` the app calls `http://localhost:7071` in development
  only: in a production build the demo is disabled and says so, as it is
  without a site key. The rest of the site works.
- The README of the folder is still Vite's template: replace it with what
  the app is and how to run, test and build it.
- A workflow `web.yml`: on a push that touches `src/Ancorhash.Web`,
  `docs/examples`, `tools` or the workflow, `npm ci`, lint, tests and build.
  It checks that `python3` is there, for the differential test. The version
  of Node is in one place, `engines` in `package.json`, and the workflow
  reads it from there.
- Remove what is left of the old product: the checkout, the service fee, the
  extraction, the selector of paid networks, the Italian text.
- The pages work with the keyboard alone, the drop areas are buttons with a
  label, and an outcome is announced to a screen reader when it arrives.
- Nothing that comes from the API or from a receipt becomes a link or HTML:
  it is text. The links to the explorer are made by the site, with
  `transactionUrl` and `addressUrl`.
- No request goes to a third party beyond the ones of the privacy note: the
  typeface is the one of the system, and there is no script or font from
  another site.

### PR 3: infrastructure and how to deploy

- `infra/main.bicep`, starting from Microsoft's Bicep quickstart for the Flex
  Consumption plan (see the references). It creates:
  - a storage account with shared keys disabled, and the container for
    deployments;
  - a Log Analytics workspace with a daily cap (parameter, 0.5 GB by
    default) and Application Insights on it. Application Insights keeps
    local authentication on, unlike Microsoft's sample: the connection
    string in the app settings is then all that the host and the worker
    need, and the code does not change;
  - the user-assigned identity and its role assignments (decision 10). Look
    the role ids up with `az role definition list`, do not write them from
    memory;
  - the plan (`FC1`) and the Function App: runtime `dotnet-isolated` 10.0,
    2,048 MB, `maximumInstanceCount` 1, HTTPS only, and CORS for the origins
    of the site, a parameter that is a list;
  - the app settings that are not secrets: the storage and Application
    Insights connections, `AZURE_CLIENT_ID`, `KeyVault__Uri`,
    `Blockchain__RegistryAddress`, the two `Blockchain__Relayer__*`, and for
    Sepolia `Name`, `NativeCoinId`, `IsTestnet` and `ExplorerUrl`.
  It does not set `FUNCTIONS_WORKER_RUNTIME`, which this plan refuses as an
  app setting, nor `AZURE_FUNCTIONS_ENVIRONMENT`, nor anything that holds a
  secret. The vault and the key are `existing` resources, by name: the vault
  is in the resource group of the deployment, and uses the Azure RBAC
  permission model, not access policies. Parameters have no default that is
  specific to one subscription; outputs give the host name of the app and
  the principal id of the identity.
- `infra/README.md`, the guide to deploy in one's own tenant, in the order of
  "By hand" below, which is the order a person follows:
  1. what must exist first: the vault with the relayer key (the README of
     the repository says how), in the resource group of the deployment and
     with the RBAC model, and how to check the two; the roles a person
     needs, to assign the roles of the template and to write secrets;
  2. Cloudflare: the Turnstile widget;
  3. the API key;
  4. the three secrets of decision 10, set without showing their value: the
     commands read a value without writing it in the command line or in the
     history of the shell, and turn the output of `az` off, since
     `az keyvault secret set` prints the value otherwise;
  5. `az deployment group what-if`, then `create`;
  6. publishing the code with Azure Functions Core Tools, and with the Azure
     CLI as the alternative;
  7. Vercel: for its settings the guide points to the README of the web app,
     and does not repeat them. Preview deployments have other origins, so
     the demo does not work there, and the guide says so;
  8. the checks of the appendix;
  9. what it costs when idle and under abuse, and how to set a budget alert.
     The relayer's balance is the real ceiling of what an abuse of the demo
     can spend: the guide says to keep little test ETH there, and how to
     read the balance;
  10. what the template does not do, with what turning local authentication
      off in Application Insights would take: the role for the identity, and
      the credential in the exporter;
  11. what to do when it does not start, with the known problem of .NET 10 on
      this plan (see the references).
- A workflow `infra.yml` that compiles the template with `az bicep build` on
  a push that touches `infra`.
- Do not create or change anything in Azure. `az bicep build` and, with an
  `az login` that works, `az deployment group what-if` are the only commands
  to run against the template.

### By hand, between PR 3 and PR 4

The guide of PR 3 has the commands. In this order:

1. Cloudflare: a Turnstile widget for the host name `ancorhash.io`, which
   covers its subdomains. The site key goes to Vercel, the secret to the
   vault.
2. A new API key for the deployed API, as the README says: its hash goes to
   the vault, and the key stays in a password manager.
3. Azure: the three secrets, the deployment of the template, the code.
4. Vercel: the project connected to the repository, root directory
   `src/Ancorhash.Web` with "Include files outside the root directory in the
   Build Step" on, the two environment variables, and the domain, with the
   DNS records that Vercel shows for it.
5. The checks of the appendix.
6. A budget alert on the subscription.

Done on 11 December 2026. The site is at `https://ancorhash.io`, and the API
at `https://ancorhash-api.azurewebsites.net`, on Flex Consumption in North
Europe. Of the six checks, 1, 2, 3, 5 and 6 passed: a file recorded from the
site gave a receipt that passes `/verify` and the script. Check 4 did not:
the log line of the 429 carried `127.0.0.1`, not the caller's address.

On 15 December 2026, with the code of PR 4 (commit `46103ee`), the template
was deployed again on the deployment that existed already, with the same
command, and it succeeded. Then the code was published from the branch of
the PR. The Function App has 14 app settings: `Demo__ClientAddressHeader` is
there, and `Demo__TrustedProxyCount`, which had been added by hand, is gone.

Check 4 passed. Six requests, each with a made-up `X-Forwarded-For` and a
made-up `CLIENT-IP` in a different form: one value; two lines; a list;
`::ffff:203.0.113.4%x, 203.0.113.44:4444`;
`[2001:db8::5%x, 203.0.113.55]:5555`; and `2001:db8::6%x` under the name
`Client-Ip`. The answers were five HTTP 403 and then HTTP 429. The log had
one line, "Rate limit superato", with the public address of whoever sent
them, and no warning: the platform replaced the header in all six forms.
The Functions host was at version 4.1056.250.

After that, a file recorded from the site gave a receipt that passes
`/verify`: CORS, Turnstile and signing work after the template was deployed
again. So all six checks of the appendix pass.

### PR 4: after the checks

- **The caller's address.** The check did not confirm that the Functions
  host gives the app the caller's address. A temporary diagnostic, on a
  branch that was never merged, logged what the host and the worker see of a
  request to `POST /api/v1/demo/notarize`. Its code stays in the tag
  `diag-client-address`. On Flex Consumption, on 11 December 2026, with
  version 4.1055.300 of the Functions host:
  - `X-Forwarded-For` reaches the host with the caller's address and port
    appended by the platform, after the made-up values. It does not reach
    the worker: the host passes the request on with the header rewritten to
    one value, the address of whoever connected to the host, which on this
    plan is a local component of the platform. The Forwarded Headers
    middleware of the worker consumes it, so the address of the connection
    is `127.0.0.1`, with port 0;
  - `CLIENT-IP` is written by the platform, with the caller's address and
    port, and reaches the worker. It replaces what the caller sends under
    that name: a made-up value, two lines, a list, or the name written
    `Client-Ip`. In every case the worker got one line with one value, the
    true one;
  - `CLIENT_IP`, with an underscore, `X-Client-IP`, `X-Azure-ClientIP`,
    `X-Azure-SocketIP`, `X-Real-IP`, `X-Forwarded-Client-Ip` and
    `True-Client-IP` reach the worker as the caller wrote them.

  So in the worker `X-Forwarded-For` never carries the caller,
  `Demo:TrustedProxyCount` has nothing to count, and the one header that
  holds is `CLIENT-IP`. The API then trusts no header, unless the deployment
  tells it which one the platform writes:
  - `Demo:TrustedProxyCount`, its validation and the reading of
    `X-Forwarded-For` go away. A `Demo__TrustedProxyCount` left in the
    environment does not stop the app from starting;
  - a new setting, `Demo:ClientAddressHeader`, is the name of the header in
    which the platform in front of the API writes the caller's address, and
    which a caller cannot write. It is empty by default, and validated at
    startup: empty, or the name of a header. Empty, the address is the one
    of the connection, whatever the request carries. With a name, it is the
    value of that header, but only if the header has one line with one
    value, and that value is an IP address, with or without a port. An
    address with a zone, such as `fe80::1%eth0`, does not count. In every
    other case it is the address of the connection, never another value.
    The name is matched without regard to case, and it is that name alone;
  - when the name is set and the header gives no address, the middleware of
    the rate limit logs a warning, one for each request, with the name of
    the header and never its value: it is how to notice that the platform
    stopped writing it;
  - `infra/main.bicep` sets `Demo__ClientAddressHeader` to `CLIENT-IP`;
  - the README says where the address comes from now, and that nothing must
    sit in front of the API (decision 2): behind a proxy, `CLIENT-IP` would
    be the address of the proxy.
- README: the address of the site at the top, the roadmap (the demo online,
  the page to verify), and "Verify it yourself" with a line for the page.
- The guide: check 4 as in the appendix, with what the diagnostic showed;
  the shell variable `API_HOST` in place of `HOST`, which in zsh is the name
  of the machine; and what to do on a deployment that exists already. The
  README of the web app: what connecting the project and the domain on
  Vercel took.

## Tests

**PR 1**

- The API starts with no `AI__*` setting.
- Each limit: a body over the size, with and without `Content-Length`; a
  `document_id` of 257 characters; the request after the daily ceiling, and
  the first one of the next window.
- A failed transaction and an unexpected exception give HTTP 500 with the
  fixed message, and the response never contains the message of the
  exception.
- The tests that check the text of a response check the English text.

**PR 2**

- The Merkle proof against appendices A, B, C and D of task 02.
- Reading a receipt: every case that `tools/verify_receipt.py` refuses is
  refused, for the same reason. The cases are in "Tools and docs" and in the
  tests of task 02: no version or another version, no proof, numbers as
  strings, hashes that are not 32 bytes, an unknown registry, an unknown
  chain.
- Reading the chain, with `fetch` replaced: the node of another chain, no
  contract at the address, no record, a time that differs from the receipt's,
  a receipt without time that finds its record.
- The receipts in `docs/examples` verify against their outputs, offline.
- The client of the demo, with `fetch` and the clock replaced: what a
  request carries, the receipt to download, a receipt that does not pass
  the checks of the page, each error with its sentence, no second attempt,
  and the wait after an HTTP 202.
- A differential test: the same receipts, good and altered, go through the
  library and through `tools/verify_receipt.py` without `--rpc`, and the
  verdict must be the same. Skipped when `python3` is not on the PATH; the
  workflow checks that it is there.
- The states of the two pages, without React and without a DOM. The demo:
  no call before the page `/` opens, a token spent on one request, each
  answer of the API, the wait after an HTTP 202 and what the page offers
  when the two minutes pass. The Verify page: each outcome of the four
  checks, a node that gives nothing to go on, the check repeated, the search
  with the file alone, two files handed over together, a receipt over 1 MB.
- Lint and build pass, and the build has no trace of the old product.

**PR 3**

- `az bicep build infra/main.bicep` gives no errors and no warnings.

**PR 4**

- The address with no header configured: the connection, also with a
  made-up `X-Forwarded-For` and a made-up `CLIENT-IP`.
- With the header: IPv4 and IPv6, with and without a port, an IPv4 mapped in
  IPv6, the name in another case; and the cases that give the connection: no
  header, two lines, a list, an address with a zone, a list after a zone, a
  text, an empty value, `CLIENT_IP` in place of `CLIENT-IP`.
- The middleware: two addresses in the header have a counter each; one
  address with other made-up headers has one; six lists after a zone, each
  with another first address, have one, the one of the connection; the
  warning comes once for each request, with the name, and a secret put as
  the value is in no log.
- The demo: Turnstile gets the address of the header.
- The setting: empty by default, names of headers accepted, anything else
  refused at startup with its message, and a leftover
  `Demo__TrustedProxyCount` ignored.

## Done when

- `https://ancorhash.io` opens the site, and a file recorded through the demo
  gives a receipt that passes both `/verify` and `tools/verify_receipt.py`.
- `/verify` gives the same verdict as the script on the examples of the
  repository and on a receipt with one byte changed.
- Neither the file nor its name leaves the browser: the request of the demo
  carries a digest, a chain id, a token and `"demo"`.
- The API in Azure holds no secret in its app settings and no private key
  anywhere.
- The checks of the appendix pass.

## Not in this task

Records under an organisation's key (PR 2 of task 02), continuous deployment
of the API from GitHub, a custom domain for the API, a template that also
creates the vault and the key, limits that survive a restart, storage of
receipts on the server, the Power Automate Desktop subflow, the custom
connector, mainnet.

## Appendix: the text of the site

Use it as it is. The sentences for the states of the demo and of the Verify
page that are not here follow the same voice: short, plain, no exclamation
marks, nothing that promises more than a record proves.

**Opening**

- Above the title: Open source · Apache-2.0 · Ethereum Sepolia testnet
- Title: Proof of what an automated process produced, and when.
- Text: Bots, RPA flows and AI agents produce documents, reports and
  decisions that someone may need to check months later. Ancorhash records a
  fingerprint of each output on a public blockchain when the output is
  produced. Anyone who holds the output can later prove that it existed at
  that time and has not changed since, without trusting Ancorhash, the
  operator of the bot or its logs.
- Buttons: Try the demo · Verify a receipt · View on GitHub

**How it works**

1. The bot hashes its output where it runs. SHA-256, in a script, in the
   browser or in a Power Automate Desktop flow. The file never leaves the
   company: only its fingerprint does.
2. Ancorhash records the run on a public chain. One record for the whole
   run, whatever its size, on a contract with no owner and no way to change
   it. The bot gets a receipt for each output.
3. Anyone checks it later, without asking Ancorhash. With the output and its
   receipt: SHA-256, and one read from the chain. On this site, with a short
   script, or by hand.

**The demo**

- Title: Try it
- Text: Choose any file. Its SHA-256 is computed in your browser: the file is
  not uploaded, and neither is its name. The fingerprint is recorded on
  Ethereum Sepolia, a test network, and you get a receipt that you can
  verify.

**What a record proves, and what it does not**

- It proves that this exact file existed no later than the time of the
  record, and that the record has not changed since.
- It does not prove that the content is correct, or who is behind the
  address that recorded it. An organisation makes its address meaningful by
  publishing it.
- The time of a block is solid evidence of "no later than". It is not a
  qualified timestamp in the eIDAS sense.

**Built for the Microsoft stack**

Ancorhash is meant to run in the Azure tenant of the organisation that runs
the bots: the API on Azure Functions, the signing keys in Azure Key Vault,
which they never leave, and Power Automate as the first client. The people
who run the bots need no wallet and no cryptocurrency.

**State of the project**

Early. The registry runs on a test network and the code has not been
audited. Do not rely on it yet for anything that matters.

**The author**

Built by Alessio Malerba, Power Platform solution architect and Solidity
developer. I am looking for a first pilot: if you run bots or agents whose
outputs someone else has to trust, write to me. Links: LinkedIn
(`https://www.linkedin.com/in/alessiomalerba-tech/`) and
`https://alessiomalerba.it`.

**Verify**

- Title: Verify a receipt
- Text: Drop an output and its receipt. The check runs in your browser:
  SHA-256, the proof in the receipt, and one read from the chain through the
  node below. Nothing is sent to Ancorhash.
- Under the node: This page trusts this node for what the chain says. If you
  run your own, use it.

**Privacy**

This site sets no cookies of its own and has no analytics. It is served by
Vercel, and its home page asks the Ancorhash API on Azure which networks the
demo uses: both see your IP address, as any server does. The demo sends the
SHA-256 of your file to the API, which logs your IP address to limit abuse.
Cloudflare Turnstile checks that the request comes from a person, under
Cloudflare's privacy policy, and is loaded only when you choose a file. The
Verify page talks only to the blockchain node shown on it. While it waits
for a record, the demo reads the chain through the public node. A node sees
your IP address and the record you ask for. Records on a public chain are
permanent: a fingerprint cannot be turned back into the file, but anyone who
has the same file can find its record.

## Appendix: checks after the deployment

1. `GET https://<host>/api/v1/demo/chains` answers with Sepolia.
2. `GET https://<host>/api/v1/chains` without a key is HTTP 401, and with
   the new key it answers.
3. From the site, a file goes through the demo, and its receipt passes
   `/verify` and the script.
4. The client's address. Six requests in a row to
   `/api/v1/demo/notarize`, each with a different made-up `CLIENT-IP` and a
   different made-up `X-Forwarded-For`: five HTTP 403, and then HTTP 429. In
   Application Insights, the log line of that 429 must carry the public
   address of whoever sent them. If it carries `127.0.0.1`, the platform is
   not writing the header. If the sixth is not HTTP 429, or a line carries a
   made-up value, the caller can write the header, and it must not be used.
5. The app settings of the Function App contain no secret, and the
   identity has only the roles of decision 10.
6. The relayer's balance on Sepolia covers the demo: one record takes about
   128,000 gas.

## Appendix: references

Read them before writing the template: the names of properties and commands
come from here, not from memory.

- The Flex Consumption plan, how to create and manage an app:
  `https://learn.microsoft.com/azure/azure-functions/flex-consumption-how-to`
- The Bicep quickstart for the plan, with managed identity for the storage:
  `https://learn.microsoft.com/azure/azure-functions/functions-create-first-function-bicep`
- The maximum instance count and its lowest value:
  `https://learn.microsoft.com/azure/azure-functions/event-driven-scaling`
- OpenTelemetry in Azure Functions:
  `https://learn.microsoft.com/azure/azure-functions/opentelemetry-howto`
- A problem at startup with .NET 10 on this plan, seen on apps moved from
  .NET 8: the platform kept them on an image without the .NET 10 runtime.
  Microsoft finished rolling out the fix in August 2026 and closed the
  issue. Until then the way out was to change any app setting; a
  self-contained publish is not needed:
  `https://github.com/Azure/azure-functions-dotnet-worker/issues/3351`
- Single-page apps built with Vite on Vercel:
  `https://vercel.com/docs/frameworks/frontend/vite`
- Turnstile: host names of a widget, and the keys for tests:
  `https://developers.cloudflare.com/turnstile/additional-configuration/hostname-management/`
  and `https://developers.cloudflare.com/turnstile/troubleshooting/testing/`
