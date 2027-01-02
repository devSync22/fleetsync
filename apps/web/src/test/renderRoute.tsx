import type { ReactElement } from 'react'
import { render } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router'
import { CurrentLocation } from './CurrentLocation'

/**
 * Renders one page at `url`, matched by `path`, inside a memory router.
 * Returns a userEvent instance for interactions.
 */
export function renderRoute(element: ReactElement, { path, url }: { path: string; url?: string }) {
  const user = userEvent.setup()
  render(
    <MemoryRouter initialEntries={[url ?? path]}>
      <Routes>
        <Route
          path={path}
          element={
            <>
              {element}
              <CurrentLocation />
            </>
          }
        />
      </Routes>
    </MemoryRouter>,
  )
  return user
}

/**
 * The mock services read `?mock=error|empty` from window.location (not the router),
 * so tests set it there and reset it afterwards.
 */
export function setMockScenario(scenario: 'error' | 'empty' | null) {
  window.history.replaceState({}, '', scenario ? `/?mock=${scenario}` : '/')
}
