import { createContext, useContext } from 'react'

/**
 * How a link moves to another page of the site: through the History API,
 * without loading the site again. The app provides it, and the links use it.
 */
export const Navigation = createContext<(to: string) => void>(() => {})

export function useNavigate(): (to: string) => void {
  return useContext(Navigation)
}
