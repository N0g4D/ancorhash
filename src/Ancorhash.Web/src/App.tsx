/**
 * A placeholder while the two pages of the site are written: what Ancorhash
 * is, in one sentence, and where the code is. The library the pages will use
 * is in src/lib.
 */
function App() {
  return (
    <main className="mx-auto min-h-screen max-w-3xl bg-white px-6 py-12 font-sans text-neutral-900 antialiased">
      <h1 className="text-lg font-bold tracking-tight">Ancorhash</h1>
      <p className="mt-6 text-2xl font-bold tracking-tight">
        Proof of what an automated process produced, and when.
      </p>
      <p className="mt-4 text-sm leading-relaxed text-neutral-600">
        This site is being rebuilt. Until the demo and the page to verify a
        receipt are here, the repository has the code, sample outputs with
        their receipts, and a script to verify them.
      </p>
      <p className="mt-4 text-sm">
        <a
          className="font-medium text-neutral-900 underline underline-offset-2 hover:text-neutral-600"
          href="https://github.com/N0g4D/ancorhash"
        >
          View on GitHub
        </a>
      </p>
    </main>
  )
}

export default App
