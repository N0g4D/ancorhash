/**
 * The test vectors of docs/tasks/02-merkle-roots.md, appendices A to D. All
 * hashes are SHA-256.
 */

export function utf8(text: string): Uint8Array<ArrayBuffer> {
  return new TextEncoder().encode(text)
}

/**
 * Appendix A: the leaves used by the reference implementation of Certificate
 * Transparency, in hex. The first one is empty, and none is 32 bytes long.
 */
export const RFC_LEAVES = [
  '',
  '00',
  '10',
  '2021',
  '3031',
  '40414243',
  '5051525354555657',
  '606162636465666768696a6b6c6d6e6f',
]

/** Appendix A: the root of the tree of the first n leaves, from n = 1. */
export const RFC_ROOTS = [
  '0x6e340b9cffb37a989ca544e6bb780a2c78901d3fb33738768511a30617afa01d',
  '0xfac54203e7cc696cf0dfcb42c92a1d9dbaf70ad9e621f4bd8d98662f00e3c125',
  '0xaeb6bcfe274b70a14fb067a5e5578264db0fa9b51af5e0ba159158f329e06e77',
  '0xd37ee418976dd95753c1c73862b9398fa2a2cf9b4ff0fdfe8b30cd95209614b7',
  '0x4e3bbb1f7b478dcfe71fb631631519a3bca12c9aefca1612bfce4c13a86264d4',
  '0x76e67dadbcdf1e10e1b74ddc608abd2f98dfb16fbce75277b5232a127f2087ef',
  '0xddb89be403809e325750d3d263cd78929c2942b7942a34b77e122c9594a74c8c',
  '0x5dc9da79a70659a9ad559cb701ded9a2ab9d823aad2f4960cfe370eff4604328',
]

/** Appendix B: a run of three outputs, each a UTF-8 string with no newline. */
export const RUN_OF_THREE = {
  root: '0x03d7a8299a76ebf542ef82bf0dcdb249a83bca93ecd1a7ae1a0bd509dc591b8d',
  treeSize: 3,
  outputs: [
    {
      content: 'invoice-001.pdf contents',
      digest: '0x550c155c0bf2de10ae14412b0085913e4cc7adb020fbd09ae893844954cc62ed',
      leafIndex: 1,
      auditPath: [
        '0x8004565c9c44efd938f02224a6c1f8c261631f6134e833a8ce0af466735ffe9c',
        '0x1b3ba5d1b4325a9b3816fceedc638340d0b237b59d343ea4c03f67ee93dd9162',
      ],
    },
    {
      content: 'invoice-002.pdf contents',
      digest: '0x4c657c5f883141bb460987e482a0f0a61cd10d57028c8a787c9ba03ac74e6873',
      leafIndex: 0,
      auditPath: [
        '0xfdca6dcac6382576252d359ac846455d1775e9fde26dd363e5205c8326fa3d98',
        '0x1b3ba5d1b4325a9b3816fceedc638340d0b237b59d343ea4c03f67ee93dd9162',
      ],
    },
    {
      content: 'invoice-003.pdf contents',
      digest: '0x64f18b8c4a73377acf0b32d7545683043123182274fc02ee6d9d1ce8ecaec174',
      leafIndex: 2,
      auditPath: [
        '0x230cbcf07481bcfb0d3abcbcd9b2a17cd0ba19231ff9c1730dda853c3385cb3d',
      ],
    },
  ],
}

/** Appendix C: a tree of one digest, the SHA-256 of `ancorhash`. */
export const TREE_OF_ONE = {
  content: 'ancorhash',
  digest: '0x10fd2bb778aa0c869b203add42a3bec07e74e428153388b80db340a9df4744d1',
  root: '0x63f1b9def4bc8a8ce93aea7690061ec96ce36a7617d1634e1a3b0b57e7a0a94d',
}

/**
 * Appendix D: a file that passes as a node. Its 65 bytes are 0x01 and the leaf
 * hashes of the first two digests of appendix B, so its SHA-256 is the root
 * of the tree of those two digests.
 */
export const FILE_THAT_PASSES_AS_A_NODE = {
  contentHex:
    '01' +
    '8004565c9c44efd938f02224a6c1f8c261631f6134e833a8ce0af466735ffe9c' +
    'fdca6dcac6382576252d359ac846455d1775e9fde26dd363e5205c8326fa3d98',
  digest: '0x230cbcf07481bcfb0d3abcbcd9b2a17cd0ba19231ff9c1730dda853c3385cb3d',
  /** What the registry holds when the file goes through the API: a run of one. */
  rootOfOne: '0x1427e93e4d61883fbcd24528a7b8daf68c63ca924a76356fed4212e206abfa0f',
  /** The output the forged receipt claims was in a run of two. */
  claimedContent: 'invoice-002.pdf contents',
}

/** The forged receipt of appendix D, for a record under `anchorer`. */
export function forgedReceipt(anchorer: string) {
  return {
    version: 1,
    document_id: 'never-anchored.pdf',
    digest: '0x4c657c5f883141bb460987e482a0f0a61cd10d57028c8a787c9ba03ac74e6873',
    proof: {
      algorithm: 'rfc9162-sha256',
      leaf_index: 0,
      tree_size: 2,
      audit_path: [
        '0xfdca6dcac6382576252d359ac846455d1775e9fde26dd363e5205c8326fa3d98',
      ],
    },
    root: FILE_THAT_PASSES_AS_A_NODE.digest,
    chain_id: 11155111,
    registry: '0x929673BD5629c84453aA1d2d733aA31836E62fCE',
    anchorer,
  }
}
