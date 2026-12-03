import { useLocation } from 'react-router'

/** Prints the current URL so tests can assert on navigation and query strings. */
export function CurrentLocation() {
  const location = useLocation()
  return <output aria-label="Current location">{location.pathname + location.search}</output>
}
