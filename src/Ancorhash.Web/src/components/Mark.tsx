/**
 * The mark of Ancorhash: a hash sign with its middle cell taken. It takes the colour of the text around it, and
 * says nothing to a screen reader: the name is next to it.
 */
export function Mark({ className }: { className?: string }) {
  return (
    <svg viewBox="0 0 40 40" aria-hidden="true" focusable="false" className={className}>
      <path
        fill="currentColor"
        d="M10 0h5v10h10V0h5v10h10v5H30v10h10v5H30v10h-5V30H15v10h-5V30H0v-5h10V15H0v-5h10z"
      />
    </svg>
  )
}
