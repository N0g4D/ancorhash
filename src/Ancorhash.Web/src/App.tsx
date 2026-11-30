import { useCallback, useEffect, useRef, useState } from 'react'
import { Turnstile } from '@marsidev/react-turnstile'
import type { TurnstileInstance } from '@marsidev/react-turnstile'
import { FileDropzone } from './components/FileDropzone'
import { Spinner } from './components/Spinner'
import { ApiError, extract, getChains, notarize } from './lib/api'
import type { Chain, ExtractResponse, NotarizeResponse } from './lib/api'
import { sha256Hex } from './lib/hash'

/** Sitekey pubblica Cloudflare Turnstile (dal bundle Vite). */
const TURNSTILE_SITEKEY = import.meta.env.VITE_TURNSTILE_SITEKEY as
  | string
  | undefined

/** Ricarico fisso di servizio applicato sopra il costo di rete (USD). */
const SERVICE_FEE_USD = 1.48
/** Durata della simulazione di pagamento (checkout mock per le demo B2B). */
const PAYMENT_SIMULATION_MS = 2000

/** Orario di ancoraggio (ISO 8601 UTC dal backend) nel fuso locale. */
function formatAnchoredAt(isoUtc: string): string {
  return new Date(isoUtc).toLocaleString('it-IT', {
    dateStyle: 'long',
    timeStyle: 'medium',
  })
}

/** Importo in USD a due decimali; sotto il centesimo mostra "<$0.01". */
function formatUsd(amount: number): string {
  if (amount > 0 && amount < 0.01) return '<$0.01'
  return `$${amount.toFixed(2)}`
}

/** Suffisso di costo per il selettore: "(Gratis)" o "(~$0.02)". */
function formatChainCost(chain: Chain): string {
  if (chain.is_free) return '(Gratis)'
  if (chain.estimated_cost_usd <= 0) return '(costo n/d)'
  const rounded = chain.estimated_cost_usd.toFixed(2)
  // Sotto il centesimo mostriamo "<$0.01" invece di "~$0.00".
  return rounded === '0.00' ? '(<$0.01)' : `(~$${rounded})`
}

/** Reti di test della demo, caricate dal backend al mount. */
type ChainsState =
  | { kind: 'loading' }
  | { kind: 'ready'; chains: Chain[] }
  | { kind: 'error'; message: string }

/**
 * Esito dell'estrazione AI: opzionale, il flusso prosegue anche se fallisce.
 * 'opt-out' = l'utente non ha acconsentito all'invio del file al cloud
 * (Zero Data Leakage): il documento non lascia mai il dispositivo.
 */
type Extraction =
  | { status: 'ok'; data: ExtractResponse }
  | { status: 'failed'; message: string }
  | { status: 'opt-out' }

type Phase =
  | { kind: 'idle' }
  | { kind: 'analyzing'; fileName: string }
  | { kind: 'preview'; fileName: string; hash: string; extraction: Extraction }
  | { kind: 'submitting'; fileName: string; hash: string; extraction: Extraction }
  | {
      kind: 'success'
      fileName: string
      hash: string
      extraction: Extraction
      result: NotarizeResponse
    }
  | {
      kind: 'error'
      fileName: string
      hash: string
      extraction: Extraction | null
      message: string
    }

/** Icona ad ancora, stile feather: linee 2px, nessuna libreria esterna. */
function AnchorIcon({ className = 'h-5 w-5' }: { className?: string }) {
  return (
    <svg
      className={className}
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth={2}
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      <circle cx="12" cy="5" r="3" />
      <line x1="12" y1="22" x2="12" y2="8" />
      <path d="M5 12H2a10 10 0 0 0 20 0h-3" />
    </svg>
  )
}

function App() {
  const [phase, setPhase] = useState<Phase>({ kind: 'idle' })
  // Opt-in esplicito: senza consenso il file non viene MAI inviato al cloud.
  const [isAiEnabled, setIsAiEnabled] = useState(false)
  const [chainsState, setChainsState] = useState<ChainsState>({
    kind: 'loading',
  })
  const [selectedChainId, setSelectedChainId] = useState<number | null>(null)

  const loadChains = useCallback(async () => {
    setChainsState({ kind: 'loading' })
    try {
      const chains = await getChains()
      if (chains.length === 0) {
        setChainsState({
          kind: 'error',
          message: 'Nessuna rete di test configurata sul backend.',
        })
        return
      }
      setChainsState({ kind: 'ready', chains })
      // Preseleziona la prima rete, preservando un'eventuale scelta precedente.
      setSelectedChainId(
        (current) =>
          chains.find((c) => c.chain_id === current)?.chain_id ??
          chains[0].chain_id,
      )
    } catch (error) {
      setChainsState({
        kind: 'error',
        message:
          error instanceof ApiError
            ? error.message
            : 'Impossibile caricare le reti dal backend.',
      })
    }
  }, [])

  useEffect(() => {
    void loadChains()
  }, [loadChains])

  // Token anti-bot Turnstile: monouso, richiesto per ogni notarizzazione.
  const [turnstileToken, setTurnstileToken] = useState<string | null>(null)
  const turnstileRef = useRef<TurnstileInstance | null>(null)

  // Checkout simulato: nessun pagamento reale, solo la fase di attesa percepita.
  const [isProcessingPayment, setIsProcessingPayment] = useState(false)
  const paymentTimerRef = useRef<number | null>(null)

  const selectedChain =
    chainsState.kind === 'ready'
      ? chainsState.chains.find((c) => c.chain_id === selectedChainId)
      : undefined

  // Riepilogo finanziario: gas a carico del relayer + ricarico di servizio.
  const gasCostUsd =
    selectedChain && !selectedChain.is_free ? selectedChain.estimated_cost_usd : 0
  const totalUsd = gasCostUsd + SERVICE_FEE_USD

  const handleFileSelected = useCallback(
    async (file: File) => {
      setPhase({ kind: 'analyzing', fileName: file.name })

      // Hash locale e OCR remoto partono insieme e non si bloccano a vicenda.
      // Senza consenso, l'estrazione si risolve subito in 'opt-out' e nessun
      // byte del documento lascia il dispositivo (Zero Data Leakage).
      // Con consenso, è "best effort": un suo fallimento non ferma il flusso.
      const extractionPromise: Promise<Extraction> = isAiEnabled
        ? extract(file)
            .then((data): Extraction => ({ status: 'ok', data }))
            .catch(
              (error): Extraction => ({
                status: 'failed',
                message:
                  error instanceof ApiError
                    ? error.message
                    : 'Servizio AI non raggiungibile.',
              }),
            )
        : Promise.resolve({ status: 'opt-out' })

      try {
        const [hash, extraction] = await Promise.all([
          sha256Hex(file),
          extractionPromise,
        ])
        setPhase({ kind: 'preview', fileName: file.name, hash, extraction })
      } catch {
        // L'hash è l'unico requisito irrinunciabile per notarizzare.
        setPhase({
          kind: 'error',
          fileName: file.name,
          hash: '',
          extraction: null,
          message: 'Impossibile leggere il file selezionato.',
        })
      }
    },
    [isAiEnabled],
  )

  const handleNotarize = useCallback(async () => {
    if (phase.kind !== 'preview' && phase.kind !== 'error') return
    const { fileName, hash, extraction } = phase
    if (!hash || extraction === null || selectedChainId === null) return
    // Con Turnstile configurato il token è obbligatorio; senza sitekey
    // (solo dev) si prosegue e sarà il backend a respingere con 403.
    if (TURNSTILE_SITEKEY !== undefined && turnstileToken === null) return

    setPhase({ kind: 'submitting', fileName, hash, extraction })
    try {
      const result = await notarize({
        document_id: fileName,
        document_hash: hash,
        chain_id: selectedChainId,
        turnstile_token: turnstileToken ?? '',
      })
      setPhase({ kind: 'success', fileName, hash, extraction, result })
    } catch (error) {
      const message =
        error instanceof ApiError
          ? error.message
          : 'Backend non raggiungibile. Verifica che le Azure Functions siano in esecuzione su localhost:7071.'
      setPhase({ kind: 'error', fileName, hash, extraction, message })
    } finally {
      // Il token è monouso: forziamo un nuovo challenge per il prossimo tentativo.
      setTurnstileToken(null)
      turnstileRef.current?.reset()
    }
  }, [phase, selectedChainId, turnstileToken])

  /**
   * Checkout mock: mostra una fase di "pagamento in corso" per qualche secondo,
   * poi delega alla notarizzazione reale. Nessun addebito viene effettuato.
   */
  const handleCheckout = useCallback(() => {
    if (isProcessingPayment) return
    setIsProcessingPayment(true)
    paymentTimerRef.current = window.setTimeout(() => {
      paymentTimerRef.current = null
      setIsProcessingPayment(false)
      void handleNotarize()
    }, PAYMENT_SIMULATION_MS)
  }, [handleNotarize, isProcessingPayment])

  const cancelPendingPayment = useCallback(() => {
    if (paymentTimerRef.current !== null) {
      window.clearTimeout(paymentTimerRef.current)
      paymentTimerRef.current = null
    }
    setIsProcessingPayment(false)
  }, [])

  // Evita che un timer pendente scriva stato su un componente smontato.
  useEffect(() => cancelPendingPayment, [cancelPendingPayment])

  const reset = useCallback(() => {
    cancelPendingPayment()
    setPhase({ kind: 'idle' })
    setTurnstileToken(null)
  }, [cancelPendingPayment])

  const isBusy = phase.kind === 'analyzing' || phase.kind === 'submitting'
  const showPreview =
    phase.kind === 'preview' ||
    phase.kind === 'submitting' ||
    phase.kind === 'success' ||
    (phase.kind === 'error' && phase.hash !== '')

  return (
    <div className="min-h-screen bg-white font-sans text-neutral-900 antialiased">
      <header className="border-b border-neutral-200">
        <div className="mx-auto flex max-w-3xl items-center gap-2.5 px-6 py-5">
          <AnchorIcon className="h-5 w-5 text-neutral-900" />
          <h1 className="text-lg font-bold tracking-tight">Ancorhash</h1>
        </div>
      </header>

      <main className="mx-auto max-w-3xl px-6 py-12">
        <h2 className="text-2xl font-bold tracking-tight">
          Notarizza un documento
        </h2>
        <p className="mt-2 text-sm leading-relaxed text-neutral-500">
          L'impronta SHA-256 è calcolata localmente nel browser e ancorata su
          Ethereum Sepolia. L'analisi AI estrae i dati del documento. Il file
          non viene mai caricato per la notarizzazione.
        </p>

        <div className="mt-8">
          {phase.kind === 'idle' && (
            <>
              <div className="mb-5">
                <label
                  htmlFor="chain-select"
                  className="text-xs font-medium text-neutral-500"
                >
                  Rete di destinazione
                </label>

                {chainsState.kind === 'loading' && (
                  <div className="mt-1.5 flex items-center gap-2 rounded-lg border border-neutral-200 px-3 py-2 text-sm text-neutral-400">
                    <Spinner className="h-3.5 w-3.5" />
                    Caricamento reti disponibili…
                  </div>
                )}

                {chainsState.kind === 'error' && (
                  <div className="mt-1.5 rounded-lg border border-neutral-300 bg-neutral-50 px-3 py-2 text-sm text-neutral-600">
                    {chainsState.message}{' '}
                    <button
                      type="button"
                      onClick={() => void loadChains()}
                      className="font-medium text-neutral-900 underline underline-offset-2"
                    >
                      Riprova
                    </button>
                  </div>
                )}

                {chainsState.kind === 'ready' && (
                  <div className="relative mt-1.5">
                    <select
                      id="chain-select"
                      value={selectedChainId ?? ''}
                      onChange={(e) =>
                        setSelectedChainId(Number(e.target.value))
                      }
                      className="w-full cursor-pointer appearance-none rounded-lg border border-neutral-200 bg-white py-2 pl-3 pr-9 text-sm text-neutral-900 transition-colors hover:border-neutral-400 focus:border-neutral-900 focus:outline-none"
                    >
                      {chainsState.chains.map((chain) => (
                        <option key={chain.chain_id} value={chain.chain_id}>
                          {chain.name} {formatChainCost(chain)}
                        </option>
                      ))}
                    </select>
                    <svg
                      className="pointer-events-none absolute right-3 top-1/2 h-4 w-4 -translate-y-1/2 text-neutral-400"
                      fill="none"
                      viewBox="0 0 24 24"
                      stroke="currentColor"
                      strokeWidth={2}
                      strokeLinecap="round"
                      strokeLinejoin="round"
                      aria-hidden="true"
                    >
                      <path d="m6 9 6 6 6-6" />
                    </svg>
                  </div>
                )}
              </div>

              <FileDropzone onFileSelected={handleFileSelected} />
              <label className="mt-4 flex cursor-pointer items-start gap-2.5 text-sm text-neutral-600">
                <input
                  type="checkbox"
                  checked={isAiEnabled}
                  onChange={(e) => setIsAiEnabled(e.target.checked)}
                  className="mt-0.5 h-4 w-4 shrink-0 cursor-pointer rounded border-neutral-300 accent-black"
                />
                <span>
                  Consenti l'invio del documento al cloud per l'estrazione dei
                  dati (Azure AI)
                </span>
              </label>
            </>
          )}

          {phase.kind === 'analyzing' && (
            <div className="flex items-center gap-3 rounded-lg border border-neutral-200 px-5 py-6 text-sm text-neutral-600">
              <Spinner className="h-4 w-4" />
              <span>
                Analisi di{' '}
                <span className="font-medium text-neutral-900">
                  {phase.fileName}
                </span>
                {isAiEnabled
                  ? ': hash locale e estrazione AI in parallelo…'
                  : ': calcolo dell’hash nel browser…'}
              </span>
            </div>
          )}

          {showPreview && (
            <div className="space-y-4">
              <div className="flex items-baseline justify-between">
                <p className="text-sm font-medium text-neutral-900">
                  {phase.fileName}
                </p>
                {phase.kind !== 'success' && (
                  <button
                    type="button"
                    onClick={reset}
                    disabled={isBusy}
                    className="text-xs text-neutral-400 underline-offset-2 hover:text-neutral-900 hover:underline disabled:opacity-50"
                  >
                    cambia file
                  </button>
                )}
              </div>

              {/* Blocco 1: impronta crittografica */}
              <section className="rounded-lg border border-neutral-200 p-5">
                <div className="flex items-center justify-between gap-3">
                  <h3 className="text-sm font-semibold">
                    Impronta Crittografica (SHA-256)
                  </h3>
                  <span className="shrink-0 rounded-full border border-neutral-200 px-2.5 py-0.5 text-[11px] font-medium text-neutral-500">
                    Calcolata localmente
                  </span>
                </div>
                <p className="mt-3 break-all font-mono text-xs leading-relaxed text-neutral-700">
                  {phase.hash}
                </p>
              </section>

              {/* Blocco 2: dati estratti dall'AI (best effort) */}
              <section className="rounded-lg border border-neutral-200 p-5">
                <div className="flex items-center justify-between gap-3">
                  <h3 className="text-sm font-semibold">
                    Dati Estratti (Azure AI)
                  </h3>
                  {phase.extraction?.status === 'ok' && (
                    <span className="shrink-0 rounded-full border border-neutral-200 px-2.5 py-0.5 text-[11px] font-medium text-neutral-500">
                      {phase.extraction.data.page_count}{' '}
                      {phase.extraction.data.page_count === 1
                        ? 'pagina'
                        : 'pagine'}
                    </span>
                  )}
                </div>

                {phase.extraction?.status === 'ok' ? (
                  <div className="mt-3 space-y-3">
                    {Object.keys(phase.extraction.data.key_value_pairs).length >
                      0 && (
                      <dl className="space-y-1 text-xs">
                        {Object.entries(
                          phase.extraction.data.key_value_pairs,
                        ).map(([key, value]) => (
                          <div key={key} className="flex gap-2">
                            <dt className="shrink-0 font-medium text-neutral-500">
                              {key}
                            </dt>
                            <dd className="text-neutral-900">{value}</dd>
                          </div>
                        ))}
                      </dl>
                    )}
                    <pre className="max-h-64 overflow-y-auto whitespace-pre-wrap rounded-md border border-neutral-200 bg-neutral-50 p-4 font-mono text-xs leading-relaxed text-neutral-700">
                      {phase.extraction.data.content || '(nessun testo estratto)'}
                    </pre>
                  </div>
                ) : phase.extraction?.status === 'opt-out' ? (
                  <p className="mt-3 text-xs text-neutral-400">
                    Analisi AI disabilitata per tutelare la privacy (Zero Data
                    Leakage). Il documento non ha mai lasciato questo
                    dispositivo.
                  </p>
                ) : (
                  <p className="mt-3 text-xs text-neutral-400">
                    {phase.extraction?.status === 'failed'
                      ? `Estrazione non disponibile: ${phase.extraction.message} Puoi comunque procedere con la notarizzazione dell'hash.`
                      : 'Estrazione non eseguita.'}
                  </p>
                )}
              </section>
            </div>
          )}
        </div>

        {(phase.kind === 'preview' ||
          phase.kind === 'submitting' ||
          (phase.kind === 'error' && phase.hash !== '')) && (
          <div className="mt-6 rounded-lg border border-neutral-200 bg-neutral-50 p-5">
            <div className="flex items-baseline justify-between">
              <h3 className="text-sm font-semibold">Checkout</h3>
              <span className="text-[11px] text-neutral-400">
                Pagamento simulato — nessun addebito reale
              </span>
            </div>

            <dl className="mt-4 space-y-2 text-sm">
              <div className="flex items-baseline justify-between">
                <dt className="text-neutral-500">Costo Rete (Gas)</dt>
                <dd className="font-mono text-neutral-900">
                  {formatUsd(gasCostUsd)}
                </dd>
              </div>
              <div className="flex items-baseline justify-between">
                <dt className="text-neutral-500">Commissione di Servizio</dt>
                <dd className="font-mono text-neutral-900">
                  {formatUsd(SERVICE_FEE_USD)}
                </dd>
              </div>
              <div className="flex items-baseline justify-between border-t border-neutral-200 pt-2 font-semibold text-neutral-900">
                <dt>Totale da Pagare</dt>
                <dd className="font-mono">${totalUsd.toFixed(2)}</dd>
              </div>
            </dl>

            <div className="mt-4">
              <label
                htmlFor="card-number"
                className="text-xs font-medium text-neutral-500"
              >
                Metodo di pagamento
              </label>
              <input
                id="card-number"
                type="text"
                disabled
                readOnly
                value="•••• •••• •••• 4242"
                className="mt-1.5 w-full cursor-not-allowed rounded-lg border border-neutral-200 bg-white px-3 py-2 font-mono text-sm text-neutral-500"
              />
              <p className="mt-1.5 text-[11px] text-neutral-400">
                Powered by Stripe
              </p>
            </div>

            {TURNSTILE_SITEKEY ? (
              <div className="mt-4">
                <Turnstile
                  ref={turnstileRef}
                  siteKey={TURNSTILE_SITEKEY}
                  options={{ theme: 'light', size: 'flexible' }}
                  onSuccess={(token) => setTurnstileToken(token)}
                  onExpire={() => setTurnstileToken(null)}
                  onError={() => setTurnstileToken(null)}
                />
              </div>
            ) : (
              <p className="mt-4 text-xs text-neutral-400">
                Turnstile non configurato (VITE_TURNSTILE_SITEKEY mancante): la
                verifica anti-bot è disabilitata.
              </p>
            )}

            <button
              type="button"
              onClick={handleCheckout}
              disabled={
                isBusy ||
                isProcessingPayment ||
                selectedChainId === null ||
                (TURNSTILE_SITEKEY !== undefined && turnstileToken === null)
              }
              className="mt-4 inline-flex w-full items-center justify-center gap-2 rounded-lg bg-black px-5 py-2.5 text-sm font-medium text-white transition-colors hover:bg-neutral-800 disabled:cursor-not-allowed disabled:opacity-60"
            >
              {isProcessingPayment ? (
                <>
                  <Spinner className="h-4 w-4" />
                  Elaborazione pagamento…
                </>
              ) : phase.kind === 'submitting' ? (
                <>
                  <Spinner className="h-4 w-4" />
                  Attesa conferma da {selectedChain?.name ?? 'rete'}…
                </>
              ) : (
                `Paga $${totalUsd.toFixed(2)} e Notarizza`
              )}
            </button>
          </div>
        )}

        {phase.kind === 'error' && (
          <div
            role="alert"
            className="mt-6 rounded-lg border border-neutral-300 bg-neutral-50 px-4 py-3 text-sm text-neutral-700"
          >
            <span className="font-semibold text-neutral-900">Errore:</span>{' '}
            {phase.message}
            {phase.hash === '' && (
              <button
                type="button"
                onClick={reset}
                className="ml-3 font-medium text-neutral-900 underline underline-offset-2"
              >
                Riprova
              </button>
            )}
          </div>
        )}

        {phase.kind === 'success' && (
          <div className="mt-6 rounded-lg border border-neutral-200 p-5">
            <div className="flex items-center gap-2">
              <svg
                className="h-4 w-4 text-neutral-900"
                fill="none"
                viewBox="0 0 24 24"
                stroke="currentColor"
                strokeWidth={2}
                strokeLinecap="round"
                strokeLinejoin="round"
                aria-hidden="true"
              >
                {phase.result.status === 'pending' ? (
                  <>
                    <circle cx="12" cy="12" r="10" />
                    <path d="M12 6v6l4 2" />
                  </>
                ) : (
                  <path d="M20 6 9 17l-5-5" />
                )}
              </svg>
              <h3 className="text-sm font-semibold">
                {phase.result.status === 'pending'
                  ? 'Transazione inviata'
                  : phase.result.already_anchored
                    ? 'Documento già ancorato'
                    : 'Transazione confermata'}
              </h3>
            </div>
            <p className="mt-2 text-sm text-neutral-600">
              {phase.result.anchored_at === null
                ? 'In attesa di conferma dalla rete. Tra qualche minuto notarizza di nuovo lo stesso file per leggere l’orario di ancoraggio: il registro non crea duplicati.'
                : `Ancorato il ${formatAnchoredAt(phase.result.anchored_at)}.`}
              {phase.result.already_anchored &&
                ' Nessuna nuova transazione: vale la registrazione originale.'}
            </p>
            {phase.result.tx_hash && (
              <p className="mt-2 break-all font-mono text-xs text-neutral-500">
                {phase.result.tx_hash}
              </p>
            )}
            <div className="mt-4 flex items-center gap-5 text-sm">
              {phase.result.explorer_url && (
                <a
                  href={phase.result.explorer_url}
                  target="_blank"
                  rel="noopener noreferrer"
                  className="font-medium text-neutral-900 underline underline-offset-2 hover:text-neutral-600"
                >
                  Verifica sull'explorer
                </a>
              )}
              <button
                type="button"
                onClick={reset}
                className="text-neutral-500 hover:text-neutral-900"
              >
                Notarizza un altro documento
              </button>
            </div>
          </div>
        )}

        <footer className="mt-12 border-t border-neutral-200 pt-4 text-xs text-neutral-400">
          PoC Ancorhash ·{' '}
          {selectedChain
            ? `${selectedChain.name} (chain_id ${selectedChain.chain_id})`
            : 'nessuna rete selezionata'}{' '}
          · relayer gas-sponsored
        </footer>
      </main>
    </div>
  )
}

export default App
