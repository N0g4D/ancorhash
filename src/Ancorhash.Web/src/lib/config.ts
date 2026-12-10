/**
 * What the build is given for the demo. The rest of the site, the Verify page
 * included, needs no setting at all.
 */

import { isHttpUrl } from './url.ts'

/** The settings of the demo in `import.meta.env`. */
export interface DemoEnv {
  /** True on the development server of Vite, false in a build. */
  DEV: boolean
  /** The address of the Ancorhash API, without `/api`. */
  VITE_API_BASE_URL?: string
  /** The site key of the Cloudflare Turnstile widget. It is public: the secret stays with the API. */
  VITE_TURNSTILE_SITEKEY?: string
}

export type DemoConfig =
  | { enabled: true; apiBaseUrl: string; turnstileSiteKey: string }
  /** The demo is off, and `reason` is the sentence the page shows in its place. */
  | { enabled: false; reason: string }

/** Where Azure Functions Core Tools serves the API on the machine of a developer. */
const LOCAL_API_BASE_URL = 'http://localhost:7071'

/**
 * The demo is on when the build has the address of the API and a site key.
 * Without an address, a development server calls the local API; a build does
 * not, because a site that calls the localhost of its visitors is a mistake,
 * not a default.
 */
export function demoConfig(env: DemoEnv): DemoConfig {
  const apiBaseUrl = setting(env.VITE_API_BASE_URL) ?? (env.DEV ? LOCAL_API_BASE_URL : undefined)
  const turnstileSiteKey = setting(env.VITE_TURNSTILE_SITEKEY)
  if (apiBaseUrl === undefined || turnstileSiteKey === undefined) {
    const missing = [
      ...(apiBaseUrl === undefined ? ['VITE_API_BASE_URL'] : []),
      ...(turnstileSiteKey === undefined ? ['VITE_TURNSTILE_SITEKEY'] : []),
    ]
    return {
      enabled: false,
      reason: `The demo is switched off: this build of the site was made without ${missing.join(' and ')}.`,
    }
  }
  if (!isHttpUrl(apiBaseUrl)) {
    return { enabled: false, reason: 'The demo is switched off: VITE_API_BASE_URL is not an http or https URL.' }
  }
  return { enabled: true, apiBaseUrl: apiBaseUrl.replace(/\/+$/, ''), turnstileSiteKey }
}

/** A setting as it was written, or undefined when it was left empty. */
function setting(value: string | undefined): string | undefined {
  const written = value?.trim()
  return written === undefined || written === '' ? undefined : written
}
