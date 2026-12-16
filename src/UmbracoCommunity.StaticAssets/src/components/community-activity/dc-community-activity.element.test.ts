import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest'
import { createTestContainer, removeTestContainer } from '../../test/test-utils'
import type { DcCommunityActivityElement } from './dc-community-activity.element'

// "A#event" is card A about the topic "event"; "A@ada" is card A by ada.
const card = (label: string) => {
  const [rest, person] = label.split('@')
  const [name, topic] = rest.split('#')
  return `<article class="community-activity__card" data-activity-card${topic ? ` data-activity-topic="${topic}"` : ''}${person ? ` data-activity-person="${person}"` : ''}>${name}</article>`
}

const slot = (name: string, hidden = false) =>
  `<li data-activity-slot${hidden ? ' style="display: none"' : ''}>${card(name)}</li>`

function markup(shown: string[], { hidden = [] as string[], pool = [] as string[] } = {}) {
  return `
    <dc-community-activity data-interval="1000">
      <ul data-activity-grid>
        ${shown.map((n) => slot(n)).join('')}
        ${hidden.map((n) => slot(n, true)).join('')}
      </ul>
      ${pool.length ? `<template data-activity-pool>${pool.map(card).join('')}</template>` : ''}
      <button type="button" data-activity-toggle aria-label="Pause the activity" hidden></button>
    </dc-community-activity>`
}

describe('dc-community-activity', () => {
  let container: HTMLElement

  beforeEach(async () => {
    await import('./dc-community-activity.element')
    container = createTestContainer()
    vi.stubGlobal('matchMedia', (query: string) => ({ matches: false, media: query }))
  })

  afterEach(() => {
    removeTestContainer()
    vi.unstubAllGlobals()
    vi.useRealTimers()
  })

  function render(html: string) {
    container.innerHTML = html
    return container.querySelector<DcCommunityActivityElement>('dc-community-activity')!
  }

  const visibleCards = () =>
    Array.from(container.querySelectorAll<HTMLElement>('[data-activity-slot]'))
      .filter((s) => s.style.display !== 'none')
      .map((s) => s.textContent)
  const allSlotCards = () => Array.from(container.querySelectorAll('[data-activity-slot]'), (s) => s.textContent)
  const toggle = () => container.querySelector<HTMLButtonElement>('[data-activity-toggle]')!

  it('swaps one visible card for one from the pool', async () => {
    const element = render(markup(['A', 'B', 'C'], { pool: ['D'] }))

    await element.swap()

    const shown = visibleCards()
    expect(shown).toHaveLength(3)
    expect(shown).toContain('D')
    expect(shown.filter((c) => ['A', 'B', 'C'].includes(c!))).toHaveLength(2)
  })

  it('puts the card it took out back in the pool, so it can come round again', async () => {
    const element = render(markup(['A'], { pool: ['B'] }))

    await element.swap()
    expect(visibleCards()).toEqual(['B'])

    await element.swap()
    expect(visibleCards()).toEqual(['A'])
  })

  it('swaps in cards from slots the screen is too narrow to show, and parks the old card there', async () => {
    const element = render(markup(['A'], { hidden: ['B'] }))

    await element.swap()

    expect(allSlotCards()).toEqual(['B', 'A'])
    expect(visibleCards()).toEqual(['B'])
  })

  it('shows every waiting card once before any comes back', async () => {
    const element = render(markup(['A'], { pool: ['B', 'C', 'D', 'E'] }))
    const seen: string[] = []

    for (let i = 0; i < 4; i++) {
      await element.swap()
      seen.push(visibleCards()[0]!)
    }

    expect(seen.slice().sort()).toEqual(['B', 'C', 'D', 'E'])
  })

  it('does not swap the same place twice in a row', async () => {
    const element = render(markup(['A', 'B'], { pool: ['C', 'D', 'E', 'F'] }))
    const slots = Array.from(container.querySelectorAll('[data-activity-slot]'))

    let previous = slots.map((s) => s.textContent)
    let lastChanged = -1
    for (let i = 0; i < 6; i++) {
      await element.swap()
      const now = slots.map((s) => s.textContent)
      const changed = now.findIndex((c, index) => c !== previous[index])
      expect(changed).not.toBe(lastChanged)
      lastChanged = changed
      previous = now
    }
  })

  it('varies the transition, never using the same one twice in a row', async () => {
    const element = render(markup(['A', 'B'], { pool: ['C', 'D', 'E', 'F', 'G', 'H'] }))
    const slots = Array.from(container.querySelectorAll<HTMLElement>('[data-activity-slot]'))
    const names: string[] = []

    for (let i = 0; i < 8; i++) {
      const before = slots.map((s) => s.textContent)
      await element.swap()
      const swapped = slots.find((s, index) => s.textContent !== before[index])!
      names.push(swapped.dataset.activityTransition!)
    }

    for (let i = 1; i < names.length; i++) expect(names[i]).not.toBe(names[i - 1])
    expect(new Set(names).size).toBeGreaterThan(1)
  })

  it('never brings in a card about something already on screen', async () => {
    const element = render(markup(['A#cheer', 'B#post', 'C#talk'], { pool: ['D#cheer', 'E#cheer', 'F#other'] }))

    for (let i = 0; i < 12; i++) {
      await element.swap()
      const topics = Array.from(container.querySelectorAll<HTMLElement>('[data-activity-slot] [data-activity-card]'))
        .map((c) => c.dataset.activityTopic)
      expect(new Set(topics).size).toBe(topics.length)
    }
  })

  it('brings in someone not on screen before someone who is', async () => {
    const element = render(markup(['A@bo', 'B@bo'], { pool: ['C@bo', 'D@cy', 'E@bo'] }))

    await element.swap()

    const shown = Array.from(container.querySelectorAll('[data-activity-slot]')).map((s) => s.textContent)
    expect(shown).toContain('D')
  })

  it('swaps a card for one about the same thing in its own slot', async () => {
    const element = render(markup(['A#cheer'], { pool: ['D#cheer'] }))

    await element.swap()

    expect(container.querySelector('[data-activity-slot]')!.textContent).toBe('D')
  })

  it('does nothing and hides the toggle when there is nothing to swap in', async () => {
    const element = render(markup(['A', 'B']))

    await element.swap()

    expect(visibleCards()).toEqual(['A', 'B'])
    expect(toggle().hidden).toBe(true)
    expect(element.running).toBe(false)
  })

  it('swaps by itself every interval and shows the pause button', async () => {
    vi.useFakeTimers()
    render(markup(['A'], { pool: ['B'] }))

    expect(toggle().hidden).toBe(false)
    await vi.advanceTimersByTimeAsync(1000)

    expect(visibleCards()).toEqual(['B'])
  })

  it('pauses and plays with the toggle', async () => {
    vi.useFakeTimers()
    const element = render(markup(['A'], { pool: ['B'] }))

    toggle().click()
    expect(element.running).toBe(false)
    expect(toggle().getAttribute('aria-label')).toBe('Play the activity')
    expect(toggle().classList.contains('is-paused')).toBe(true)
    await vi.advanceTimersByTimeAsync(3000)
    expect(visibleCards()).toEqual(['A'])

    toggle().click()
    expect(element.running).toBe(true)
    expect(toggle().getAttribute('aria-label')).toBe('Pause the activity')
  })

  it('holds still while the pointer is over the cards or focus is inside', () => {
    const element = render(markup(['A'], { pool: ['B'] }))
    const grid = container.querySelector('[data-activity-grid]')!

    grid.dispatchEvent(new Event('pointerenter'))
    expect(element.running).toBe(false)
    grid.dispatchEvent(new Event('pointerleave'))
    expect(element.running).toBe(true)

    container.querySelector('[data-activity-card]')!.dispatchEvent(new FocusEvent('focusin', { bubbles: true }))
    expect(element.running).toBe(false)
  })

  it('starts paused when the visitor prefers reduced motion', () => {
    vi.stubGlobal('matchMedia', (query: string) => ({ matches: query.includes('reduce'), media: query }))
    const element = render(markup(['A'], { pool: ['B'] }))

    expect(element.running).toBe(false)
    expect(toggle().hidden).toBe(false)
    expect(toggle().getAttribute('aria-label')).toBe('Play the activity')
  })
})
