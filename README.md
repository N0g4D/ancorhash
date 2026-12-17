<p>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/brand/ancorhash-sigla-white.svg">
    <img src="docs/brand/ancorhash-sigla.svg" alt="A#" height="40">
  </picture>
</p>

# Ancorhash

[![backend](https://github.com/N0g4D/ancorhash/actions/workflows/backend.yml/badge.svg?branch=main)](https://github.com/N0g4D/ancorhash/actions/workflows/backend.yml)
[![contracts](https://github.com/N0g4D/ancorhash/actions/workflows/contracts.yml/badge.svg?branch=main)](https://github.com/N0g4D/ancorhash/actions/workflows/contracts.yml)
[![license: Apache-2.0](https://img.shields.io/badge/license-Apache--2.0-blue)](LICENSE)

**Proof of what an automated process produced, and when.**

Try it at [ancorhash.io](https://ancorhash.io): record the fingerprint of a
file on a test network, and verify a receipt in your browser.

Bots, RPA flows and AI agents produce documents, reports and decisions that
someone may need to check months later. Ancorhash records a fingerprint of
each output on a public blockchain when the output is produced. Anyone who
holds the output can later prove that it existed at that time and has not
changed since, without trusting Ancorhash, the operator of the bot or its
logs.

> **Status: early.** The registry runs on Ethereum Sepolia at
> [`0x929673BD5629c84453aA1d2d733aA31836E62fCE`](https://sepolia.etherscan.io/address/0x929673BD5629c84453aA1d2d733aA31836E62fCE#code),
> with its source verified on Etherscan. The code has not been audited: do not
> rely on it on mainnet yet.

## Why

The audit trail of an automated process usually lives in logs kept by
whoever runs the process. When a regulator, an auditor or a counterparty
questions an output, those logs are the operator's word. A record on a public
chain is a time that nobody, Ancorhash included, can change or delete
afterwards. And the output itself never leaves the company: only its SHA-256
digest does.

## How it works

1. The bot computes the SHA-256 of each output where it runs: in a script,
   in the browser, or in a Power Automate Desktop flow with *Hash from file*.
2. It sends the digests, never the files, to the Ancorhash API, with its API
   key: one output, or every output of a run in one request.
3. Ancorhash builds a Merkle tree of the digests and records its root on
   `AncorhashRegistry`, a contract with no owner and no upgrade path. It
   returns a receipt for each output: the proof that leads from that output's
   digest to the root, the time of the record and the address it is recorded
   under.
4. To verify, anyone recomputes the SHA-256 of the output, follows the proof
   of its receipt to the root, and reads `anchoredAt(root, anchorer)` on the
   registry: in Etherscan's Read Contract, or with
   [`tools/verify_receipt.py`](tools/verify_receipt.py), which needs nothing
   but Python.

What goes on chain is always a root, never the digest of a file as it is. A
single output is a run of one: a tree with one leaf.
[Receipts](docs/receipts.md) says why, describes the format of a receipt and
shows how to verify one by hand.

A bot that produces many outputs in one run sends all their digests in one
request. Ancorhash then makes one record for the whole run, whatever its
size, and returns a receipt for each output, so each output is verified on
its own, from its file and its receipt, and the run itself stays off chain.

A record that is already there keeps its first time, so a bot can always
retry safely.

```mermaid
sequenceDiagram
    participant Bot as Bot or RPA flow
    participant API as Ancorhash API
    participant KV as Azure Key Vault
    participant Reg as AncorhashRegistry
    participant Ver as Anyone, later
    Bot->>Bot: SHA-256 of each output
    Bot->>API: the digests
    API->>API: Merkle tree of the digests
    API->>Reg: root already recorded?
    API->>KV: sign the transaction
    API->>Reg: record the root
    API-->>Bot: a receipt for each output: proof, root, time, anchorer
    Ver->>Ver: SHA-256 of the output, then its proof up to the root
    Ver->>Reg: anchoredAt(root, anchorer)
    Reg-->>Ver: the time of the record
```

The API pays the gas from its own relayer account, which signs with a
secp256k1 key in Azure Key Vault that never leaves the vault. The people who
run the bots need no wallet and no cryptocurrency.

A record proves that every output under its root existed, in that exact
form, no later than the time of its block, and that the address it is
recorded under authorised it. It does not prove that an output is correct, or
who is behind the address.
See [what a record proves, and what it does not](src/Ancorhash.Contracts/README.md#what-a-record-proves-and-what-it-does-not).

## Verify it yourself

This repository holds sample outputs of a bot, with the receipts the API
returned when they were recorded on Sepolia:
[`docs/examples/reconciliation.csv`](docs/examples/reconciliation.csv),
recorded on its own, and the three files of
[`docs/examples/run`](docs/examples/run), recorded together as one run, with
one transaction and one record for the three of them. To check one you need
Python 3.9 or later and nothing else:

```bash
python3 tools/verify_receipt.py docs/examples/reconciliation.receipt.json \
  --file docs/examples/reconciliation.csv \
  --rpc https://ethereum-sepolia-rpc.publicnode.com
```

```text
digest: matches the receipt
proof: leads to root 0xb68e06c05c4a93d6203eba707e3e0409694481bd3c7b8807b34fe8db81c255dc
registry: AncorhashRegistry on chain 11155111
chain: recorded at 2026-12-02T11:36:12+00:00 under 0xA2642Fb7fd209B3d7b875A2B88e2b3BF8d32EA7B
OK
```

An output of the run is checked in the same way, with its own receipt:

```bash
python3 tools/verify_receipt.py docs/examples/run/summary.receipt.json \
  --file docs/examples/run/summary.json \
  --rpc https://ethereum-sepolia-rpc.publicnode.com
```

```text
digest: matches the receipt
proof: leads to root 0x8daa911e4e145d7e020e1bdc2085c6752ca1dbb00ba4a959b920627b78445eb2
registry: AncorhashRegistry on chain 11155111
chain: recorded at 2026-12-02T11:36:48+00:00 under 0xA2642Fb7fd209B3d7b875A2B88e2b3BF8d32EA7B
OK
```

The script computes the SHA-256 of the file, follows the proof in the receipt
to the root, and reads the record of that root from the registry through the
RPC endpoint you choose: it never contacts Ancorhash. Change one byte of the
file and the check fails. The three receipts of the run lead to the same
root, and the registry holds nothing for the single files. The records are
under `0xA2642Fb7fd209B3d7b875A2B88e2b3BF8d32EA7B`, the relayer used for
these examples: with `--anchorer` and that address, the check also fails for
a record under any other address. [docs/receipts.md](docs/receipts.md)
explains each line of the output.

The page at [ancorhash.io/verify](https://ancorhash.io/verify) makes the same
checks in the browser, on a file and its receipt that never leave it. It
reads the chain through a public node, which you can replace with your own,
and never calls the Ancorhash API.

## Built for the Microsoft stack

Ancorhash is meant to run in the Azure tenant of the organisation that runs
the bots: the API on Azure Functions, the keys in Azure Key Vault, and Power
Automate as the first client.

## Roadmap

- [x] `AncorhashRegistry` on Ethereum Sepolia, with verified source
- [x] Idempotent anchoring through the registry
- [x] Relayer key in Azure Key Vault
- [x] API keys for integrations, and a demo endpoint limited to test networks
- [x] The demo online at [ancorhash.io](https://ancorhash.io)
- [x] Runs: many outputs in one record, with a receipt for each output
- [x] A page to verify a file and its receipt, at [ancorhash.io/verify](https://ancorhash.io/verify)
- [ ] A Power Automate Desktop subflow
- [ ] A Power Platform custom connector
- [ ] Mainnet

## Repository

| Path | What |
|---|---|
| `src/Ancorhash.Contracts` | `AncorhashRegistry` in Solidity, with Foundry tests and deployment |
| `src/Ancorhash.Core`, `Infrastructure`, `Api` | The API: .NET 10, Azure Functions (isolated worker), Nethereum |
| `src/Ancorhash.Web` | The demo web app: React, TypeScript, Vite |
| `tests/Ancorhash.Tests` | Unit tests, and integration tests against anvil |
| `infra` | The Bicep template of the API on Azure, and the guide to deploy it |
| `tools/verify_receipt.py` | A receipt verifier that needs only Python |
| `docs/receipts.md` | The format of a receipt, and how to verify one |
| `docs/examples` | Sample outputs and their receipts, to try the verifier: a single output and a run of three |
| `docs/tasks` | Planned work, one file per task |

## Author

Built by [Alessio Malerba](https://alessiomalerba.it), Power Platform solution
architect and Solidity developer. I am looking for a first pilot: if you run
bots or agents whose outputs someone else has to trust, write to me on
[LinkedIn](https://www.linkedin.com/in/alessiomalerba-tech/).

## License

Apache License 2.0: see [LICENSE](LICENSE).

## Local development setup

### Prerequisites
- Node.js, in the version that `engines` gives in [`src/Ancorhash.Web/package.json`](src/Ancorhash.Web/package.json)
- .NET 10 SDK
- Azure Functions Core Tools (`func`)

### 1. Backend setup
Navigate to the API project and restore dependencies:
~~~bash
cd src/Ancorhash.Api
dotnet restore
~~~
Create a `local.settings.json` file with standard RPC URLs, the address of `AncorhashRegistry`, the relayer key and the hash of at least one API key (see [API keys](#api-keys): the API refuses to start without one). The registry has the same address on every chain: `script/DeployRegistry.s.sol` prints it (see `src/Ancorhash.Contracts/README.md`), and the API refuses to start without a checksummed address. The relayer signs with a secp256k1 key in Azure Key Vault (see [Relayer key in Azure Key Vault](#relayer-key-in-azure-key-vault)): locally, `DefaultAzureCredential` uses your `az login`, and your account needs the same role on the key as the Function App:
~~~json
{
  "IsEncrypted": false,
  "Values": {
    "FUNCTIONS_WORKER_RUNTIME": "dotnet-isolated",
    "Logging__LogLevel__Default": "Information",
    "Blockchain__Relayer__KeyVaultUri": "https://YOUR-VAULT.vault.azure.net/",
    "Blockchain__Relayer__KeyName": "ancorhash-relayer",
    "Turnstile__SecretKey": "1x0000000000000000000000000000000AA",
    "Api__KeyHashes": "SHA-256_OF_YOUR_API_KEY",
    "Blockchain__RegistryAddress": "0xYOUR_REGISTRY_ADDRESS",
    "Blockchain__Networks__11155111__RpcUrl": "https://sepolia.infura.io/v3/...",
    "Blockchain__Networks__11155111__Name": "Ethereum Sepolia",
    "Blockchain__Networks__11155111__NativeCoinId": "ethereum",
    "Blockchain__Networks__11155111__IsTestnet": "true",
    "Blockchain__Networks__11155111__ExplorerUrl": "https://sepolia.etherscan.io"
  },
  "Host": {
    "CORS": "http://localhost:5173",
    "CORSCredentials": false
  }
}
~~~
For local development on test networks, such as anvil or Sepolia with a throwaway key, `Evm__RelayerPrivateKey` can take the place of the two `Blockchain__Relayer__*` settings. The API refuses to start with it in Azure, next to the Key Vault settings, or while any network has `IsTestnet` false. It tells local from Azure by the `Development` environment, which Core Tools sets in `AZURE_FUNCTIONS_ENVIRONMENT` and `local.settings.json` cannot change; in Azure the environment is `Production` unless that setting says otherwise, so never set it to `Development` there.

Run the backend:
~~~bash
dotnet run
~~~
The worker writes its logs to the console. With `APPLICATIONINSIGHTS_CONNECTION_STRING` among the settings it exports them to Azure Monitor instead, and they no longer appear in the console.

### 2. Frontend setup
In a new terminal, navigate to the Web project:
~~~bash
cd src/Ancorhash.Web
npm install
~~~
Create a `.env` file for the Turnstile public test key:
~~~env
VITE_TURNSTILE_SITEKEY="1x00000000000000000000AA"
~~~
The web app uses the public demo endpoints, which need no API key and offer only test networks: it loads the networks from `/api/v1/demo/chains` and anchors through `/api/v1/demo/notarize`. Start the Vite development server:
~~~bash
npm run dev
~~~
Open `http://localhost:5173` in your browser.

### 3. Tests
~~~bash
dotnet test Ancorhash.slnx
~~~
The integration tests start `anvil` on a free port and deploy the registry with `forge script`. The relayer signs either with a raw key or through `ExternalAccount`, the account used with Key Vault, with a local key in place of the vault. They are marked `Category=Integration` and skipped when `anvil` or `forge` is not on the `PATH`; `dotnet test --filter "Category!=Integration"` leaves them out explicitly.

---

## Relayer key in Azure Key Vault

The relayer pays the gas and is the anchorer of every record. In the cloud it holds no private key: it signs with a non-exportable secp256k1 key in Azure Key Vault, and the private key never leaves the vault.

On a new subscription, register the Key Vault resource provider first: `az provider register --namespace Microsoft.KeyVault`. Some regions, such as West Europe, may not accept new resources from new subscriptions: pick another one, and keep the vault and the Function App in the same region.

1. Create the key:
   ~~~bash
   az keyvault key create --vault-name <vault> --name ancorhash-relayer \
     --kty EC-HSM --curve P-256K --ops sign verify
   ~~~
   `P-256K` is Azure's name for secp256k1, and the relayer signs with the matching algorithm, `ES256K`. `EC-HSM` keys are protected by an HSM and need the Premium tier; on the Standard tier use `--kty EC`.

2. Give the Function App's managed identity the **Key Vault Crypto User** role on the key, which lets it read the public key and sign. The vault must use the Azure RBAC permission model:
   ~~~bash
   az role assignment create --role "Key Vault Crypto User" \
     --assignee-object-id "$(az functionapp identity show --name <function-app> --resource-group <rg> --query principalId -o tsv)" \
     --assignee-principal-type ServicePrincipal \
     --scope "$(az keyvault show --name <vault> --query id -o tsv)/keys/ancorhash-relayer"
   ~~~
   With a user-assigned identity, also set `AZURE_CLIENT_ID` to its client ID, so that `DefaultAzureCredential` picks it.

3. In the Function App settings, set `Blockchain__Relayer__KeyVaultUri` to `https://<vault>.vault.azure.net/` and `Blockchain__Relayer__KeyName` to `ancorhash-relayer`. Leave out `Evm__RelayerPrivateKey`, both as an app setting and as an `Evm--RelayerPrivateKey` secret in the vault that `KeyVault__Uri` loads: the API refuses to start with a raw key in Azure.

4. Fund the relayer's address on each network. The API logs it the first time it uses a network; to read it from the key beforehand (needs `python3` and Foundry's `cast`):
   ~~~bash
   PUBKEY=$(az keyvault key show --vault-name <vault> --name ancorhash-relayer --query key -o json \
     | python3 -c 'import base64, json, sys; k = json.load(sys.stdin); d = lambda v: base64.urlsafe_b64decode(v + "=" * (-len(v) % 4)); print("0x" + (d(k["x"]) + d(k["y"])).hex())')
   cast to-check-sum-address "0x$(cast keccak "$PUBKEY" | cut -c 27-)"
   ~~~

Do not create new versions of the key. The relayer always signs with the current version, and each version is a different key pair, so a different relayer address: receipts already issued stay verifiable under the old address, but an output sent again would be recorded again under the new one, with a new time.

---

## Notarization API

There are two ways in: the API for integrations, which needs an API key, and the public demo that the web app uses.

| Endpoint | For | Authentication | Networks | Body |
|---|---|---|---|---|
| `POST /api/v1/notarize` | Bots, RPA flows, agents: one output | `X-Api-Key` header | Every configured network | JSON, up to 1 MB |
| `POST /api/v1/notarize/batch` | The same, for a run: 1 to 1,000 outputs in one record | `X-Api-Key` header | Every configured network | JSON, up to 1 MB |
| `GET /api/v1/chains` | The same: the networks to anchor on, with the estimated cost of a record | `X-Api-Key` header | Every configured network | None |
| `POST /api/v1/demo/notarize` | The demo web app, one output at a time | Cloudflare Turnstile token | Test networks only (`IsTestnet` true) | JSON, up to 16 KB |
| `GET /api/v1/demo/chains` | The demo web app: the networks it can anchor on | None | Test networks only (`IsTestnet` true) | None |

These are all the endpoints, and none of them takes a file: the API accepts digests only.

The `notarize` endpoints take digests computed by the client: 32 bytes, as 64 hex characters (with or without `0x`, any case) or as Base64, which is what Power Automate Desktop's *Hash from file* returns. The zero digest is rejected. None of them records a digest as it is: every record is the root of a Merkle tree of the digests of the request ([RFC 9162](https://www.rfc-editor.org/rfc/rfc9162), section 2.1, with SHA-256), and every output gets a receipt with the proof that leads from its digest to that root.

- `POST /api/v1/notarize`: `document_id`, `document_hash`, `chain_id`. It anchors a run of one: the root is `SHA-256(0x00 || digest)`.
- `POST /api/v1/notarize/batch`: `items` (1 to 1,000 of `{document_id, document_hash}`) and `chain_id`. It anchors the whole run with one record, and returns one receipt per item, in the same order.
- `POST /api/v1/demo/notarize`: `document_id`, `document_hash`, `chain_id` and `turnstile_token`. Like `/notarize`, it anchors a run of one.

A `document_id` is the caller's own name for an output, of 256 characters at most. It comes back in the receipt as it is, and the API does nothing else with it.

~~~bash
curl -X POST http://localhost:7071/api/v1/notarize \
  -H "Content-Type: application/json" \
  -H "X-Api-Key: $API_KEY" \
  -d '{"document_id": "invoice-42.pdf", "document_hash": "0x10fd2bb778aa0c869b203add42a3bec07e74e428153388b80db340a9df4744d1", "chain_id": 11155111}'
~~~

The response of `/notarize`, and of `/demo/notarize`, is the receipt of that output, with `status` and `already_anchored`:

~~~json
{
  "status": "success",
  "version": 1,
  "document_id": "invoice-42.pdf",
  "digest": "0x10fd2bb778aa0c869b203add42a3bec07e74e428153388b80db340a9df4744d1",
  "proof": {
    "algorithm": "rfc9162-sha256",
    "leaf_index": 0,
    "tree_size": 1,
    "audit_path": []
  },
  "root": "0x63f1b9def4bc8a8ce93aea7690061ec96ce36a7617d1634e1a3b0b57e7a0a94d",
  "chain_id": 11155111,
  "registry": "0x929673BD5629c84453aA1d2d733aA31836E62fCE",
  "anchorer": "0x…",
  "anchored_at": "2026-12-01T10:15:30Z",
  "anchored_at_unix": 1796120130,
  "tx_hash": "0x…",
  "already_anchored": false,
  "explorer_url": "https://sepolia.etherscan.io/tx/0x…"
}
~~~

The registry holds the `root`, and nothing for the `digest` itself. A tree of one leaf has an empty audit path, so the proof is one hash: `root` is `SHA-256(0x00 || digest)`. A single output can therefore also be checked from the file alone, without its receipt: compute `SHA-256(0x00 || SHA-256(file))` and read `anchoredAt` for it.

Anchoring is idempotent. An output the relayer has already anchored returns HTTP 200 with the original `anchored_at`, `tx_hash: null` and `already_anchored: true`, and costs no transaction, so retrying a request is always safe. When the transaction is sent but its receipt does not arrive within `Blockchain:ReceiptTimeoutSeconds` (90 by default), the response is HTTP 202 with `status: "pending"`, the `tx_hash` and `anchored_at: null`. Sending the same request again once that transaction is mined returns the time. A retry while it is still pending returns HTTP 202 with the same `tx_hash` and sends nothing: each instance remembers its pending transactions for 10 minutes, so a transaction dropped from the mempool does not block the output for longer. With several instances, a retry can at worst send one more transaction, which anchors nothing new. An invalid digest is HTTP 400.

`POST /api/v1/notarize/batch` anchors a run of outputs. The leaves of the tree are the distinct digests of the request in ascending byte order, so the root depends only on the set of outputs, not on their order or on duplicates. The registry gets the root and nothing for the single digests: a run costs one transaction and one storage slot, whatever its size. The response has the root, the outcome of its anchoring, and one receipt per item:

~~~json
{
  "status": "success",
  "root": "0x03d7a8299a76ebf542ef82bf0dcdb249a83bca93ecd1a7ae1a0bd509dc591b8d",
  "tree_size": 3,
  "chain_id": 11155111,
  "registry": "0x929673BD5629c84453aA1d2d733aA31836E62fCE",
  "anchorer": "0x…",
  "anchored_at": "2026-12-01T10:15:30Z",
  "anchored_at_unix": 1796120130,
  "tx_hash": "0x…",
  "already_anchored": false,
  "explorer_url": "https://sepolia.etherscan.io/tx/0x…",
  "receipts": [
    {
      "version": 1,
      "document_id": "invoice-002.pdf",
      "digest": "0x4c657c5f883141bb460987e482a0f0a61cd10d57028c8a787c9ba03ac74e6873",
      "proof": {
        "algorithm": "rfc9162-sha256",
        "leaf_index": 0,
        "tree_size": 3,
        "audit_path": [
          "0xfdca6dcac6382576252d359ac846455d1775e9fde26dd363e5205c8326fa3d98",
          "0x1b3ba5d1b4325a9b3816fceedc638340d0b237b59d343ea4c03f67ee93dd9162"
        ]
      },
      "root": "0x03d7a8299a76ebf542ef82bf0dcdb249a83bca93ecd1a7ae1a0bd509dc591b8d",
      "chain_id": 11155111,
      "registry": "0x929673BD5629c84453aA1d2d733aA31836E62fCE",
      "anchorer": "0x…",
      "anchored_at": "2026-12-01T10:15:30Z",
      "anchored_at_unix": 1796120130,
      "tx_hash": "0x…",
      "explorer_url": "https://sepolia.etherscan.io/tx/0x…"
    }
  ]
}
~~~

Each receipt repeats what it needs, so that it can be saved alone next to its output: the `proof` leads from the `digest` to the `root`, with plain SHA-256, and the `root` is what the registry holds. Items with the same digest share a leaf, and each receipt keeps its own `document_id`. A digest sent to `/notarize`, to the demo, or alone to `/notarize/batch` is the same record: whichever comes second finds it already anchored. [docs/receipts.md](docs/receipts.md) has the format, why every record is a root, a worked example, and what a receipt reveals about the other outputs of its run.

A run is idempotent like a single output. The same set of digests sent again, in any order, returns HTTP 200 with `already_anchored: true`, the same root and the same receipts, now with `tx_hash: null`, and sends nothing. In an HTTP 202 the proofs are already final and only `anchored_at` is missing: send the same request again later, and store the receipts of the 200 response. An invalid digest, an empty `items` or more than 1,000 items are HTTP 400.

An error that the API answers with has this shape, with `detail` in English:

~~~json
{"status":"error","detail":"document_id must be at most 256 characters."}
~~~

| Status | When |
|---|---|
| 400 | The request is not valid: the body is not the JSON the endpoint expects, a digest is not valid, a `document_id` is missing or longer than 256 characters, `items` is empty or has more than 1,000 items, or `chain_id` is missing or is not a configured network. On the demo, also a network that is not a test network |
| 401 | The API key is missing or unknown |
| 403 | On the demo, the Turnstile check failed |
| 413 | The body is over the limit of the endpoint: 1 MB, or 16 KB on the demo |
| 429 | A key is over its rate limit. On the demo, an address is over its limit, or the demo is over its ceiling for the day. The `Retry-After` header has the seconds to wait |
| 500 | The transaction failed, or something else went wrong inside. `detail` is one of two fixed sentences and says nothing about the cause, which is in the logs |
| 502 | The node of the network could not be reached |

The limit on the body holds while the body is read, so also for a request with no `Content-Length`. A run of 1,000 items with identifiers of 256 ASCII characters is under 400 KB; a character outside ASCII takes more bytes, up to six when the client escapes it as `\uXXXX`. After a 500 or a 502, sending the same request again is safe, because anchoring is idempotent.

`GET /api/v1/chains` lists the networks that `chain_id` can take, in order of name, each with the estimated cost of one record in USD. The estimate is 0 on a test network, where `is_free` is true; on any other network a 0 means that the estimate was not available. `GET /api/v1/demo/chains` answers in the same shape with the test networks only, read from the configuration:

~~~json
{
  "status": "success",
  "chains": [
    { "chain_id": 11155111, "name": "Ethereum Sepolia", "estimated_cost_usd": 0, "is_free": true }
  ]
}
~~~

Anyone can verify a receipt without trusting Ancorhash: the proof leads from the `digest` of the output to the `root`, and `anchoredAt(root, anchorer)` on the registry returns `anchored_at_unix`. [`tools/verify_receipt.py`](tools/verify_receipt.py) checks it, and accepts only the registry it knows for the receipt's chain; with `--anchorer` it also fails unless the record is under the address you expect. [docs/receipts.md](docs/receipts.md) says what a verifier has to trust, and how to do the same by hand.

---

## API keys

An integration sends its key in the `X-Api-Key` header. The API never stores a key: its configuration has only the SHA-256 of each one, in `Api:KeyHashes`, and it compares the SHA-256 of the key it receives with those hashes in constant time.

1. Generate a key and its hash. With `openssl` (macOS, Linux, WSL):
   ~~~bash
   API_KEY="ahk_$(openssl rand -hex 32)"
   echo "key:  $API_KEY"
   echo "hash: $(printf '%s' "$API_KEY" | openssl dgst -sha256 -r | cut -d' ' -f1)"
   ~~~
   Or with PowerShell 7.2 or later:
   ~~~powershell
   $apiKey = "ahk_" + [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32)).ToLower()
   $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($apiKey))).ToLower()
   "key:  $apiKey"; "hash: $hash"
   ~~~
   The key is 32 random bytes in hex. The `ahk_` prefix is not required, but it tells a key apart from a hash at a glance. The hash is the SHA-256 of the key exactly as the client sends it, as UTF-8 and with nothing after it: `printf '%s'`, not `echo`, which adds a newline. Hand the key to whoever runs the integration, through a password manager or their own Key Vault, and keep only the hash.

2. Put the hash where the API reads it:
   - Locally, in `local.settings.json`: `"Api__KeyHashes": "<hash>"`.
   - In Azure, as the secret `Api--KeyHashes` in the vault whose URL is in the app setting `KeyVault__Uri` (`https://<vault>.vault.azure.net/`). The API loads the secrets of that vault as configuration, and `Api--KeyHashes` becomes `Api:KeyHashes`:
     ~~~bash
     az keyvault secret set --vault-name <vault> --name Api--KeyHashes --value "<hash>"
     ~~~
     The Function App's managed identity needs the **Key Vault Secrets User** role on the vault, to list and read its secrets:
     ~~~bash
     az role assignment create --role "Key Vault Secrets User" \
       --assignee-object-id "$(az functionapp identity show --name <function-app> --resource-group <rg> --query principalId -o tsv)" \
       --assignee-principal-type ServicePrincipal \
       --scope "$(az keyvault show --name <vault> --query id -o tsv)"
     ~~~
     The API reads the secrets at startup: restart the Function App after changing one.

Several keys go in the same value, separated by commas: `"<hash-1>,<hash-2>"`. That is also how to rotate a key: add the hash of the new one, move the client to the new key, then remove the old hash. The API refuses to start without at least one hash, or with an entry that is not 64 hex characters; the error names the entry by its position, never by its value.

Each key may send 60 requests per minute, counted together on all the endpoints that take a key; `Api__RequestsPerMinutePerKey` changes the limit. The logs never contain a key, not even in part: they name a key by the first 8 characters of its hash, the same characters that start its entry in `Api:KeyHashes`.

---

## Security & protections

Since Ancorhash pays the transaction fees, every endpoint that anchors can spend the relayer's funds. The two ways in are protected differently.

The API for integrations, `/api/v1/notarize`, `/api/v1/notarize/batch` and `/api/v1/chains`:
1. **API keys:** Every request needs a valid `X-Api-Key` (HTTP 401), checked before the body is read. The API stores only the SHA-256 of each key, compares hashes in constant time, and never logs a key, not even in part: only an identifier taken from its hash. See [API keys](#api-keys).
2. **Rate limiting per key:** 60 requests per minute per key by default, counted together on the three endpoints (HTTP 429 with `Retry-After`). Requests without a valid key do not count against any key. The counters live in memory, so the limit applies per instance: acceptable on a test network, to revisit before mainnet.
3. **A limit on the body:** 1 MB (HTTP 413), checked after the key. A request that declares its length is refused before a byte of it is read; without `Content-Length` the reading stops at the limit.

`/api/v1/chains` anchors nothing, but its estimates call the nodes and a price oracle, so it takes the same key and the same limit.

The public demo has no API key, because a key in the web app's bundle would be public. Anchoring through it, `/api/v1/demo/notarize`, is protected by five checks, in the order a request meets them:
1. **IP Rate Limiting:** 5 requests per minute per IP, enforced in a middleware before the function runs (HTTP 429 with `Retry-After`), so before any call to Cloudflare or to a node. An IPv6 address counts as its /64 prefix, which is what a single connection is usually assigned.
2. **A limit on the body:** 16 KB (HTTP 413), also without `Content-Length`. A request of the demo is a digest, a chain id, an identifier and a Turnstile token of 2,048 characters at most.
3. **Cloudflare Turnstile:** Blocks headless browsers and automated scripts via cryptographic challenges (HTTP 403). The token is verified before the digest and the network are, and before any call to a node.
4. **A ceiling for the whole day:** `Demo__MaxRequestsPerDay` requests in 24 hours: 500 by default, from 1 to 100,000, and the API refuses to start with anything else. Every request that passes Turnstile counts, from any address and whatever its outcome, and the 24 hours start with the first of them. Over the ceiling the answer is HTTP 429 with `Retry-After`. The limit per IP stops one address: the ceiling protects the relayer's funds from many addresses at once. The counter is in memory like the others, so it starts again from zero when the instance is recycled.
5. **Test networks only:** One output per request, and only on networks with `IsTestnet` true, where gas has no value (HTTP 400 otherwise).

The client's address is the address of the connection, unless the deployment says otherwise. By default the API trusts no header, because a caller can write any of them, and a new made-up address on every request would get around the limit per IP. `Demo__ClientAddressHeader` names the one header in which the platform in front of the API writes the caller's address, and which a caller cannot write. It is empty by default, and the API refuses to start with a value that is not the name of a header. When it is set, the client's address is the value of that header, but only if the request has the header once, with one value, and that value is an IP address, with or without a port. An address with a zone, such as `fe80::1%eth0`, does not count. In every other case, a header that is missing, repeated, a list or not an address, it is the address of the connection and never another value, and the limit per IP logs a warning with the name of the header, at each of those requests: if the platform stopped writing it, the limit would count every caller together. The name is matched without regard to case, and it is that name alone: with `CLIENT-IP`, a header `CLIENT_IP` is not read.

On Azure Functions Flex Consumption the setting is `CLIENT-IP`, and [`infra/main.bicep`](infra/main.bicep) sets it. On that plan a local component of the platform passes the requests on, so the address of the connection is `127.0.0.1` for every caller. The platform writes the caller's address and port in `CLIENT-IP`, in place of whatever the caller sent under that name. `X-Forwarded-For` is of no use there: the Functions host rewrites it with the address of whoever connected to the host, and the worker consumes it before the code of the API runs. `X-Client-IP`, `X-Real-IP`, `X-Azure-ClientIP`, `True-Client-IP` and `CLIENT_IP`, with an underscore, reach the API as the caller wrote them. All this was checked on 11 December 2026. Locally, with Azure Functions Core Tools, leave the setting empty: the address of the connection is the caller's, and nothing writes `CLIENT-IP` there, so a caller could.

The rate limit counts on this address, and Turnstile and the logs get it in full. Nothing must sit in front of the API: behind a proxy, `CLIENT-IP` would be the address of the proxy. The setting would then have to name the header that the proxy writes, and the API would have to be reachable only through the proxy. After every deployment, check it: the address in the log line of a 429 must be your own public address, even when the request carries a made-up `CLIENT-IP` and a made-up `X-Forwarded-For`. [Check 4 of the guide](infra/README.md#7-the-checks) has the commands.

`/api/v1/demo/chains` is open to anyone, with no Turnstile and no rate limit: it reads the configuration, calls neither the relayer nor a node, and returns only the ids and names of the test networks.

On both, an error tells the caller nothing about the inside. A failed transaction is HTTP 500 with a fixed message, and so is any other exception in an endpoint that anchors, such as a Key Vault that refuses a signature; a node that cannot be reached is HTTP 502. The exception goes to the logs, through OpenTelemetry: to Azure Monitor when `APPLICATIONINSIGHTS_CONNECTION_STRING` is set, to the console otherwise. Every log record of the worker is exported, whether its trace is sampled or not: the sampling of the exporter applies to traces only. A failure of the price oracle only leaves the estimate of `/api/v1/chains` at 0.

---

## Historical note

Ancorhash started as a Python and FastAPI proof of concept, preserved under the [`python-poc`](https://github.com/N0g4D/ancorhash/tree/python-poc) tag.
