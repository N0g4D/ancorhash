import { readFileSync } from 'node:fs'
import { describe, expect, it } from 'vitest'
import { inRepository } from '../test/repository.ts'
import { DEPLOYMENTS, addressUrl, deploymentOf, knownAnchorer, transactionUrl } from './deployments.ts'

const SEPOLIA = 11155111
const RELAYER = '0xA2642Fb7fd209B3d7b875A2B88e2b3BF8d32EA7B'

describe('the known deployments', () => {
  it('have AncorhashRegistry on Ethereum Sepolia, with its explorer and a public node', () => {
    expect(deploymentOf(SEPOLIA)).toEqual({
      chainId: SEPOLIA,
      name: 'Ethereum Sepolia',
      testnet: true,
      registry: '0x929673BD5629c84453aA1d2d733aA31836E62fCE',
      explorerUrl: 'https://sepolia.etherscan.io',
      nodeUrl: 'https://ethereum-sepolia-rpc.publicnode.com',
    })
  })

  it('have nothing on a chain the page does not know', () => {
    expect(deploymentOf(1)).toBeUndefined()
    expect(deploymentOf(31337)).toBeUndefined()
  })

  it('are the registries that tools/verify_receipt.py knows, chain by chain', () => {
    const script = readFileSync(inRepository('tools', 'verify_receipt.py'), 'utf8')
    const table = /^KNOWN_REGISTRIES = \{\n([^}]*)\}/m.exec(script)
    const known = [...(table?.[1] ?? '').matchAll(/^\s*(\d+): "(0x[0-9a-f]{40})",/gm)].map(([, chainId, registry]) => ({
      chainId: Number(chainId),
      registry,
    }))

    expect(known.length).toBeGreaterThan(0)
    expect(DEPLOYMENTS.map(({ chainId, registry }) => ({ chainId, registry: registry.toLowerCase() }))).toEqual(known)
  })
})

describe('the known anchorers', () => {
  it('have the relayer of the demo, however its address is written', () => {
    const known = { address: RELAYER, name: 'the relayer of the Ancorhash demo' }

    expect(knownAnchorer(RELAYER)).toEqual(known)
    expect(knownAnchorer(RELAYER.toLowerCase())).toEqual(known)
    expect(knownAnchorer(RELAYER.slice(2).toUpperCase())).toEqual(known)
  })

  it('have no name for any other address', () => {
    expect(knownAnchorer('0x70997970C51812dc3A010C7d01b50e0d17dc79C8')).toBeUndefined()
  })
})

describe('the links to the explorer', () => {
  const sepolia = deploymentOf(SEPOLIA)!

  it('open a transaction', () => {
    const transaction = '0xe39643143f41b7064b3d6816edb6b1d01977e8238838b02dc72700e1d24ab5ab'

    // The link of docs/examples/reconciliation.receipt.json.
    expect(transactionUrl(sepolia, transaction)).toBe(
      'https://sepolia.etherscan.io/tx/0xe39643143f41b7064b3d6816edb6b1d01977e8238838b02dc72700e1d24ab5ab',
    )
  })

  it('open an address', () => {
    expect(addressUrl(sepolia, RELAYER)).toBe(
      'https://sepolia.etherscan.io/address/0xA2642Fb7fd209B3d7b875A2B88e2b3BF8d32EA7B',
    )
  })

  it.each(['', '0x12', 'javascript:alert(1)', '../address/0x00', `0x${'12'.repeat(32)}?x=1`])(
    'are not made from %j, which is not a transaction hash',
    (transaction) => {
      expect(() => transactionUrl(sepolia, transaction)).toThrow(TypeError)
    },
  )

  it.each(['', '0x12', `0x${'12'.repeat(32)}`, 'ancorhash.eth'])('are not made from %j, which is not an address', (address) => {
    expect(() => addressUrl(sepolia, address)).toThrow(TypeError)
  })
})
