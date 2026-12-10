import { useRef, useState } from 'react'

/**
 * Where a file is chosen or dropped: a button with a label, so that it works
 * with the keyboard and a screen reader names it. The files stay in the
 * browser: the page gets them, and nothing here sends them anywhere.
 */
export function FileDrop({
  label,
  hint,
  multiple = false,
  disabled = false,
  onFiles,
}: {
  label: string
  hint?: string
  /** Whether the file dialog lets more than one file be chosen. A drop can always carry several. */
  multiple?: boolean
  disabled?: boolean
  onFiles: (files: File[]) => void
}) {
  const input = useRef<HTMLInputElement>(null)
  const [over, setOver] = useState(false)
  return (
    <>
      <button
        type="button"
        disabled={disabled}
        onClick={() => input.current?.click()}
        onDragOver={(event) => {
          event.preventDefault()
          event.dataTransfer.dropEffect = 'copy'
          setOver(true)
        }}
        onDragLeave={() => setOver(false)}
        onDrop={(event) => {
          event.preventDefault()
          setOver(false)
          onFiles(Array.from(event.dataTransfer.files))
        }}
        className={
          'flex w-full cursor-pointer flex-col items-center gap-1 rounded-md border-2 border-dashed px-4 py-6 text-center ' +
          'hover:border-neutral-950 hover:bg-neutral-100 disabled:cursor-not-allowed disabled:border-neutral-400 ' +
          'disabled:bg-white disabled:text-neutral-500 ' +
          (over ? 'border-solid border-neutral-950 bg-neutral-100' : 'border-neutral-500')
        }
      >
        {/* The texts take no pointer events: a drag over them stays a drag over the button. */}
        <span className="pointer-events-none font-semibold">{label}</span>
        {hint !== undefined && <span className="pointer-events-none text-sm text-neutral-700">{hint}</span>}
      </button>
      <input
        ref={input}
        type="file"
        hidden
        tabIndex={-1}
        multiple={multiple}
        disabled={disabled}
        onChange={(event) => {
          onFiles(Array.from(event.target.files ?? []))
          // So that choosing the same file again is a change.
          event.target.value = ''
        }}
      />
    </>
  )
}
