#!/usr/bin/env python3
"""Verify an Ancorhash receipt without trusting Ancorhash.

The script checks four things, and prints one line for each:

1. the SHA-256 of the file is the digest in the receipt;
2. the proof in the receipt leads from that digest to the receipt's root
   (RFC 9162, section 2.1.3.2);
3. the registry the receipt names is AncorhashRegistry on the receipt's chain,
   or the one passed with --registry;
4. with --rpc, that registry has recorded the root under the receipt's
   anchorer, at the receipt's time.

It needs Python 3.9 or later and nothing else: no Ethereum library, no access
to Ancorhash. The node behind --rpc is the one thing it has to trust: use one
you would trust for that chain.

Usage:
    verify_receipt.py RECEIPT.json --file OUTPUT.pdf [--rpc RPC_URL]
    verify_receipt.py RECEIPT.json --digest 0x... [--rpc RPC_URL]

Options:
    --anchorer ADDRESS  fail unless the record is under this address
    --registry ADDRESS  accept a registry this script does not know, such as
                        one on a local chain
"""

import argparse
import hashlib
import http.client
import json
import re
import sys
import urllib.parse
import urllib.request
from datetime import datetime, timezone

RECEIPT_VERSION = 1
PROOF_ALGORITHM = "rfc9162-sha256"
# First four bytes of keccak256("anchoredAt(bytes32,address)").
ANCHORED_AT_SELECTOR = "217a828a"

# AncorhashRegistry by chain id, lower case. A receipt names its registry, and
# a contract written for the purpose could answer any time: so the script takes
# the address from here, not from the receipt. Deployments are listed in
# src/Ancorhash.Contracts/README.md.
KNOWN_REGISTRIES = {
    11155111: "0x929673bd5629c84453aa1d2d733aa31836e62fce",  # Ethereum Sepolia
}

BYTES32 = re.compile(r"(?:0x)?([0-9a-fA-F]{64})")
ADDRESS = re.compile(r"(?:0x)?([0-9a-fA-F]{40})")


class VerificationError(Exception):
    pass


def sha256(data):
    return hashlib.sha256(data).digest()


def parse_bytes32(value, name):
    match = BYTES32.fullmatch(value) if isinstance(value, str) else None
    if match is None:
        raise VerificationError(f"{name} is not 32 bytes in hex: {value!r}")
    return bytes.fromhex(match.group(1))


def parse_address(value, name):
    match = ADDRESS.fullmatch(value) if isinstance(value, str) else None
    if match is None:
        raise VerificationError(f"{name} is not an address: {value!r}")
    return "0x" + match.group(1).lower()


def parse_integer(value, name):
    # bool is a subclass of int: true is not a number here.
    if type(value) is not int:
        raise VerificationError(f"{name} is not an integer: {value!r}")
    return value


def field(container, name):
    if not isinstance(container, dict) or container.get(name) is None:
        raise VerificationError(f"the receipt has no {name!r} field")
    return container[name]


def root_from_proof(digest, leaf_index, tree_size, audit_path):
    """Recompute the root from a leaf and its audit path (RFC 9162, 2.1.3.2)."""
    if not 0 <= leaf_index < tree_size:
        raise VerificationError("leaf_index is outside the tree")
    fn, sn = leaf_index, tree_size - 1
    node = sha256(b"\x00" + digest)
    for sibling in audit_path:
        if sn == 0:
            raise VerificationError("the audit path is too long for the tree")
        if fn & 1 or fn == sn:
            node = sha256(b"\x01" + sibling + node)
            while not fn & 1 and fn != 0:
                fn >>= 1
                sn >>= 1
        else:
            node = sha256(b"\x01" + node + sibling)
        fn >>= 1
        sn >>= 1
    if sn != 0:
        raise VerificationError("the audit path is too short for the tree")
    return node


def check_proof(receipt, digest):
    """Return the root the proof leads to, which must be the receipt's root."""
    proof = receipt.get("proof")
    if not isinstance(proof, dict):
        raise VerificationError("the receipt has no proof")
    if proof.get("algorithm") != PROOF_ALGORITHM:
        raise VerificationError(f"unknown proof algorithm: {proof.get('algorithm')!r}")
    audit_path = proof.get("audit_path")
    if not isinstance(audit_path, list):
        raise VerificationError("the proof has no audit_path list")
    root = root_from_proof(
        digest,
        parse_integer(field(proof, "leaf_index"), "leaf_index"),
        parse_integer(field(proof, "tree_size"), "tree_size"),
        [parse_bytes32(node, "an audit_path element") for node in audit_path],
    )
    if root != parse_bytes32(field(receipt, "root"), "root"):
        raise VerificationError("the proof does not lead to the root in the receipt")
    return root


def check_registry(receipt, expected=None):
    """Return the receipt's chain id and registry, and the line to print for them."""
    chain_id = parse_integer(field(receipt, "chain_id"), "chain_id")
    registry = parse_address(field(receipt, "registry"), "registry")
    if expected is not None:
        if registry != parse_address(expected, "--registry"):
            raise VerificationError(
                f"the receipt names the registry {registry}, not the one passed with --registry"
            )
        line = f"registry: {registry} on chain {chain_id}, accepted with --registry"
        return chain_id, registry, line
    known = KNOWN_REGISTRIES.get(chain_id)
    if known is None:
        raise VerificationError(
            f"this script knows no AncorhashRegistry on chain {chain_id}: "
            "for a deployment of your own, pass its address with --registry"
        )
    if registry != known:
        raise VerificationError(
            f"the receipt names the registry {registry}, "
            f"but AncorhashRegistry on chain {chain_id} is {known}"
        )
    return chain_id, registry, f"registry: AncorhashRegistry on chain {chain_id}"


def rpc_call(url, method, params):
    if urllib.parse.urlsplit(url).scheme not in ("http", "https"):
        raise VerificationError("--rpc must be an http or https URL")
    body = json.dumps({"jsonrpc": "2.0", "id": 1, "method": method, "params": params}).encode()
    # Some public endpoints refuse the default user agent of urllib.
    headers = {"Content-Type": "application/json", "User-Agent": "ancorhash-verify-receipt/1"}
    try:
        request = urllib.request.Request(url, body, headers)
        with urllib.request.urlopen(request, timeout=30) as response:
            reply = json.load(response)
    except (OSError, ValueError, http.client.HTTPException) as error:
        raise VerificationError(f"the RPC did not answer {method}: {error}")
    if not isinstance(reply, dict) or "result" not in reply:
        error = reply.get("error") if isinstance(reply, dict) else reply
        raise VerificationError(f"{method} failed: {error}")
    return reply["result"]


def quantity(result, method):
    """A number as JSON-RPC returns it: hex with the 0x prefix."""
    try:
        return int(result, 16)
    except (TypeError, ValueError):
        raise VerificationError(f"{method} returned {result!r}, not a number")


def anchored_at_on_chain(url, registry, root, anchorer):
    data = "0x" + ANCHORED_AT_SELECTOR + root.hex() + anchorer[2:].rjust(64, "0")
    result = rpc_call(url, "eth_call", [{"to": registry, "data": data}, "latest"])
    if result in (None, "", "0x"):
        # What a node answers when the address holds no contract.
        raise VerificationError(f"there is no registry at {registry} on this chain")
    return quantity(result, "eth_call")


def verify(receipt, digest, rpc_url=None, registry=None, anchorer=None):
    """Return the lines to print; raise VerificationError on any mismatch."""
    version = field(receipt, "version")
    if type(version) is not int or version != RECEIPT_VERSION:
        raise VerificationError(
            f"this script reads receipts of version {RECEIPT_VERSION}, not {version!r}"
        )

    lines = []
    if digest != parse_bytes32(field(receipt, "digest"), "digest"):
        raise VerificationError("the file does not match the digest in the receipt")
    lines.append("digest: matches the receipt")

    root = check_proof(receipt, digest)
    lines.append(f"proof: leads to root 0x{root.hex()}")

    chain_id, registry, line = check_registry(receipt, registry)
    lines.append(line)
    recorded_under = parse_address(field(receipt, "anchorer"), "anchorer")
    if anchorer is not None and recorded_under != parse_address(anchorer, "--anchorer"):
        raise VerificationError(
            f"the receipt is for a record under {recorded_under}, "
            "not under the address passed with --anchorer"
        )

    if rpc_url is None:
        lines.append("chain: not checked (pass --rpc to read the record)")
        return lines

    served = quantity(rpc_call(rpc_url, "eth_chainId", []), "eth_chainId")
    if served != chain_id:
        raise VerificationError(
            f"the RPC serves chain {served}, the receipt is for chain {chain_id}"
        )
    timestamp = anchored_at_on_chain(rpc_url, registry, root, recorded_under)
    if timestamp == 0:
        raise VerificationError("the registry has no record of it under this anchorer")
    # A receipt issued while its transaction was pending has no time yet.
    expected = receipt.get("anchored_at_unix")
    if expected is not None and parse_integer(expected, "anchored_at_unix") != timestamp:
        raise VerificationError(f"the registry records {timestamp}, the receipt says {expected}")
    try:
        when = datetime.fromtimestamp(timestamp, timezone.utc).isoformat()
    except (OverflowError, OSError, ValueError):
        raise VerificationError(f"the registry answered {timestamp}, which is not a time")
    lines.append(f"chain: recorded at {when} under {field(receipt, 'anchorer')}")
    return lines


def main(argv=None):
    parser = argparse.ArgumentParser(description="Verify an Ancorhash receipt.")
    parser.add_argument("receipt", help="path of the receipt (JSON)")
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument("--file", help="the output the receipt is for")
    source.add_argument("--digest", help="its SHA-256, as 64 hex characters")
    parser.add_argument("--rpc", help="JSON-RPC URL of a node of the receipt's chain")
    parser.add_argument(
        "--anchorer", help="fail unless the record is under this address"
    )
    parser.add_argument(
        "--registry", help="accept a registry this script does not know"
    )
    args = parser.parse_args(argv)

    try:
        # utf-8-sig also reads a file saved with a byte order mark, as some tools do.
        with open(args.receipt, encoding="utf-8-sig") as handle:
            try:
                receipt = json.load(handle)
            except UnicodeDecodeError:
                raise VerificationError("the receipt is not UTF-8 text")
            except ValueError as error:
                raise VerificationError(f"the receipt is not valid JSON: {error}")
        if args.file is not None:
            with open(args.file, "rb") as handle:
                digest = sha256(handle.read())
        else:
            digest = parse_bytes32(args.digest, "--digest")
        lines = verify(receipt, digest, args.rpc, args.registry, args.anchorer)
    except VerificationError as error:
        print(f"FAILED: {error}", file=sys.stderr)
        return 1
    except OSError as error:
        # A receipt or an output that cannot be read.
        print(f"FAILED: {error}", file=sys.stderr)
        return 1
    for line in lines:
        print(line)
    print("OK")
    return 0


if __name__ == "__main__":
    sys.exit(main())
