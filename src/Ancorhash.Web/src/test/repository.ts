/**
 * The files of the repository that the tests read: the examples of
 * docs/examples and tools/verify_receipt.py, where they are, never a copy.
 */

import { execFile, spawnSync } from 'node:child_process'
import { readFileSync, readdirSync } from 'node:fs'
import path from 'node:path'
import { fileURLToPath } from 'node:url'

/** The root of the repository: this file is src/Ancorhash.Web/src/test/repository.ts. */
export const REPOSITORY = fileURLToPath(new URL('../../../../', import.meta.url))

export function inRepository(...segments: string[]): string {
  return path.join(REPOSITORY, ...segments)
}

export function readBytes(file: string): Uint8Array<ArrayBuffer> {
  return new Uint8Array(readFileSync(file))
}

const RECEIPT_SUFFIX = '.receipt.json'

export interface Example {
  /** The receipt, from the root of the repository: docs/examples/run/summary.receipt.json. */
  name: string
  receiptPath: string
  outputPath: string
}

/**
 * Every receipt under docs/examples with its output: the one other file of
 * the same folder with the same name before .receipt.json, as matched.csv for
 * matched.receipt.json.
 */
export function examples(): Example[] {
  const found: Example[] = []
  const visit = (folder: string) => {
    const entries = readdirSync(folder, { withFileTypes: true })
    for (const entry of entries) {
      const entryPath = path.join(folder, entry.name)
      if (entry.isDirectory()) {
        visit(entryPath)
      } else if (entry.name.endsWith(RECEIPT_SUFFIX)) {
        const stem = entry.name.slice(0, -RECEIPT_SUFFIX.length)
        const outputs = entries.filter(
          (other) => other.isFile() && other.name !== entry.name && path.parse(other.name).name === stem,
        )
        if (outputs.length !== 1) {
          throw new Error(`${entryPath}: ${outputs.length} files named ${stem} next to it, its output must be the only one`)
        }
        found.push({
          name: path.relative(REPOSITORY, entryPath),
          receiptPath: entryPath,
          outputPath: path.join(folder, outputs[0].name),
        })
      }
    }
  }
  visit(inRepository('docs', 'examples'))
  return found.sort((a, b) => a.name.localeCompare(b.name))
}

const PYTHON = 'python3'

/** Whether python3 is on the PATH: without it the tests that run the script are skipped. */
export function pythonIsOnThePath(): boolean {
  const version = spawnSync(PYTHON, ['--version'])
  return version.error === undefined && version.status === 0
}

/** What tools/verify_receipt.py said: `failure` is the reason after "FAILED: ", when it gave one. */
export interface ScriptRun {
  exitCode: number
  lines: string[]
  failure: string | null
  stderr: string
}

/**
 * Runs `python3 tools/verify_receipt.py` from the root of the repository, as
 * someone with an output and its receipt would. Never with --rpc: the script
 * reads the files and calls nobody.
 */
export function runVerifier(receiptPath: string, ...options: string[]): Promise<ScriptRun> {
  if (options.includes('--rpc')) {
    throw new Error('the tests run the script offline')
  }
  return new Promise((resolve, reject) => {
    execFile(
      PYTHON,
      [path.join('tools', 'verify_receipt.py'), receiptPath, ...options],
      { cwd: REPOSITORY, timeout: 60_000 },
      (error, stdout, stderr) => {
        if (error !== null && typeof error.code !== 'number') {
          reject(error)
          return
        }
        const failed = /^FAILED: (.*)$/m.exec(stderr)
        resolve({
          exitCode: error === null ? 0 : (error.code as number),
          lines: stdout.split(/\r?\n/).filter((line) => line !== ''),
          failure: failed === null ? null : failed[1],
          stderr,
        })
      },
    )
  })
}
