import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest'
import { createTestContainer, removeTestContainer } from '../../test/test-utils'
import { SEARCH_DELAY_MS, type DcProfileDirectoryElement } from './dc-profile-directory.element'

const results = (inner: string) => `<div data-directory-results>${inner}</div>`

const markup = `
  <dc-profile-directory>
    <form method="get" action="/people/" data-directory-form>
      <input type="search" name="q" value="" />
      <input type="checkbox" name="mvp" value="1" />
      <button type="submit">Search</button>
    </form>
    <p role="status" data-directory-status></p>
    ${results('<p data-directory-count>3 people</p><ul><li>Ada</li><li>Bo</li><li>Cy</li></ul>')}
  </dc-profile-directory>`

function respondWith(html: string, ok = true) {
  return vi.fn(async () => ({ ok, status: ok ? 200 : 500, text: async () => html }) as Response)
}

describe('dc-profile-directory', () => {
  let container: HTMLElement
  let element: DcProfileDirectoryElement
  const replaceState = vi.spyOn(history, 'replaceState')

  beforeEach(async () => {
    await import('./dc-profile-directory.element')
    container = createTestContainer()
    container.innerHTML = markup
    element = container.querySelector('dc-profile-directory')!
    replaceState.mockClear()
  })

  afterEach(() => {
    removeTestContainer()
    vi.unstubAllGlobals()
    vi.useRealTimers()
  })

  const search = () => container.querySelector<HTMLInputElement>('input[type="search"]')!
  const mvp = () => container.querySelector<HTMLInputElement>('input[type="checkbox"]')!

  it('marks itself live so the Search button can be hidden', () => {
    expect(element.classList.contains('is-live')).toBe(true)
  })

  it('builds the address from the form, leaving out empty values and the page', () => {
    search().value = '  ada '
    expect(element.url().pathname).toBe('/people/')
    expect(element.url().search).toBe('?q=ada')

    mvp().checked = true
    expect(element.url().search).toBe('?q=ada&mvp=1')

    search().value = ''
    expect(element.url().search).toBe('?mvp=1')
  })

  it('swaps in the fetched results, updates the address and announces the count', async () => {
    const fetch = respondWith(`<html><body>${results('<p data-directory-count>1 person found for “ada”</p><ul><li>Ada</li></ul>')}</body></html>`)
    vi.stubGlobal('fetch', fetch)
    search().value = 'ada'

    await element.refresh()

    expect(String((fetch.mock.calls[0] as unknown[])[0])).toContain('/people/?q=ada')
    expect(container.querySelectorAll('[data-directory-results] li')).toHaveLength(1)
    expect(container.querySelector('[data-directory-status]')!.textContent).toBe('1 person found for “ada”')
    expect(String(replaceState.mock.calls[0][2])).toContain('/people/?q=ada')
    expect(container.querySelector('[data-directory-results]')!.hasAttribute('aria-busy')).toBe(false)
  })

  it('waits until typing stops before searching', async () => {
    vi.useFakeTimers()
    const fetch = respondWith(results('<p data-directory-count>0</p>'))
    vi.stubGlobal('fetch', fetch)

    search().value = 'a'
    search().dispatchEvent(new Event('input', { bubbles: true }))
    search().value = 'ad'
    search().dispatchEvent(new Event('input', { bubbles: true }))
    expect(fetch).not.toHaveBeenCalled()

    await vi.advanceTimersByTimeAsync(SEARCH_DELAY_MS)
    expect(fetch).toHaveBeenCalledTimes(1)
    expect(String((fetch.mock.calls[0] as unknown[])[0])).toContain('q=ad')
  })

  it('searches straight away when the MVP box changes or the form is submitted', () => {
    const fetch = respondWith(results(''))
    vi.stubGlobal('fetch', fetch)

    mvp().checked = true
    mvp().dispatchEvent(new Event('change', { bubbles: true }))
    container.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }))

    expect(fetch).toHaveBeenCalledTimes(2)
  })

  it('loads the page normally when the fetch fails', async () => {
    vi.stubGlobal('fetch', respondWith('', false))
    const assign = vi.fn()
    vi.stubGlobal('location', { ...window.location, href: window.location.href, pathname: '/people/', assign })
    search().value = 'ada'

    await element.refresh()

    expect(assign).toHaveBeenCalledWith(expect.stringContaining('/people/?q=ada'))
    expect(container.querySelectorAll('[data-directory-results] li')).toHaveLength(3)
  })
})
