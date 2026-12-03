/**
 * What the site knows on its own, and never takes from a receipt: where
 * AncorhashRegistry is on each chain, and whose some addresses are.
 */

export interface Deployment {
  /** The EIP-155 chain id. */
  chainId: number
  name: string
  /** A test network: a record on it is worth what a test is worth. */
  testnet: boolean
  /**
   * AncorhashRegistry on this chain. A receipt names its registry, and a
   * contract written for the purpose could answer any time: so the address
   * comes from here, as in tools/verify_receipt.py, and the receipt must name
   * this one. The list is the deployments table of
   * src/Ancorhash.Contracts/README.md.
   */
  registry: string
  /** The block explorer of the chain. */
  explorerUrl: string
  /**
   * The public node the site reads the chain through, unless the visitor
   * gives another. It answers a request from another origin: checked on
   * 3 December 2026, the preflight and a POST.
   */
  nodeUrl: string
}

export const DEPLOYMENTS: readonly Deployment[] = [
  {
    chainId: 11155111,
    name: 'Ethereum Sepolia',
    testnet: true,
    registry: '0x929673BD5629c84453aA1d2d733aA31836E62fCE',
    explorerUrl: 'https://sepolia.etherscan.io',
    nodeUrl: 'https://ethereum-sepolia-rpc.publicnode.com',
  },
]

/** The deployment on a chain, if the site knows one there. */
export function deploymentOf(chainId: number): Deployment | undefined {
  return DEPLOYMENTS.find((deployment) => deployment.chainId === chainId)
}

export interface KnownAnchorer {
  address: string
  /** Whose address it is, in words that follow "recorded under". */
  name: string
}

/**
 * The addresses the site can put a name on. A receipt proves a record under
 * an address, and whose address it is comes from outside the receipt: for
 * these, from here.
 */
export const KNOWN_ANCHORERS: readonly KnownAnchorer[] = [
  {
    address: '0xA2642Fb7fd209B3d7b875A2B88e2b3BF8d32EA7B',
    name: 'the relayer of the Ancorhash demo',
  },
]

const ADDRESS = /^(?:0x)?([0-9a-fA-F]{40})$/
const TRANSACTION = /^0x[0-9a-fA-F]{64}$/

/** The known anchorer with this address, however the address is written. */
export function knownAnchorer(address: string): KnownAnchorer | undefined {
  const digits = ADDRESS.exec(address)?.[1].toLowerCase()
  return KNOWN_ANCHORERS.find((anchorer) => anchorer.address.slice(2).toLowerCase() === digits)
}

/** The page of a transaction on the explorer of the chain. */
export function transactionUrl(deployment: Deployment, transaction: string): string {
  if (!TRANSACTION.test(transaction)) {
    throw new TypeError(`not a transaction hash: ${JSON.stringify(transaction)}`)
  }
  return `${deployment.explorerUrl}/tx/${transaction}`
}

/** The page of an address on the explorer of the chain. */
export function addressUrl(deployment: Deployment, address: string): string {
  const digits = ADDRESS.exec(address)?.[1]
  if (digits === undefined) {
    throw new TypeError(`not an address: ${JSON.stringify(address)}`)
  }
  return `${deployment.explorerUrl}/address/0x${digits}`
}
