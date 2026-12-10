/**
 * A signal that stops a request when it has taken too long, or when the page
 * gives it up through its own signal, whichever comes first.
 */
export function timeoutSignal(ms: number, signal?: AbortSignal): AbortSignal {
  const timeout = AbortSignal.timeout(ms)
  return signal === undefined ? timeout : AbortSignal.any([signal, timeout])
}

/** Whether a request failed because the signal of {@link timeoutSignal} ran out of time. */
export function isTimeout(error: unknown): boolean {
  return error instanceof Error && error.name === 'TimeoutError'
}
