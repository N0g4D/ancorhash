import { describe, expect, it } from 'vitest'
import { demoConfig } from './config.ts'

const API = 'https://api.example'
// The site key of Cloudflare that always passes, for tests.
const SITE_KEY = '1x00000000000000000000AA'

describe('demoConfig', () => {
  it('turns the demo on with the address of the API and a site key', () => {
    const config = demoConfig({ DEV: false, VITE_API_BASE_URL: API, VITE_TURNSTILE_SITEKEY: SITE_KEY })

    expect(config).toEqual({ enabled: true, apiBaseUrl: API, turnstileSiteKey: SITE_KEY })
  })

  it.each([
    ['https://api.example/', 'https://api.example'],
    ['https://api.example//', 'https://api.example'],
    ['  https://api.example  ', 'https://api.example'],
    ['https://example.com/ancorhash/', 'https://example.com/ancorhash'],
    ['http://localhost:7071', 'http://localhost:7071'],
  ])('reads the address %j as %j', (written, read) => {
    const config = demoConfig({ DEV: false, VITE_API_BASE_URL: written, VITE_TURNSTILE_SITEKEY: SITE_KEY })

    expect(config).toEqual({ enabled: true, apiBaseUrl: read, turnstileSiteKey: SITE_KEY })
  })

  it('calls the API of the developer, on localhost, when a development server has no address', () => {
    const config = demoConfig({ DEV: true, VITE_TURNSTILE_SITEKEY: SITE_KEY })

    expect(config).toEqual({ enabled: true, apiBaseUrl: 'http://localhost:7071', turnstileSiteKey: SITE_KEY })
  })

  it('prefers the address it is given, also on a development server', () => {
    const config = demoConfig({ DEV: true, VITE_API_BASE_URL: API, VITE_TURNSTILE_SITEKEY: SITE_KEY })

    expect(config).toMatchObject({ enabled: true, apiBaseUrl: API })
  })

  it('turns the demo off in a production build without an address, and says so: it never falls back on localhost', () => {
    const config = demoConfig({ DEV: false, VITE_TURNSTILE_SITEKEY: SITE_KEY })

    expect(config).toEqual({
      enabled: false,
      reason: 'The demo is switched off: this build of the site was made without VITE_API_BASE_URL.',
    })
  })

  it.each([true, false])('turns the demo off without a site key, and says so (development server: %j)', (DEV) => {
    const config = demoConfig({ DEV, VITE_API_BASE_URL: API })

    expect(config).toEqual({
      enabled: false,
      reason: 'The demo is switched off: this build of the site was made without VITE_TURNSTILE_SITEKEY.',
    })
  })

  it('names every setting that is missing', () => {
    expect(demoConfig({ DEV: false })).toEqual({
      enabled: false,
      reason:
        'The demo is switched off: this build of the site was made without VITE_API_BASE_URL and VITE_TURNSTILE_SITEKEY.',
    })
  })

  it.each(['', '   '])('takes a setting left as %j for one that is not set', (empty) => {
    expect(demoConfig({ DEV: false, VITE_API_BASE_URL: empty, VITE_TURNSTILE_SITEKEY: empty })).toEqual({
      enabled: false,
      reason:
        'The demo is switched off: this build of the site was made without VITE_API_BASE_URL and VITE_TURNSTILE_SITEKEY.',
    })
    expect(demoConfig({ DEV: true, VITE_API_BASE_URL: empty, VITE_TURNSTILE_SITEKEY: SITE_KEY })).toMatchObject({
      enabled: true,
      apiBaseUrl: 'http://localhost:7071',
    })
  })

  it.each(['api.example', '/api', 'ftp://api.example', 'javascript:alert(1)'])(
    'turns the demo off when the address is %j, which is not an http or https URL',
    (address) => {
      const config = demoConfig({ DEV: false, VITE_API_BASE_URL: address, VITE_TURNSTILE_SITEKEY: SITE_KEY })

      expect(config).toEqual({
        enabled: false,
        reason: 'The demo is switched off: VITE_API_BASE_URL is not an http or https URL.',
      })
    },
  )
})
