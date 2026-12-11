# Ancorhash

Ancorhash proves what an automated process produced, and when. A bot, an RPA
flow or an agent computes the SHA-256 of each output; Ancorhash anchors the
root of a Merkle tree of those digests on a public EVM chain through
`AncorhashRegistry` and returns a receipt for each output, so that anyone who
holds an output and its receipt can check it later without trusting Ancorhash.

## Repository map

- `src/Ancorhash.Contracts/`: Foundry project with `AncorhashRegistry`. Read
  its README before touching anything that anchors: its invariants are the spec.
- `src/Ancorhash.Core/`: domain models, abstractions and services. No Azure or
  Nethereum dependencies.
- `src/Ancorhash.Infrastructure/`: Nethereum, Azure SDK and other external
  services.
- `src/Ancorhash.Api/`: Azure Functions (.NET 10, isolated worker), HTTP
  endpoints only.
- `src/Ancorhash.Web/`: React, TypeScript, Vite front end.
- `infra/`: `main.bicep`, what the API needs in Azure apart from the Key Vault
  and the relayer key, and the guide to deploy it. Never deploy it: the only
  commands to run against it are `az bicep build` and, with an `az login`
  that works, `az deployment group what-if`.
- `docs/tasks/`: planned work, one file per task. Implement a task only when
  asked to.
- `docs/receipts.md`: the format of a receipt, why every record is a root, and
  how to verify one by hand or with the script.
- `docs/examples/`: sample outputs with their receipts on Sepolia, a single
  output and a run of three, used by "Verify it yourself" in the README and by
  a test. Do not change them: one changed byte breaks the check.
- `tools/`: `verify_receipt.py`, a receipt verifier that needs only Python 3.9
  or later.

## Commands

- Build: `dotnet build Ancorhash.slnx`
- Test: `dotnet test Ancorhash.slnx`
- Format: `dotnet format Ancorhash.slnx`
- Contracts: `cd src/Ancorhash.Contracts && forge build && forge test`
  (`forge fmt --check` must pass too, as in CI)
- Web: `cd src/Ancorhash.Web && npm ci && npm run lint && npm test && npm run build`
- Infrastructure: `az bicep build --file infra/main.bicep --stdout > /dev/null`
  (no warnings, as in CI)

## Hard rules

1. Documents never reach the backend. It accepts only digests computed by the
   client (32 bytes, as 64 hex characters or Base64) and never computes or
   stores document content.
2. Clean Architecture: domain entities and interfaces in Core, Nethereum and
   Azure SDK calls in Infrastructure, Azure Functions in Api.
3. Configuration goes through `IOptions<T>`, validated at startup
   (`ValidateOnStart`).
4. No private keys in app settings or Key Vault secrets in the cloud: signing
   keys are non-exportable secp256k1 keys in Azure Key Vault. A raw private key
   is allowed only in local development, and only when every configured network
   is a test network: the API refuses to start otherwise.
5. Anchoring is idempotent end to end: an output, or a run, that is already
   anchored is a success that returns the original time, never an error.
6. The `ethrome-2026` branch is frozen. Never merge it, and bring code over
   from it only when asked to.
7. Secrets never reach the logs, not even in part: API keys, tokens, private
   keys, connection strings. To tell API keys apart, log the identifier taken
   from their hash.
8. Every record the API makes is the root of an RFC 9162 tree, single outputs
   included. Never anchor a client's digest as it is: see decision 4 of
   `docs/tasks/02-merkle-roots.md`.

## Conventions

- C# comments in Italian, as in the existing code. In the web app
  (`src/Ancorhash.Web`) comments are in English, as in
  `tools/verify_receipt.py`. Solidity NatSpec and public docs in English,
  because auditors and block explorers read them.
- Commit messages in English, Conventional Commits: `feat(contracts): …`,
  `fix: …`, `chore: …`.
- Contract changes come with tests (unit, fuzz, and invariant where it fits).
