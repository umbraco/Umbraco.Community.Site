import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest'
import { createTestContainer, removeTestContainer } from '../../test/test-utils'

const map = vi.hoisted(() => ({
  renderMap: vi.fn(),
  markers: new Map<string, HTMLButtonElement>(),
  showPlace: vi.fn(),
  onMarkerClick: undefined as undefined | ((slug: string) => void),
}))

vi.mock('./map-renderer.js', () => ({ renderMap: map.renderMap }))

let observerCallback: IntersectionObserverCallback | undefined

function setUrl(url: string) {
  Object.defineProperty(window, 'location', {
    value: new URL(url, 'http://localhost:3000'),
    writable: true,
  })
}

function markup() {
  return `
    <dc-map class="dc-map-block" data-tiles="/map/test.pmtiles">
      <div class="dc-map-layout">
        <div data-map-canvas hidden></div>
        <div class="dc-map-panel">
          <section data-map-list>
            <ol>
              <li data-place="ku-lighthouse" data-category="main-venue" data-lat="55.7" data-lng="12.6">
                <span data-place-number>01</span>
                <div><h5 data-place-name>KU Lighthouse</h5><p class="dc-map-place__address">Copenhagen</p>
                <p class="dc-map-place__links"><a href="#">Get directions</a></p></div>
              </li>
              <li data-place="nyhavn" data-category="food" data-lat="55.68" data-lng="12.59">
                <span data-place-number>02</span>
                <div><h5 data-place-name>Nyhavn</h5></div>
              </li>
            </ol>
          </section>
          <section data-map-details hidden>
            <button type="button" data-map-back>Back</button>
            <div data-map-details-body></div>
          </section>
        </div>
      </div>
      <p role="status" data-map-status></p>
    </dc-map>`
}

async function render(container: HTMLElement) {
  container.innerHTML = markup()
  observerCallback?.([{ isIntersecting: true } as IntersectionObserverEntry], {} as IntersectionObserver)
  const element = container.querySelector('dc-map')!
  await vi.waitFor(() => expect(element.classList.contains('is-ready') || !element.classList.contains('is-enhanced')).toBe(true))
  return element
}

describe('dc-map', () => {
  let container: HTMLElement
  let replaceState: ReturnType<typeof vi.spyOn>

  beforeEach(async () => {
    globalThis.IntersectionObserver = class {
      constructor(callback: IntersectionObserverCallback) { observerCallback = callback }
      observe() {}
      unobserve() {}
      disconnect() {}
      takeRecords() { return [] }
    } as unknown as typeof IntersectionObserver

    map.markers.clear()
    map.showPlace.mockClear()
    map.renderMap.mockReset()
    map.renderMap.mockImplementation(async (_canvas: HTMLElement, options: { places: { slug: string; name: string }[]; onMarkerClick: (slug: string) => void }) => {
      map.onMarkerClick = options.onMarkerClick
      for (const place of options.places) {
        const button = document.createElement('button')
        button.setAttribute('aria-label', place.name)
        map.markers.set(place.slug, button)
      }
      return { marker: (slug: string) => map.markers.get(slug), showPlace: map.showPlace, showAll: vi.fn(), highlight: vi.fn(), destroy: vi.fn() }
    })

    replaceState = vi.spyOn(window.history, 'replaceState').mockImplementation(() => {})
    setUrl('/page')
    await import('./dc-map.element')
    container = createTestContainer()
  })

  afterEach(() => {
    removeTestContainer()
    replaceState.mockRestore()
  })

  it('reads the places from the list', async () => {
    await render(container)
    const options = map.renderMap.mock.calls[0][1]
    expect(options.tiles).toBe('/map/test.pmtiles')
    expect(options.places).toEqual([
      { slug: 'ku-lighthouse', name: 'KU Lighthouse', number: '01', category: 'main-venue', categoryLabel: '', lat: 55.7, lng: 12.6 },
      { slug: 'nyhavn', name: 'Nyhavn', number: '02', category: 'food', categoryLabel: '', lat: 55.68, lng: 12.59 },
    ])
  })

  it('shows the map and turns place names into buttons', async () => {
    const element = await render(container)
    expect(element.querySelector<HTMLElement>('[data-map-canvas]')!.hidden).toBe(false)
    const button = element.querySelector<HTMLButtonElement>('[data-map-select="nyhavn"]')!
    expect(button.textContent).toBe('Nyhavn')
    expect(button.closest('h5')).not.toBeNull()
  })

  it('opens the details from the list, then goes back', async () => {
    const element = await render(container)
    const button = element.querySelector<HTMLButtonElement>('[data-map-select="ku-lighthouse"]')!
    button.click()

    const details = element.querySelector<HTMLElement>('[data-map-details]')!
    expect(details.hidden).toBe(false)
    expect(element.querySelector<HTMLElement>('[data-map-list]')!.hidden).toBe(true)
    expect(document.activeElement?.textContent).toBe('KU Lighthouse')
    expect(details.querySelector('.dc-map-place__address')!.textContent).toBe('Copenhagen')
    expect(element.querySelector('li[data-place="ku-lighthouse"]')!.classList.contains('is-selected')).toBe(true)
    expect(map.markers.get('ku-lighthouse')!.classList.contains('is-selected')).toBe(true)
    expect(map.markers.get('ku-lighthouse')!.getAttribute('aria-pressed')).toBe('true')
    expect(map.showPlace).toHaveBeenCalledWith('ku-lighthouse', true)
    expect(element.querySelector('[data-map-status]')!.textContent).toBe('Showing KU Lighthouse')
    expect((replaceState.mock.calls.at(-1)![2] as URL).searchParams.get('place')).toBe('ku-lighthouse')

    element.querySelector<HTMLButtonElement>('[data-map-back]')!.click()
    expect(details.hidden).toBe(true)
    expect(element.querySelector<HTMLElement>('[data-map-list]')!.hidden).toBe(false)
    expect(document.activeElement).toBe(button)
    expect(map.markers.get('ku-lighthouse')!.classList.contains('is-selected')).toBe(false)
    expect((replaceState.mock.calls.at(-1)![2] as URL).searchParams.has('place')).toBe(false)
  })

  it('selects a place from its pin and returns focus to the pin', async () => {
    const element = await render(container)
    const marker = map.markers.get('nyhavn')!
    element.append(marker)
    map.onMarkerClick!('nyhavn')
    expect(element.querySelector('li[data-place="nyhavn"]')!.classList.contains('is-selected')).toBe(true)

    element.querySelector<HTMLElement>('[data-map-details]')!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }))
    expect(document.activeElement).toBe(marker)
  })

  it('opens the place from the url without moving focus or animating', async () => {
    setUrl('/page?place=nyhavn')
    const element = await render(container)
    expect(element.querySelector<HTMLElement>('[data-map-details]')!.hidden).toBe(false)
    expect(map.showPlace).toHaveBeenCalledWith('nyhavn', false)
    expect(document.activeElement).toBe(document.body)
  })

  it('ignores an unknown place in the url', async () => {
    setUrl('/page?place=atlantis')
    const element = await render(container)
    expect(element.querySelector<HTMLElement>('[data-map-details]')!.hidden).toBe(true)
  })

  it('keeps the list as it is when the map fails', async () => {
    vi.spyOn(console, 'warn').mockImplementation(() => {})
    map.renderMap.mockRejectedValue(new Error('no WebGL'))
    const element = await render(container)
    expect(element.classList.contains('is-enhanced')).toBe(false)
    expect(element.querySelector<HTMLElement>('[data-map-canvas]')!.hidden).toBe(true)
    expect(element.querySelector('[data-map-select]')).toBeNull()
  })
})
