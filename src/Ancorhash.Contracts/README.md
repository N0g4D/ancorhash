# Ancorhash contracts

## AncorhashRegistry

A public, append-only register of 32-byte digests. One record says: **this
address authorised the anchoring of this digest no later than this time.**
Nothing more, and nobody can change it afterwards.

### What a record proves, and what it does not

- It proves that `anchorer` had `digest` at the block time of the anchoring,
  because it sent the transaction or signed the message, and that the record
  has not changed since. That holds without trusting Ancorhash: the contract
  has no owner and no upgrade path.
- It does not prove who `anchorer` is in the real world. An organisation makes
  its address meaningful by publishing it, in its own documentation or in the
  receipts it hands out.
- It does not prove that the content was *created* at that time, or that it is
  correct. Only that it existed, in that exact form.
- Block time is set by the chain's validators or sequencer within protocol
  bounds. It is solid evidence of "no later than" and of ordering, not a
  qualified timestamp in the eIDAS sense.

### Design

1. **Records are bound to whoever authorised them.** Anyone can anchor. A
   direct call writes the record for `msg.sender`; a signed call writes it for
   the verified signer, whoever submits it and pays the gas. Attribution always
   comes from a signature, never from a field anyone can fill in.
2. **First write wins, per (digest, anchorer) pair.** Anchoring the same digest
   again, directly or by replaying a signature, is a no-op that returns the
   original time. A bot that retries after a timeout can neither fail nor move
   its own record. The same goes for a whole batch.
3. **Records are isolated per anchorer.** Whoever anchors your digest before
   you, front-running included, writes their own record and cannot touch yours.
4. **No owner, no pause, no upgrade path.** Nobody, including the deployer, can
   change or delete a record once it is written.

### Signed anchoring

An organisation does not need to hold gas tokens to anchor. Its key signs an
EIP-712 message, anyone submits it with `anchorBySig` or `anchorBatchBySig` and
pays the gas, and the record goes to the signer.

- **Who can sign.** An EOA, such as a secp256k1 key that never leaves an HSM
  (Azure Key Vault supports the curve), or an ERC-1271 account. With an account,
  the organisation can rotate its keys and keep the address its records live
  under.
- **What gets signed.** `hashAnchor(digest, anchorer, deadline)` and
  `hashAnchorBatch(digests, anchorer, deadline)` return the 32-byte EIP-712
  hash, ready for a signer that takes a digest, such as an HSM. The domain is
  `Ancorhash`, version `1`, bound to the chain and to the registry, and
  discoverable through `eip712Domain()` (ERC-5267). The types:

  ```
  Anchor(bytes32 digest,address anchorer,uint256 deadline)
  AnchorBatch(bytes32[] digests,address anchorer,uint256 deadline)
  ```

- **One signature per batch.** `AnchorBatch` covers the exact list of digests,
  in order: one HSM operation for every output of a run, and each output still
  gets its own record.
- **No nonces, on purpose.** A replayed signature is a no-op, the domain binds
  it to one chain and one registry, and the deadline bounds how late it can
  land. Signed anchorings can be submitted in any order and in parallel, and
  front-running a relayer only lands the same record a little earlier.
- **The deadline is inclusive.** A message is valid up to and including the
  block whose timestamp equals `deadline`.
- **The anchorer is part of the signed message.** A signature made for one
  ERC-1271 account cannot be replayed for another account behind the same key.

### What a digest can be

The registry treats every digest the same way: 32 bytes under an address.
Whoever anchors a digest decides what it stands for:

- **The SHA-256 of a file.** This is what PowerShell's `Get-FileHash` returns,
  as hex. Power Automate Desktop's *Hash from file* returns the same 32 bytes
  in Base64.
- **The root of a Merkle tree over every output of one bot run.** One anchoring
  per run instead of one per output. Verifying a single output then needs its
  Merkle proof, which travels in the receipt.
- **A salted commitment, for low-entropy outputs.** A short JSON or a status
  line can be confirmed by guessing its content and hashing the guess. Commit
  to `H(salt ‖ content)` instead, and keep the salt in the receipt.

The Ancorhash API records only roots: the root of the
[RFC 9162](https://www.rfc-editor.org/rfc/rfc9162) tree of the digests of a
run, and for a single output the root of a tree of one leaf,
`SHA-256(0x00 ‖ digest)`. It never records the SHA-256 of a file as it is,
because the registry cannot tell the two apart. A file of 65 bytes made of
`0x01` and two hashes has, as its SHA-256, the node hash of those two hashes.
Recorded as it is, that digest is also the root of a tree, and whoever wrote
the file can show a receipt with a sound proof for a document that the
anchorer never saw. In a tree the SHA-256 of a file is only ever a leaf,
behind the `0x00` prefix, and no file can stand in for a node.

That matters to anyone who anchors without the API. An address that records
both roots and plain digests of files it did not write is open to this
confusion:
[why every record is a root](../../docs/receipts.md#why-every-record-is-a-root)
has an example with its numbers.

### Verifying

`anchoredAt(digest, anchorer)` is a free read from any public RPC node, or from
the *Read contract* tab of a block explorer once the source is verified. It
needs the anchored value and the anchorer's address: one public address per
organisation.

For a record made through the Ancorhash API, the anchored value is a root, not
the SHA-256 of the file. For a single output it comes from the file alone, as
`SHA-256(0x00 ‖ SHA-256(file))`. For an output of a run it comes from the file
and the proof in its receipt. [Receipts](../../docs/receipts.md) describes the
format of a receipt and how to verify one, by hand or with
[`tools/verify_receipt.py`](../../tools/verify_receipt.py).

For a plain digest that an organisation anchors on its own, the content is
enough to recompute it, with no receipt per document. The verifier of this
repository does not read such records: it wants a proof.

Finding every anchorer of a digest without knowing any of them means scanning
`Anchored` events. Most public RPC nodes cap the block range of a log query, so
at scale that lookup belongs in an indexer, not in a static page.

### Gas

Measured on a local chain, full transaction cost:

| Operation | Gas |
|---|---|
| `anchor`, first time | 46,218 |
| `anchor`, retry (no-op) | 24,249 |
| `anchorBatch`, 10 new digests | 27,222 per digest |
| `anchorBatch`, 100 new digests | 25,241 per digest |
| `anchorBySig`, first time | 55,536 |
| `anchorBySig`, replay (no-op) | 33,567 |
| `anchorBatchBySig`, 10 new digests | 28,190 per digest |
| `anchorBatchBySig`, 100 new digests | 25,349 per digest |
| For reference: hash in the calldata of a plain transaction (previous approach) | ~21,500 |

#### On Sepolia, under Glamsterdam

Sepolia activated Glamsterdam on 6 October 2026. With EIP-8037, state creation
is charged on its own: 1,530 gas per byte of new state, and a new storage slot
counts as 64 bytes. Every newly anchored digest therefore pays 97,920 gas for
its slot, on top of execution. Measured on Sepolia on 23 November 2026:

| Operation | Gas used | Per digest |
|---|---|---|
| `anchor`, a new digest ([tx](https://sepolia.etherscan.io/tx/0x76b600699b67980a1d1b26dda6ebacae8605ca0963cce7afa7ad49bbf99e4296)) | 128,238 | 128,238 |
| `anchorBatch`, 10 new digests ([tx](https://sepolia.etherscan.io/tx/0x5a07fd5838082a0c087d9083953e32bdbc64140fcea742092a2e9cbe85414895)) | 1,146,412 | 114,641 |
| `anchor`, the root of a run of three outputs, sent by the API ([tx](https://sepolia.etherscan.io/tx/0x0b94859334386fe424d6ecda4035b0e6ae3ae3c6270de418d3582cf15cf28d27)) | 129,058 | one record for the whole run |

Under these rules a batch shares only the fixed cost of the transaction: the
slot is paid for every digest. This is why the Ancorhash API anchors the root
of a Merkle tree of the digests of a run: one slot, whatever the size of the
run. The last row is a run of three outputs, measured on 2 December 2026; a
run of a thousand costs the same. Glamsterdam is not on mainnet yet, and the
anvil figures above use the storage pricing that mainnet still has.

### Deploying

The script deploys through the deterministic CREATE2 deployer
(`0x4e59b44847b379578588920cA78FbF26c0B4956C`, present on most EVM chains).
The same commit, compiler settings and salt give the same address on every
chain. It is idempotent: if the registry is already at the predicted address,
it does nothing.

The bytecode uses Cancun opcodes (`MCOPY`, from OpenZeppelin's
`SignatureChecker`). Check that a chain has activated Cancun before deploying
there.

Remappings are pinned in `remappings.txt`, with auto-detection off. A leftover
library in `lib/` would otherwise enter the compiler input, change the bytecode
and move the address.

```bash
# once: the key goes into an encrypted keystore, never into a file or an env var
cast wallet import ancorhash-deployer --interactive

forge script script/DeployRegistry.s.sol \
  --rpc-url <rpc-url> --account ancorhash-deployer \
  --broadcast --skip-simulation
# add --verify and an explorer API key to publish the source
```

`--skip-simulation` lets the node estimate the gas. Without it, forge simulates
the deployment on its local EVM, which predates EIP-8037, and sends too little
gas: on Sepolia the deployment takes about 6.4 million gas, because deployed
code costs 1,530 gas per byte there.

If `--verify` fails or stays pending, verify by hand: print the compiler input
with `forge verify-contract <address> AncorhashRegistry --show-standard-json-input > standard-input.json`,
then upload it in the explorer's form as Solidity (Standard-Json-Input),
compiler `v0.8.28+commit.7893614a`, licence Apache-2.0.

### Deployments

| Network | Address | Deployed in |
|---|---|---|
| Ethereum Sepolia (chain id 11155111) | [`0x929673BD5629c84453aA1d2d733aA31836E62fCE`](https://sepolia.etherscan.io/address/0x929673BD5629c84453aA1d2d733aA31836E62fCE#code) | block 12187372 ([tx](https://sepolia.etherscan.io/tx/0xd94fbbddf3e5db636a8a99458a686d3c0f81291e029d1e2111142a21e54c57a2)) |

The source is verified on Etherscan (exact match).

The examples of this repository are recorded through the relayer
`0xA2642Fb7fd209B3d7b875A2B88e2b3BF8d32EA7B`. Its first records, of
26 November 2026, are plain digests of test files, made before the API
recorded only roots.

### Compiler version

The registry is compiled with solc 0.8.28, pinned because the CREATE2 address
depends on the exact bytecode, metadata included. Etherscan lists the known
bugs of 0.8.28 next to the verified source. None of them reaches this
contract: with the same settings, solc 0.8.39, released on 19 November 2026
with no known bugs at the time of writing, produces byte-for-byte the same
creation and runtime code. Only the CBOR metadata at the end of the bytecode
differs.

When new compiler bugs are published, repeat the check: in a scratch copy, set
the pragma to the newest version and build with `forge build --use <version>`,
since `foundry.toml` pins 0.8.28. Then compare `bytecode` and
`deployedBytecode` in the two artifacts without the trailing metadata, whose
length is in the last two bytes.

### Development

```bash
forge build
forge test                    # unit, fuzz and invariant tests
forge test --gas-report
FOUNDRY_PROFILE=ci forge test # more fuzz and invariant runs, as in CI
```

Slither reports two informational findings, both comparisons involving time:
`_anchor` compares a stored timestamp with zero, to check whether a record
exists, and `_verify` compares the block time with a signature's deadline,
which is what a deadline is for.
