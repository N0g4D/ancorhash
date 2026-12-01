# Receipts

A receipt is what the API returns for each output it anchors. Saved next to
its output, it is all anyone needs to check later that the output existed at
the time of the record and has not changed since: the output, its receipt,
SHA-256 and one read from a public chain. Nothing in the check contacts
Ancorhash.

There are two kinds of receipt, in the same format:

- `POST /api/v1/notarize` anchors the digest of one output. Its receipt has
  no `proof`: the registry holds the digest itself.
- `POST /api/v1/notarize/batch` anchors a run of outputs with one record, the
  root of a Merkle tree of their digests. Each output gets a receipt with a
  `proof` that leads from its digest to that root. The registry holds the
  root, and nothing for the single digests.

## Format, version 1

The receipt of one output of a run:

```json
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
```

The receipt of a single output, from `/notarize`, has no `proof` and no
`root`. It is the whole response, so it also carries `status` and
`already_anchored`, which describe the request and not the record:

```json
{
  "status": "success",
  "version": 1,
  "document_id": "invoice-42.pdf",
  "digest": "0x10fd2bb778aa0c869b203add42a3bec07e74e428153388b80db340a9df4744d1",
  "chain_id": 11155111,
  "registry": "0x929673BD5629c84453aA1d2d733aA31836E62fCE",
  "anchorer": "0x…",
  "anchored_at": "2026-11-22T10:15:30Z",
  "anchored_at_unix": 1795342530,
  "tx_hash": "0x…",
  "already_anchored": false,
  "explorer_url": "https://sepolia.etherscan.io/tx/0x…"
}
```

| Field | Meaning |
|---|---|
| `version` | Version of this format: `1`. A receipt issued before the field existed, such as the one in `docs/examples`, has the same format without it. |
| `document_id` | The name the client gave the output in the request. It is a label: it is not part of what is anchored, and it proves nothing. |
| `digest` | The SHA-256 of the output: 32 bytes, as lowercase hex with `0x`. |
| `proof` | Only in the receipts of a run: the inclusion proof of `digest` in the Merkle tree of the run. |
| `proof.algorithm` | `rfc9162-sha256`: the Merkle tree of [RFC 9162](https://www.rfc-editor.org/rfc/rfc9162), section 2.1, with SHA-256. |
| `proof.leaf_index` | The position of `digest` among the leaves of the tree, from 0. |
| `proof.tree_size` | The number of leaves of the tree: the distinct digests of the run. |
| `proof.audit_path` | The hashes that lead from the leaf to the root, in that order, each 32 bytes as lowercase hex with `0x`. Empty when the tree has one leaf. |
| `root` | Only with `proof`: the root of the tree. This is the value anchored on the registry. |
| `chain_id` | The EIP-155 chain ID of the network. |
| `registry` | The address of `AncorhashRegistry` on that network. |
| `anchorer` | The address the record is under. |
| `anchored_at` | The time of the record, which is the time of its block, as ISO 8601 in UTC. `null` while the transaction is pending. |
| `anchored_at_unix` | The same time in Unix seconds, as `anchoredAt` returns it. `null` while the transaction is pending. |
| `tx_hash` | The transaction that made the record. `null` when the record was already there: a request sent again does not make another one. |
| `explorer_url` | A link to that transaction on a block explorer, when the network has one and there is a transaction. |

A record is found from the anchored value and the anchorer, never from the
transaction: `tx_hash` and `explorer_url` are there for convenience.

### The tree of a run

- The leaves are the distinct digests of the request, sorted in ascending
  byte order. The root therefore depends only on the set of outputs: the same
  run sent again, in another order or with duplicates, gives the same root
  and the same proofs, and no new transaction. The position of an output in
  the request means nothing. A client that needs the order hashes it into its
  outputs.
- The hash of a leaf is `SHA-256(0x00 || digest)`, and the hash of a node is
  `SHA-256(0x01 || left || right)`. The two prefixes keep a node from passing
  as a leaf.
- With n > 1 leaves, k is the largest power of two smaller than n, and the
  root is the node of the tree of the first k leaves and the tree of the
  rest.
- A run of one output is a tree of one leaf: its root is
  `SHA-256(0x00 || digest)`, not the digest, and its audit path is empty.
- Items with the same digest share a leaf. Each one gets its own receipt,
  with its own `document_id` and the same proof.

A response with HTTP 202 means that the transaction was sent and its receipt
did not arrive in time. The proofs in it are already final, and only
`anchored_at` is missing: send the same request again later, and keep the
receipts of the 200 response.

## Verify a receipt by hand

1. **The file.** Compute the SHA-256 of the output: `shasum -a 256 FILE` on
   macOS, `sha256sum FILE` on Linux, `Get-FileHash FILE` in PowerShell. It
   must be the `digest` of the receipt.

2. **The proof.** Skip this step for a receipt without `proof`: there the
   anchored value is the digest. Otherwise recompute the root with the
   algorithm of RFC 9162, section 2.1.3.2. Every value is 32 raw bytes, not
   its hex text.
   1. `leaf_index` must be smaller than `tree_size`. Set `fn` to
      `leaf_index`, `sn` to `tree_size - 1` and `r` to
      `SHA-256(0x00 || digest)`.
   2. For each element `p` of `audit_path`, in order:
      - if `sn` is 0, the proof is not valid: the path is too long;
      - if `fn` is odd, or `fn` equals `sn`, set `r` to
        `SHA-256(0x01 || p || r)`; then, as long as `fn` is even and not 0,
        halve both `fn` and `sn`, rounding down;
      - otherwise set `r` to `SHA-256(0x01 || r || p)`;
      - in both cases, halve both `fn` and `sn` once more, rounding down.
   3. At the end `sn` must be 0, or the path is too short, and `r` must be
      the `root` of the receipt.

3. **The record.** Open the `registry` of the receipt in the block explorer
   of its chain, and in *Read Contract* call `anchoredAt` with the `root` as
   `digest`, or with the `digest` itself for a receipt without `proof`, and
   with the `anchorer`. The result must be `anchored_at_unix`. Zero means
   that there is no such record.

A receipt names its own registry and its own anchorer, and anyone can write
a receipt. Check both against what you already know: the registry against the
[deployments](../src/Ancorhash.Contracts/README.md#deployments) of
`AncorhashRegistry`, and the anchorer against the address that the
organisation behind the output publishes as its own.

A proof shows that `digest` is one of the leaves under `root`. It says
nothing about the other outputs of the run, and it does not count them: the
verification reads `tree_size` only to know on which side each element of the
path goes, so a tree of 5 to 8 leaves gives its first leaf the same path.

## Verify a receipt with the script

[`tools/verify_receipt.py`](../tools/verify_receipt.py) does the three steps.
It needs Python 3.9 or later and nothing else: no Ethereum library, no
access to Ancorhash.

```bash
python3 tools/verify_receipt.py RECEIPT.json --file OUTPUT --rpc RPC_URL
```

For the receipt of an output of a run that is on chain, it prints one line
per step:

```text
digest: matches the receipt
proof: leads to root 0x…
chain: recorded at 2026-12-01T10:15:30+00:00 under 0x…
OK
```

- `--file` is the output. `--digest`, with its SHA-256 as 64 hex characters,
  takes its place when the file is not at hand.
- `--rpc` is a JSON-RPC endpoint of the receipt's chain, any one you trust.
  The script checks that the endpoint serves the chain of the receipt, then
  reads `anchoredAt` on the registry. Without `--rpc` it checks the file and
  the proof only, and says so.
- The line `proof:` is missing for a receipt without `proof`.
- The exit code is 0 when everything matches. Otherwise it is 1, with the
  reason on standard error.

[Verify it yourself](../README.md#verify-it-yourself), in the README, runs it
on a sample output whose digest is recorded on Sepolia.

## A worked example

A run of three outputs. Each output is the UTF-8 string below, with no
newline at the end:

| Output | Content | Digest |
|---|---|---|
| `invoice-001.pdf` | `invoice-001.pdf contents` | `0x550c155c0bf2de10ae14412b0085913e4cc7adb020fbd09ae893844954cc62ed` |
| `invoice-002.pdf` | `invoice-002.pdf contents` | `0x4c657c5f883141bb460987e482a0f0a61cd10d57028c8a787c9ba03ac74e6873` |
| `invoice-003.pdf` | `invoice-003.pdf contents` | `0x64f18b8c4a73377acf0b32d7545683043123182274fc02ee6d9d1ce8ecaec174` |

The leaves are the digests in ascending byte order, so `invoice-002.pdf` is
leaf 0, `invoice-001.pdf` is leaf 1 and `invoice-003.pdf` is leaf 2:

| Leaf | Digest | Leaf hash, `SHA-256(0x00 \|\| digest)` |
|---|---|---|
| 0 | `0x4c65…6873` | `0x8004565c9c44efd938f02224a6c1f8c261631f6134e833a8ce0af466735ffe9c` |
| 1 | `0x550c…62ed` | `0xfdca6dcac6382576252d359ac846455d1775e9fde26dd363e5205c8326fa3d98` |
| 2 | `0x64f1…c174` | `0x1b3ba5d1b4325a9b3816fceedc638340d0b237b59d343ea4c03f67ee93dd9162` |

With three leaves k is 2: the root is the node of the tree of leaves 0 and 1
and the tree of leaf 2.

```text
                 root 0x03d7…1b8d
                /                \
     node 0x230c…cb3d             \
      /            \               \
leaf 0x8004…fe9c  leaf 0xfdca…3d98  leaf 0x1b3b…9162
  invoice-002       invoice-001       invoice-003
```

- Node of leaves 0 and 1, `SHA-256(0x01 || 0x8004… || 0xfdca…)`:
  `0x230cbcf07481bcfb0d3abcbcd9b2a17cd0ba19231ff9c1730dda853c3385cb3d`.
- Root, `SHA-256(0x01 || 0x230c… || 0x1b3b…)`:
  `0x03d7a8299a76ebf542ef82bf0dcdb249a83bca93ecd1a7ae1a0bd509dc591b8d`.

The audit path of a leaf holds the hashes it meets on its way to the root:

| Output | `leaf_index` | `audit_path` |
|---|---|---|
| `invoice-002.pdf` | 0 | `0xfdca…3d98` (leaf 1), `0x1b3b…9162` (leaf 2) |
| `invoice-001.pdf` | 1 | `0x8004…fe9c` (leaf 0), `0x1b3b…9162` (leaf 2) |
| `invoice-003.pdf` | 2 | `0x230c…cb3d` (the node of leaves 0 and 1) |

The receipt of `invoice-002.pdf` is the first one of this page. Verifying it
by hand, from `fn` = 0, `sn` = 2 and `r` = `0x8004…fe9c`:

1. `p` = `0xfdca…3d98`. `fn` is even and is not `sn`, so `r` becomes
   `SHA-256(0x01 || r || p)` = `0x230c…cb3d`. Then `fn` = 0 and `sn` = 1.
2. `p` = `0x1b3b…9162`. Again `fn` is even and is not `sn`, so `r` becomes
   `SHA-256(0x01 || r || p)` = `0x03d7…1b8d`. Then `fn` = 0 and `sn` = 0.

`sn` is 0 and `r` is the root of the receipt: the proof holds. For
`invoice-003.pdf`, `fn` and `sn` are both 2, so its only element goes on the
left: `SHA-256(0x01 || p || r)`.

The same arithmetic in a shell, with `xxd` to turn hex into bytes
(`sha256sum` in place of `shasum -a 256` on Linux):

```bash
# the digest of the output
printf '%s' 'invoice-002.pdf contents' | shasum -a 256
# 4c657c5f883141bb460987e482a0f0a61cd10d57028c8a787c9ba03ac74e6873

# its leaf hash: 00, then the digest
printf '00%s' 4c657c5f883141bb460987e482a0f0a61cd10d57028c8a787c9ba03ac74e6873 \
  | xxd -r -p | shasum -a 256
# 8004565c9c44efd938f02224a6c1f8c261631f6134e833a8ce0af466735ffe9c

# first element of the path, on the right: 01, r, p
printf '01%s%s' \
  8004565c9c44efd938f02224a6c1f8c261631f6134e833a8ce0af466735ffe9c \
  fdca6dcac6382576252d359ac846455d1775e9fde26dd363e5205c8326fa3d98 \
  | xxd -r -p | shasum -a 256
# 230cbcf07481bcfb0d3abcbcd9b2a17cd0ba19231ff9c1730dda853c3385cb3d

# second element, on the right again: the root
printf '01%s%s' \
  230cbcf07481bcfb0d3abcbcd9b2a17cd0ba19231ff9c1730dda853c3385cb3d \
  1b3ba5d1b4325a9b3816fceedc638340d0b237b59d343ea4c03f67ee93dd9162 \
  | xxd -r -p | shasum -a 256
# 03d7a8299a76ebf542ef82bf0dcdb249a83bca93ecd1a7ae1a0bd509dc591b8d
```

This root is an example and is not anchored on any chain, so the check stops
before the registry. The script does the same up to the root, from the
output and the part of the receipt that the file and the proof need:

```bash
printf '%s' 'invoice-002.pdf contents' > invoice-002.pdf
cat > invoice-002.receipt.json <<'EOF'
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
  "root": "0x03d7a8299a76ebf542ef82bf0dcdb249a83bca93ecd1a7ae1a0bd509dc591b8d"
}
EOF
python3 tools/verify_receipt.py invoice-002.receipt.json --file invoice-002.pdf
```

```text
digest: matches the receipt
proof: leads to root 0x03d7a8299a76ebf542ef82bf0dcdb249a83bca93ecd1a7ae1a0bd509dc591b8d
chain: not checked (pass --rpc to check the registry)
OK
```

## Privacy

A run stays off chain: what is public is one 32-byte root, not one digest per
output. A receipt, though, carries hashes of other leaves of its run. The
first element of an audit path is often the leaf hash of another output,
`SHA-256(0x00 || digest)`, as in the example above.

For most outputs that reveals nothing: a hash cannot be turned back into a
file. It matters for outputs with few possible values, such as `approved` or
`rejected`. Anyone who holds a receipt of the run can hash each guess and
compare it with the hashes in the receipt, and so learn another output of the
run without ever seeing it. And when every output of a run can be guessed, so
can its root, which is public.

Salt such outputs before hashing them: anchor the SHA-256 of a random salt
followed by the content, and keep the salt with the output, because
verifying needs it. To verify, compute that digest again and pass it to the
script with `--digest`. The
[contracts README](../src/Ancorhash.Contracts/README.md#what-a-digest-can-be)
says the same for single digests, which anyone can guess in the same way from
the public record.
