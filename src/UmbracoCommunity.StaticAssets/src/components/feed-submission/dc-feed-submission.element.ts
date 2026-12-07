import { LitElement, html, type TemplateResult } from "lit";
import { customElement, state } from "lit/decorators.js";
import { when } from "lit/directives/when.js";
import { MAX_AUTHOR_AVATARS, authorInitials, joinAuthorNames } from "../../util/author-names.js";
import {
  FeedSubmissionService,
  type FeedSubmissionPost,
  type FeedSubmissionResult,
  type FeedSubmissionStatus,
  type FeedListingStatus,
} from "../../services/feed-submission.service.js";

const elementName = "dc-feed-submission";

type Phase = "idle" | "loading" | "previewed" | "submitting" | "submitted" | "error";

interface FeedSubmissionFormValues {
  feedUrl: string;
  name: string;
  githubUsername: string;
  honeypot: string;
}

const emptyForm: FeedSubmissionFormValues = {
  feedUrl: "",
  name: "",
  githubUsername: "",
  honeypot: "",
};

@customElement(elementName)
export class FeedSubmissionElement extends LitElement {
  @state()
  private _phase: Phase = "idle";

  @state()
  private _posts: FeedSubmissionPost[] = [];

  @state()
  private _feedStatus: FeedListingStatus = "none";

  @state()
  private _formValues: FeedSubmissionFormValues = { ...emptyForm };

  @state()
  private _errorMessage = "";

  @state()
  private _submissionResult?: FeedSubmissionResult;

  // Render in light DOM so the global .dc-community-blogs__* card styles and the
  // feed-submission-block.css form styles apply without duplication.
  protected createRenderRoot() {
    return this;
  }

  #readForm(form: HTMLFormElement): FeedSubmissionFormValues {
    const data = new FormData(form);
    return {
      feedUrl: (data.get("feedUrl") as string | null)?.trim() ?? "",
      name: (data.get("name") as string | null)?.trim() ?? "",
      githubUsername: (data.get("githubUsername") as string | null)?.trim() ?? "",
      honeypot: (data.get("company_website") as string | null) ?? "",
    };
  }

  async #handleSubmitForm(event: Event) {
    event.preventDefault();
    const values = this.#readForm(event.currentTarget as HTMLFormElement);
    this._formValues = values;
    await this.#runPreview();
  }

  async #runPreview() {
    const { feedUrl, name, githubUsername, honeypot } = this._formValues;
    this._phase = "loading";
    this._errorMessage = "";
    try {
      const result = await FeedSubmissionService.preview(
        feedUrl,
        name || undefined,
        githubUsername || undefined,
        honeypot
      );
      this._posts = result.posts;
      this._feedStatus = result.status;
      this._phase = "previewed";
    } catch (error) {
      this._errorMessage =
        error instanceof Error ? error.message : "Something went wrong. Please try again.";
      this._phase = "error";
    }
  }

  async #handleSubmitFeed() {
    const { feedUrl, name, githubUsername, honeypot } = this._formValues;
    this._phase = "submitting";
    this._errorMessage = "";
    try {
      this._submissionResult = await FeedSubmissionService.submit(
        feedUrl,
        name || undefined,
        githubUsername || undefined,
        honeypot
      );
      this._phase = "submitted";
    } catch (error) {
      this._errorMessage =
        error instanceof Error ? error.message : "Something went wrong. Please try again.";
      this._phase = "error";
    }
  }

  #backToForm() {
    this._phase = "idle";
    this._errorMessage = "";
    this._feedStatus = "none";
  }

  #formatDate(value: string): { iso: string; display: string } {
    const date = new Date(value);
    if (Number.isNaN(date.getTime())) {
      return { iso: value, display: value };
    }
    return {
      iso: date.toISOString().slice(0, 10),
      display: date.toLocaleDateString(undefined, {
        day: "numeric",
        month: "long",
        year: "numeric",
      }),
    };
  }

  #excerpt(content?: string): string {
    if (!content) return "";
    return content.replace(/<[^>]*>/g, " ").replace(/\s+/g, " ").trim();
  }

  #renderForm(disabled: boolean): TemplateResult {
    const values = this._formValues;
    return html`
      <form class="dc-feed-submission__form" @submit=${this.#handleSubmitForm} novalidate>
        <div class="dc-feed-submission__field">
          <label for="dc-feed-submission-url">Feed URL</label>
          <input
            id="dc-feed-submission-url"
            name="feedUrl"
            type="url"
            inputmode="url"
            placeholder="https://example.com/rss.xml"
            required
            autocomplete="off"
            .value=${values.feedUrl}
            ?disabled=${disabled}
          />
        </div>

        <div class="dc-feed-submission__field">
          <label for="dc-feed-submission-name">Name <span class="dc-feed-submission__optional">(optional)</span></label>
          <input
            id="dc-feed-submission-name"
            name="name"
            type="text"
            autocomplete="off"
            .value=${values.name}
            ?disabled=${disabled}
          />
        </div>

        <div class="dc-feed-submission__field">
          <label for="dc-feed-submission-github">GitHub username <span class="dc-feed-submission__optional">(optional)</span></label>
          <input
            id="dc-feed-submission-github"
            name="githubUsername"
            type="text"
            autocomplete="off"
            .value=${values.githubUsername}
            ?disabled=${disabled}
          />
        </div>

        <div class="dc-feed-submission__honeypot" aria-hidden="true">
          <label for="dc-feed-submission-company">Company website</label>
          <input
            id="dc-feed-submission-company"
            name="company_website"
            type="text"
            tabindex="-1"
            autocomplete="off"
          />
        </div>

        <div class="dc-feed-submission__actions">
          <button class="btn is-blue" type="submit" ?disabled=${disabled}>
            ${disabled ? "Loading preview…" : "Preview feed"}
          </button>
        </div>
      </form>
    `;
  }

  // coverImageUrl/avatarUrl already come back from the API as our own /image-proxy URLs (with a signed
  // token) — the backend proxies the remote image through 'self' with no CSP img-src relaxation, since this
  // is a live preview of an arbitrary feed's own domain and can't be pre-localized like the persisted
  // Community Blogs grid. The proxy itself gracefully 404s (invalid host, oversized, non-image content-type,
  // etc.); #onImageError below falls back to the placeholder when that happens.
  #onImageError(event: Event, placeholder: string) {
    const img = event.target as HTMLImageElement;
    if (img.src !== new URL(placeholder, location.href).href) {
      img.src = placeholder;
    }
  }

  // Decorative (the names are in the text). A single author looks as it always has, placeholder
  // included; with several, up to MAX_AUTHOR_AVATARS overlap, a missing avatar shows initials, and
  // any more authors are counted in a "+N" bubble. Mirrors CommunityBlogPostsBlock.cshtml.
  #renderAvatars(authors: Array<{ name: string; avatarUrl?: string }>, placeholder: string): TemplateResult {
    const image = (src: string) => html`<img
      class="dc-community-blogs__avatar"
      src=${src}
      alt=""
      loading="lazy"
      @error=${(event: Event) => this.#onImageError(event, placeholder)}
    />`;
    const text = (value: string) =>
      html`<span class="dc-community-blogs__avatar dc-community-blogs__avatar--text" aria-hidden="true">${value}</span>`;

    if (authors.length <= 1) {
      return image(authors[0]?.avatarUrl ?? placeholder);
    }

    const extra = authors.length - MAX_AUTHOR_AVATARS;
    return html`${authors
      .slice(0, MAX_AUTHOR_AVATARS)
      .map((author) => (author.avatarUrl ? image(author.avatarUrl) : text(authorInitials(author.name))))}${extra > 0
      ? text(`+${extra}`)
      : null}`;
  }

  // Every named author, falling back to the single `author` when the API sends no list. The preview
  // card is one link, so the names are plain text here (no profile links inside it).
  #authors(post: FeedSubmissionPost): Array<{ name: string; avatarUrl?: string }> {
    const source = post.authors?.length ? post.authors : post.author ? [post.author] : [];
    return source
      .filter((author) => author.name?.trim())
      .map((author) => ({ name: author.name!.trim(), avatarUrl: author.avatarUrl ?? undefined }));
  }

  #renderCard(post: FeedSubmissionPost): TemplateResult {
    const { iso, display } = this.#formatDate(post.publishedAt);
    const excerpt = this.#excerpt(post.content);
    const authors = this.#authors(post);
    const authorNames = joinAuthorNames(authors.map((author) => author.name));
    // The shared blog (e.g. 24 Days In Umbraco), as plain text: the preview card is one link.
    const sourceName = post.source?.name?.trim();
    const coverPlaceholder = "/img/community-blogs/placeholder-cover.svg";
    const avatarPlaceholder = "/img/community-blogs/placeholder-avatar.svg";
    return html`
      <a
        class="dc-community-blogs__card"
        href=${post.url ?? "#"}
        target="_blank"
        rel="noopener noreferrer"
      >
        <figure class="dc-community-blogs__media">
          <img
            src=${post.coverImageUrl ?? coverPlaceholder}
            alt=""
            loading="lazy"
            @error=${(event: Event) => this.#onImageError(event, coverPlaceholder)}
          />
        </figure>
        <div class="dc-community-blogs__avatars">${this.#renderAvatars(authors, avatarPlaceholder)}</div>
        <div class="dc-community-blogs__content">
          <h3 class="dc-community-blogs__title">${post.title}</h3>
          ${when(
            excerpt,
            () => html`<p class="dc-community-blogs__teaser">${excerpt}</p>`
          )}
          <div class="dc-community-blogs__meta">
            <time datetime=${iso}>${display}</time>
            ${when(
              authorNames,
              () => html`<span class="dc-community-blogs__author"><span>by ${authorNames}</span></span>`
            )}
            ${when(
              sourceName,
              () => html`<span class="dc-community-blogs__source"><span>in ${sourceName}</span></span>`
            )}
          </div>
        </div>
      </a>
    `;
  }

  #renderPreview(): TemplateResult {
    const isListed = this._feedStatus === "listed";
    const isPending = this._feedStatus === "pending";
    return html`
      ${when(
        this._feedStatus === "pending",
        () => html`<div
          class="dc-feed-submission__status dc-feed-submission__status--callout"
        >
          <h3>Pending submission</h3>
          <p>
            This feed already has a pending submission. Submitting again will update it with your
            current name and GitHub username.
          </p>
        </div>`
      )}
      ${when(
        isListed,
        () => html`<div
          class="dc-feed-submission__status dc-feed-submission__status--success dc-feed-submission__status--callout"
        >
          <h3>You're all set!</h3>
          <p>This feed is already set up. We're pulling in its posts, so there's nothing left to do here.</p>
        </div>`
      )}
      <h3 class="dc-feed-submission__preview-heading">Feed preview</h3>
      <p class="dc-feed-submission__preview-intro">
        Here's how your posts will look once imported. Check they render the way you'd expect.
      </p>
      <div class="dc-feed-submission__actions">
        <button class="btn" type="button" @click=${this.#runPreview}>
          Check again
        </button>
        ${when(
          !isListed,
          () => html`<button class="btn is-blue" type="button" @click=${this.#handleSubmitFeed}>
            ${isPending ? "Update my submission" : "Submit for inclusion"}
          </button>`
        )}
      </div>
      ${this._posts.length === 0
        ? html`<p class="dc-feed-submission__empty">
            We couldn't find any posts in that feed. Double-check the URL and try again.
          </p>`
        : html`
            <div class="dc-community-blogs">
              <div class="dc-community-blogs__grid">
                ${this._posts.map((post) => this.#renderCard(post))}
              </div>
            </div>
          `}
    `;
  }

  #renderLoading(message: string): TemplateResult {
    return html`
      <div class="dc-feed-submission__status" role="status" aria-live="polite">
        <div class="dc-feed-submission__spinner"></div>
        <p>${message}</p>
      </div>
    `;
  }

  #renderSubmitted(): TemplateResult {
    const status = this._submissionResult?.status ?? "pending";
    const isRejected = status === "rejected";
    const { heading, message } = this.#submittedCopy(status);
    return html`
      <div
        class="dc-feed-submission__status dc-feed-submission__status--${isRejected ? "rejected" : "success"}"
        role="status"
      >
        <h3>${heading}</h3>
        <p>${message}</p>
        <div class="dc-feed-submission__actions">
          <button class="btn" type="button" @click=${this.#backToForm}>
            Submit another feed
          </button>
        </div>
      </div>
    `;
  }

  #submittedCopy(status: FeedSubmissionStatus): { heading: string; message: string } {
    switch (status) {
      case "already_exists":
        return {
          heading: "Already listed",
          message: "This feed is already in our system.",
        };
      case "rejected":
        return {
          heading: "Not accepted",
          message: "This feed couldn't be accepted.",
        };
      case "pending":
      default:
        return {
          heading: "Thanks!",
          message: "Your feed is pending review.",
        };
    }
  }

  #renderError(): TemplateResult {
    return html`
      <div class="dc-feed-submission__status dc-feed-submission__status--error" role="alert">
        <p>${this._errorMessage}</p>
        <div class="dc-feed-submission__actions">
          <button class="btn is-blue" type="button" @click=${this.#backToForm}>
            Back to form
          </button>
        </div>
      </div>
    `;
  }

  render() {
    switch (this._phase) {
      case "loading":
        return html`${this.#renderForm(true)}${this.#renderLoading("Fetching your feed…")}`;
      case "previewed":
        return this.#renderPreview();
      case "submitting":
        return this.#renderLoading("Submitting your feed…");
      case "submitted":
        return this.#renderSubmitted();
      case "error":
        return this.#renderError();
      case "idle":
      default:
        return this.#renderForm(false);
    }
  }
}

declare global {
  interface HTMLElementTagNameMap {
    [elementName]: FeedSubmissionElement;
  }
}
