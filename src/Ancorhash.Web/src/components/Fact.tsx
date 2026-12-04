import type { ReactNode } from 'react'

/** One thing the page knows, under its name: an entry of a description list. */
export function Fact({ name, children }: { name: string; children: ReactNode }) {
  return (
    <div>
      <dt className="text-sm font-semibold">{name}</dt>
      <dd className="leading-relaxed">{children}</dd>
    </div>
  )
}
