import { customElement } from "lit/decorators.js";

const elementName = "dc-community-activity";

/** How long a card stays before the next swap, unless the element has a `data-interval` (ms). */
const defaultInterval = 4000;

/** What a card is about (`data-activity-topic`, set by the server); a card without one has a topic of its own. */
const topicOf = (card: Element | null) => (card as HTMLElement | null)?.dataset.activityTopic || card;

/** Whose card it is (`data-activity-person`, set by the server); a card without one is nobody else's. */
const personOf = (card: Element | null) => (card as HTMLElement | null)?.dataset.activityPerson || card;

/** The most an incoming card waits for its pictures before it's swapped in anyway. */
const pictureWait = 1500;

const settle = "cubic-bezier(0.2, 0.8, 0.2, 1)";

/** How one card leaves and the next arrives. */
interface Transition {
    name: string;
    out: Keyframe[];
    outDuration: number;
    outEasing: string;
    in: Keyframe[];
    inDuration: number;
    inEasing?: string;
}

/**
 * The ways a card can be swapped, one picked at random each time (never the same twice in a row), so the wall keeps a
 * little variety without getting busy. All are short and stay inside the card's own slot.
 */
export const transitions: readonly Transition[] = [
    {
        // Blurs away, and the next one rises into focus.
        name: "focus",
        out: [{ opacity: 1, transform: "none", filter: "blur(0)" }, { opacity: 0, transform: "scale(0.96)", filter: "blur(6px)" }],
        outDuration: 450,
        outEasing: "ease-in",
        in: [{ opacity: 0, transform: "translateY(16px) scale(0.97)", filter: "blur(6px)" }, { opacity: 1, transform: "none", filter: "blur(0)" }],
        inDuration: 650,
    },
    {
        // Turns over like a card on a table.
        name: "flip",
        out: [{ transform: "perspective(1200px) rotateY(0deg)", opacity: 1 }, { transform: "perspective(1200px) rotateY(90deg)", opacity: 0.6 }],
        outDuration: 320,
        outEasing: "ease-in",
        in: [{ transform: "perspective(1200px) rotateY(-90deg)", opacity: 0.6 }, { transform: "perspective(1200px) rotateY(0deg)", opacity: 1 }],
        inDuration: 480,
        inEasing: "cubic-bezier(0.2, 0.9, 0.3, 1.15)",
    },
    {
        // Slides up and out; the next one follows from below.
        name: "slide",
        out: [{ transform: "translateY(0)", opacity: 1 }, { transform: "translateY(-28px)", opacity: 0 }],
        outDuration: 380,
        outEasing: "ease-in",
        in: [{ transform: "translateY(28px)", opacity: 0 }, { transform: "translateY(0)", opacity: 1 }],
        inDuration: 600,
    },
    {
        // Gently grows and fades; the next one pops in from a little smaller.
        name: "pop",
        out: [{ transform: "scale(1)", opacity: 1 }, { transform: "scale(1.04)", opacity: 0 }],
        outDuration: 350,
        outEasing: "ease-in",
        in: [{ transform: "scale(0.88)", opacity: 0 }, { transform: "scale(1.02)", opacity: 1, offset: 0.7 }, { transform: "scale(1)", opacity: 1 }],
        inDuration: 600,
        inEasing: "ease-out",
    },
];

/**
 * The Community activity block's wall of cards. The server renders the newest cards in [data-activity-slot]s and the
 * rest in a `<template data-activity-pool>`; every few seconds this swaps the card in one random visible slot for a
 * waiting one: a card from the pool, or one in a slot the screen is too narrow to show. Cards that haven't been shown
 * yet go first, so the whole pool comes round before any card returns. The slot just swapped is skipped next time,
 * and each swap uses one of the {@link transitions} at random, never the same one twice in a row. A card never comes in
 * while another card about the same thing (its `data-activity-topic`) is on screen, and cards of someone not on screen
 * (`data-activity-person`) go first, else ones of someone not right beside the slot.
 *
 * It pauses while the pointer is over the cards, while focus is inside, while the block is off screen and while the
 * tab is hidden. The [data-activity-toggle] button pauses and plays it (WCAG 2.2.2); it's only shown when there is
 * something to swap in. With `prefers-reduced-motion` it starts paused, and swaps without animation once played.
 * Nothing is announced: the cards are a calm backdrop, not news.
 */
@customElement(elementName)
export class DcCommunityActivityElement extends HTMLElement {
    #pool: HTMLElement[] = [];
    #lastShown = new WeakMap<Element, number>();
    #lastSlot?: Element;
    #lastTransition?: Transition;
    #timer?: ReturnType<typeof setTimeout>;
    #observer?: IntersectionObserver;
    #toggle?: HTMLButtonElement | null;
    #reducedMotion = false;
    #userPaused = false;
    #hovered = false;
    #focused = false;
    #inView = true;
    #canSwap = false;
    #swapping = false;

    connectedCallback() {
        const template = this.querySelector<HTMLTemplateElement>("template[data-activity-pool]");
        this.#pool = template ? Array.from(template.content.children) as HTMLElement[] : [];
        template?.remove();

        this.#reducedMotion = window.matchMedia?.("(prefers-reduced-motion: reduce)").matches ?? false;
        this.#userPaused = this.#reducedMotion;

        this.#toggle = this.querySelector<HTMLButtonElement>("[data-activity-toggle]");
        this.#toggle?.addEventListener("click", this.#onToggle);

        const grid = this.#grid;
        grid?.addEventListener("pointerenter", this.#onPointerEnter);
        grid?.addEventListener("pointerleave", this.#onPointerLeave);
        this.addEventListener("focusin", this.#onFocusIn);
        this.addEventListener("focusout", this.#onFocusOut);
        document.addEventListener("visibilitychange", this.#update);
        window.addEventListener("resize", this.#onResize);

        if ("IntersectionObserver" in window) {
            this.#observer = new IntersectionObserver(([entry]) => {
                this.#inView = entry?.isIntersecting ?? true;
                this.#update();
            });
            this.#observer.observe(this);
        }

        this.#onResize();
    }

    disconnectedCallback() {
        clearTimeout(this.#timer);
        this.#observer?.disconnect();
        this.#toggle?.removeEventListener("click", this.#onToggle);
        this.#grid?.removeEventListener("pointerenter", this.#onPointerEnter);
        this.#grid?.removeEventListener("pointerleave", this.#onPointerLeave);
        this.removeEventListener("focusin", this.#onFocusIn);
        this.removeEventListener("focusout", this.#onFocusOut);
        document.removeEventListener("visibilitychange", this.#update);
        window.removeEventListener("resize", this.#onResize);
    }

    /** True while the wall swaps cards by itself. */
    get running() {
        return this.#canSwap && !this.#userPaused && !this.#hovered && !this.#focused && this.#inView && !document.hidden;
    }

    /** Swaps one card now, whether running or not. Resolves once the new card is in. */
    async swap() {
        if (this.#swapping) return;
        const slots = this.#slots;
        const visible = slots.filter(isShown);
        const waiting = [...this.#pool, ...slots.filter((s) => !isShown(s)).map((s) => s.firstElementChild as HTMLElement | null)]
            .filter((card): card is HTMLElement => card !== null);
        if (visible.length === 0 || waiting.length === 0) return;

        const choices = visible.length > 1 ? visible.filter((s) => s !== this.#lastSlot) : visible;
        const slot = pick(choices);
        const outgoing = slot.firstElementChild as HTMLElement | null;
        if (!outgoing) return;
        // Cards about the same thing (four people at one event) never share the screen: the incoming card's topic must
        // not be on any card that stays. If every waiting card repeats one, there's nothing to swap in this time.
        const staying = visible.filter((s) => s !== slot).map((s) => s.firstElementChild);
        const onScreen = new Set(staying.map(topicOf));
        const fresh = waiting.filter((card) => !onScreen.has(topicOf(card)));
        if (fresh.length === 0) return;
        // Then someone not on screen yet, or at least not in a slot right beside, above or below this one.
        const people = new Set(staying.map(personOf));
        const neighbours = new Set(this.#neighbours(visible, slot).map((s) => personOf(s.firstElementChild)));
        const newPerson = fresh.filter((card) => !people.has(personOf(card)));
        const notBeside = fresh.filter((card) => !neighbours.has(personOf(card)));
        const incoming = this.#pickIncoming(newPerson.length > 0 ? newPerson : notBeside.length > 0 ? notBeside : fresh);

        const transition = pick(transitions.filter((t) => t !== this.#lastTransition));
        this.#lastTransition = transition;
        slot.dataset.activityTransition = transition.name;

        this.#swapping = true;
        try {
            await this.#picturesOf(incoming);
            await this.#animate(outgoing, transition.out, transition.outDuration, transition.outEasing);

            // The outgoing card takes the incoming one's place: its hidden slot, or the pool.
            const from = incoming.parentElement?.matches("[data-activity-slot]") ? incoming.parentElement : null;
            if (from) {
                from.append(outgoing);
            } else {
                this.#pool.splice(this.#pool.indexOf(incoming), 1);
                outgoing.remove();
                this.#pool.push(outgoing);
            }
            this.#lastShown.set(outgoing, Date.now());
            this.#lastShown.set(incoming, Date.now());

            incoming.classList.add("is-arriving");
            slot.append(incoming);
            this.#lastSlot = slot;
            await this.#animate(incoming, transition.in, transition.inDuration, transition.inEasing ?? settle);
            setTimeout(() => incoming.classList.remove("is-arriving"), 2400);
        } finally {
            this.#swapping = false;
        }
    }

    get #grid() {
        return this.querySelector<HTMLElement>("[data-activity-grid]");
    }

    get #slots() {
        return Array.from(this.querySelectorAll<HTMLElement>("[data-activity-slot]"));
    }

    /**
     * A random card that hasn't been shown yet; once all have, a random one of the half shown longest ago, so the pool
     * comes round fairly without a fixed order.
     */
    #pickIncoming(waiting: HTMLElement[]) {
        const unseen = waiting.filter((card) => !this.#lastShown.has(card));
        if (unseen.length > 0) return pick(unseen);
        const sorted = [...waiting].sort((a, b) => this.#lastShown.get(a)! - this.#lastShown.get(b)!);
        return pick(sorted.slice(0, Math.ceil(sorted.length / 2)));
    }

    /** The visible slots right beside, above and below `slot`, by the grid's current number of columns. */
    #neighbours(visible: HTMLElement[], slot: HTMLElement) {
        const grid = this.#grid;
        const columns = grid ? Math.max(1, getComputedStyle(grid).gridTemplateColumns.split(" ").filter(Boolean).length) : 1;
        const index = visible.indexOf(slot);
        const column = index % columns;
        return [
            column > 0 ? visible[index - 1] : undefined,
            column < columns - 1 ? visible[index + 1] : undefined,
            visible[index - columns],
            visible[index + columns],
        ].filter((s): s is HTMLElement => s !== undefined);
    }

    /** Starts the card's pictures loading and waits (a little) for them, so it doesn't arrive blank. */
    async #picturesOf(card: HTMLElement) {
        const images = Array.from(card.querySelectorAll("img"));
        if (images.length === 0) return;
        images.forEach((img) => (img.loading = "eager"));
        await Promise.race([
            Promise.all(images.map((img) => (typeof img.decode === "function" ? img.decode().catch(() => undefined) : undefined))),
            new Promise((resolve) => setTimeout(resolve, pictureWait)),
        ]);
    }

    async #animate(element: HTMLElement, keyframes: Keyframe[], duration: number, easing: string) {
        if (this.#reducedMotion || typeof element.animate !== "function") return;
        await element.animate(keyframes, { duration, easing, fill: "both" }).finished.catch(() => undefined);
        element.getAnimations?.().forEach((animation) => animation.cancel());
    }

    #update = () => {
        clearTimeout(this.#timer);
        this.#syncToggle();
        if (!this.running) return;
        this.#timer = setTimeout(async () => {
            await this.swap();
            this.#update();
        }, Number(this.dataset.interval) || defaultInterval);
    };

    #syncToggle() {
        if (!this.#toggle) return;
        this.#toggle.hidden = !this.#canSwap;
        this.#toggle.classList.toggle("is-paused", this.#userPaused);
        this.#toggle.setAttribute("aria-label", this.#userPaused ? "Play the activity" : "Pause the activity");
    }

    #onResize = () => {
        const slots = this.#slots;
        this.#canSwap = this.#pool.length > 0 || slots.some((s) => !isShown(s));
        this.#update();
    };

    #onToggle = () => {
        this.#userPaused = !this.#userPaused;
        this.#update();
    };

    #onPointerEnter = () => {
        this.#hovered = true;
        this.#update();
    };

    #onPointerLeave = () => {
        this.#hovered = false;
        this.#update();
    };

    #onFocusIn = (event: FocusEvent) => {
        // The toggle keeps its own state: focusing it to press Play mustn't hold the wall still.
        if (event.target === this.#toggle) return;
        this.#focused = true;
        this.#update();
    };

    #onFocusOut = (event: FocusEvent) => {
        const next = event.relatedTarget as Node | null;
        if (next && this.contains(next) && next !== this.#toggle) return;
        this.#focused = false;
        this.#update();
    };
}

function isShown(element: Element) {
    return getComputedStyle(element).display !== "none";
}

function pick<T>(items: T[]): T {
    return items[Math.floor(Math.random() * items.length)]!;
}

declare global {
    interface HTMLElementTagNameMap {
        [elementName]: DcCommunityActivityElement;
    }
}
