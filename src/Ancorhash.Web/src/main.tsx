import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './index.css'
import App from './App.tsx'
import { EXAMPLE } from './example.ts'
import { demoConfig } from './lib/config.ts'
import { systemClock } from './lib/demo.ts'
import { createDemoPage } from './pages/demo.ts'
import { createVerifyPage } from './pages/verify.ts'

// The settings of the demo are named one by one. Given `import.meta.env` as
// it is, Vite would write into the build every VITE_ variable it finds in
// the environment, also the ones that are not of this site.
const config = demoConfig({
  DEV: import.meta.env.DEV,
  VITE_API_BASE_URL: import.meta.env.VITE_API_BASE_URL,
  VITE_TURNSTILE_SITEKEY: import.meta.env.VITE_TURNSTILE_SITEKEY,
})

// What the two pages hold lives here, outside React, for as long as the site
// is open. Neither calls anybody until its page asks: the demo asks the API
// for its networks when the home page opens, and the Verify page never does.
const demo = createDemoPage({ config, fetch: window.fetch, clock: systemClock })
const verify = createVerifyPage({ fetch: window.fetch, example: EXAMPLE })

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App demo={demo} verify={verify} />
  </StrictMode>,
)
