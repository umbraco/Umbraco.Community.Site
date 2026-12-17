import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest'
import { createTestContainer, removeTestContainer } from '../../test/test-utils'

const map = vi.hoisted(() => ({
  renderMap: vi.fn(),
  markers: new Map<string, HTMLButtonElement>(),
  showPlace: vi.fn(),
  setSelected: vi.fn(),
  showAll: vi.fn(),
  onMarkerClick: undefined as undefined | ((slug: string) => void),
  onBack: undefined as undefined | (() => void),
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
            <div class="dc-map-places__group"><h4>Main venue</h4><ol>
              <li data-place="ku-lighthouse" data-category="main-venue" data-lat="55.7" data-lng="12.6">
                <span data-place-number>01</span>
                <div class="dc-map-place__body"><h5 data-place-name>KU Lighthouse</h5><p class="dc-map-place__address">Copenhagen</p>
                <p class="dc-map-place__links"><a href="#">Get directions</a></p></div>
              </li></ol></div>
            <div class="dc-map-places__group"><h4>Food</h4><ol>
              <li data-place="nyhavn" data-category="food" data-lat="55.68" data-lng="12.59">
                <span data-place-number>02</span>
                <div class="dc-map-place__body"><h5 data-place-name>Nyhavn</h5><p class="dc-map-place__address">Strandgade 1, Copenhagen</p></div>
              </li>
            </ol></div>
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
    map.setSelected.mockClear()
    map.showAll.mockClear()
    map.renderMap.mockReset()
    map.renderMap.mockImplementation(async (_canvas: HTMLElement, options: { places: { slug: string; name: string }[]; onMarkerClick: (slug: string) => void; onBack: () => void }) => {
      map.onMarkerClick = options.onMarkerClick
      map.onBack = options.onBack
      for (const place of options.places) {
        const button = document.createElement('button')
        button.setAttribute('aria-label', place.name)
        map.markers.set(place.slug, button)
      }
      return { marker: (slug: string) => map.markers.get(slug), showPlace: map.showPlace, showAll: map.showAll, setSelected: map.setSelected, highlight: vi.fn(), destroy: vi.fn() }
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
      { slug: 'ku-lighthouse', name: 'KU Lighthouse', number: '01', category: 'main-venue', categoryLabel: 'Main venue', lat: 55.7, lng: 12.6 },
      { slug: 'nyhavn', name: 'Nyhavn', number: '02', category: 'food', categoryLabel: 'Food', lat: 55.68, lng: 12.59 },
    ])
  })

  it('turns places into buttons that expand their details', async () => {
    const element = await render(container)
    expect(element.querySelector<HTMLElement>('[data-map-canvas]')!.hidden).toBe(false)
    const button = element.querySelector<HTMLButtonElement>('[data-map-select="nyhavn"]')!
    expect(button.closest('h5')).not.toBeNull()
    expect(button.querySelector('.dc-map-place__name')!.textContent).toBe('Nyhavn')
    expect(button.querySelector('.dc-map-place__meta')!.textContent).toBe('Food · Strandgade 1')
    expect(button.getAttribute('aria-expanded')).toBe('false')
    const more = element.querySelector(`#${button.getAttribute('aria-controls')}`)!
    expect(more.querySelector('.dc-map-place__walk')!.textContent).toMatch(/^About \d+ minutes on foot from KU Lighthouse\.$/)
    expect(element.querySelector('li[data-place="ku-lighthouse"] .dc-map-place__walk')!.textContent).toBe('The main venue.')
  })

  it('selects a place from the list, then deselects it on a second click', async () => {
    const element = await render(container)
    const button = element.querySelector<HTMLButtonElement>('[data-map-select="ku-lighthouse"]')!
    button.click()

    expect(button.getAttribute('aria-expanded')).toBe('true')
    expect(element.querySelector('li[data-place="ku-lighthouse"]')!.classList.contains('is-selected')).toBe(true)
    expect(map.markers.get('ku-lighthouse')!.getAttribute('aria-pressed')).toBe('true')
    expect(map.showPlace).toHaveBeenCalledWith('ku-lighthouse', true)
    expect(map.setSelected).toHaveBeenLastCalledWith('ku-lighthouse')
    expect(element.querySelector('[data-map-status]')!.textContent).toBe('Showing KU Lighthouse')
    expect((replaceState.mock.calls.at(-1)![2] as URL).searchParams.get('place')).toBe('ku-lighthouse')
    expect(element.querySelector('[data-map-google]')!.getAttribute('aria-label')).toBe('Open KU Lighthouse in Google Maps (opens in a new tab)')

    button.click()
    expect(button.getAttribute('aria-expanded')).toBe('false')
    expect(map.markers.get('ku-lighthouse')!.classList.contains('is-selected')).toBe(false)
    expect(map.setSelected).toHaveBeenLastCalledWith(undefined)
    expect((replaceState.mock.calls.at(-1)![2] as URL).searchParams.has('place')).toBe(false)
  })

  it('selects a place from its pin and returns focus to the pin on Escape', async () => {
    const element = await render(container)
    const marker = map.markers.get('nyhavn')!
    element.append(marker)
    map.onMarkerClick!('nyhavn')
    expect(element.querySelector('li[data-place="nyhavn"]')!.classList.contains('is-selected')).toBe(true)

    element.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }))
    expect(element.querySelector('li[data-place="nyhavn"]')!.classList.contains('is-selected')).toBe(false)
    expect(document.activeElement).toBe(marker)
  })

  it('selects the main venue from the back button', async () => {
    const element = await render(container)
    element.querySelector<HTMLButtonElement>('[data-map-select="nyhavn"]')!.click()
    map.onBack!()
    expect(element.querySelector('li[data-place="nyhavn"]')!.classList.contains('is-selected')).toBe(false)
    expect(element.querySelector('li[data-place="ku-lighthouse"]')!.classList.contains('is-selected')).toBe(true)
    expect(map.showPlace).toHaveBeenLastCalledWith('ku-lighthouse', expect.any(Boolean))
  })

  it('opens the place from the url without moving focus or animating', async () => {
    setUrl('/page?place=nyhavn')
    const element = await render(container)
    expect(element.querySelector('li[data-place="nyhavn"]')!.classList.contains('is-selected')).toBe(true)
    expect(map.showPlace).toHaveBeenCalledWith('nyhavn', false)
    expect(document.activeElement).toBe(document.body)
  })

  it('ignores an unknown place in the url', async () => {
    setUrl('/page?place=atlantis')
    const element = await render(container)
    expect(element.querySelector('li.is-selected')).toBeNull()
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

describe('walkingMinutes', () => {
  it('estimates the walk from the straight-line distance', async () => {
    const { walkingMinutes } = await import('./dc-map.element')
    const from = { slug: 'a', name: 'A', number: '01', category: 'venue', categoryLabel: '', lat: 55.6, lng: 12.5 }
    expect(walkingMinutes(from, { ...from, lat: 55.6 + 0.009 })).toBe(16)
    expect(walkingMinutes(from, from)).toBe(1)
  })
})
