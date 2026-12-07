import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest'
import { createTestContainer, removeTestContainer } from '../../test/test-utils'
import type { DcCommunityActivityElement } from './dc-community-activity.element'

const api = '/api/community-activity/11111111-1111-1111-1111-111111111111'

const day = (date: string, entries: string[]) => `
  <section class="community-activity__day">
    <h3 id="activity-${date}" tabindex="-1">${date}</h3>
    <ol>${entries.map((e) => `<li class="community-activity__entry">${e}</li>`).join('')}</ol>
  </section>`

const moreFor = (date: string) =>
  `<a href="/hub/?activity-before=${date}#activity" data-activity-more-link data-api-url="${api}?before=${date}&take=10">Load more</a>`

const page = (days: string, more: string) => `
  <div data-activity-days>${days}</div>
  <div data-activity-more>${more}</div>`

const markup = `
  <dc-community-activity>
    <p role="status" data-activity-status></p>
    ${page(day('2026-12-07', ['Ada published a blog post']), moreFor('2026-12-07'))}
  </dc-community-activity>`

function respondWith(html: string, ok = true) {
  return vi.fn(async (_url: string, _init?: RequestInit) => ({ ok, status: ok ? 200 : 500, text: async () => html }) as Response)
}

describe('dc-community-activity', () => {
  let container: HTMLElement
  let element: DcCommunityActivityElement

  beforeEach(async () => {
    await import('./dc-community-activity.element')
    container = createTestContainer()
    container.innerHTML = markup
    element = container.querySelector('dc-community-activity')!
  })

  afterEach(() => {
    removeTestContainer()
    vi.unstubAllGlobals()
  })

  const moreLink = () => container.querySelector<HTMLAnchorElement>('[data-activity-more-link]')
  const entries = () => Array.from(container.querySelectorAll('.community-activity__entry')).map((e) => e.textContent)
  const status = () => container.querySelector('[data-activity-status]')!.textContent

  it('appends the next page from the API, swaps the Load more link, focuses the new day and announces it', async () => {
    const fetchMock = respondWith(page(
      day('2026-12-05', ['Bo merged 2 pull requests', 'Cy took part in an event']),
      moreFor('2026-12-05')))
    vi.stubGlobal('fetch', fetchMock)

    moreLink()!.click()
    await vi.waitFor(() => expect(entries()).toHaveLength(3))

    expect(fetchMock).toHaveBeenCalledWith(`${api}?before=2026-12-07&take=10`, expect.anything())
    expect(entries()).toEqual(['Ada published a blog post', 'Bo merged 2 pull requests', 'Cy took part in an event'])
    expect(moreLink()!.dataset.apiUrl).toContain('before=2026-12-05')
    expect(document.activeElement?.id).toBe('activity-2026-12-05')
    expect(status()).toBe('2 more entries loaded.')
    expect(container.querySelector('[data-activity-days]')!.hasAttribute('aria-busy')).toBe(false)
  })

  it('removes the Load more link on the last page', async () => {
    vi.stubGlobal('fetch', respondWith(page(day('2026-12-01', ['Dee posted on the forum']), '')))

    moreLink()!.click()
    await vi.waitFor(() => expect(entries()).toHaveLength(2))

    expect(moreLink()).toBeNull()
  })

  it('follows the link when the next page cannot be fetched', async () => {
    vi.stubGlobal('fetch', respondWith('', false))
    const assign = vi.fn()
    vi.stubGlobal('location', { ...window.location, assign })

    await element.loadMore(moreLink()!)

    expect(assign).toHaveBeenCalledWith(moreLink()!.href)
    expect(entries()).toHaveLength(1)
  })
})
