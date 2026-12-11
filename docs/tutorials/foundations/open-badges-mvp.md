---
tags: [open-badges, members, mvp, png, hmac]
---

# How to issue verifiable Open Badges 2.0 without a database table

Umbraco MVPs, current and past, can download an "Umbraco MVP {year}" badge for each year they were an MVP from their account page and upload it to their Sessionize speaker profile, where it shows as a verified badge. Sessionize only accepts Open Badges 2.0 images: a PNG with the badge assertion baked into it, which a verifier checks against a URL we host. This tutorial walks through how the site issues those badges with no new storage: every document is rebuilt on request from the MVP data we already have, and the assertion id is a signed token that resolves back to the member and year.

## Why you might want this

An image of a badge proves nothing: anyone can copy it. An Open Badge carries an *assertion* (who got which badge, and when) and points at a copy of that assertion hosted by the issuer. A verifier fetches the hosted copy, checks it came from the issuer's site, and shows the badge as valid, expired or revoked. If you already know who has earned something (here: the MVP list and the profile data), you can issue badges for it without building a badge database.

## What we're building

Five endpoints, all in [`OpenBadgesController`](../../../src/UmbracoCommunity.Web/Features/OpenBadges/Controllers/OpenBadgesController.cs), routed in [`UseApplicationEndpoints`](../../../src/UmbracoCommunity.Web/Extensions/UmbracoEndpointBuilderContextExtensions.cs) next to `robots.txt` and the Web Bot Auth directory (paths in [`OpenBadgesRoutes`](../../../src/UmbracoCommunity.Web/Features/OpenBadges/OpenBadgesRoutes.cs)):

| Path | Who | What |
|------|-----|------|
| `GET /badges/issuer.json` | anyone | The Issuer profile |
| `GET /badges/mvp/{year}.json` | anyone | The BadgeClass "Umbraco MVP {year}" |
| `GET /badges/mvp/{year}.png` | anyone | The badge artwork (the BadgeClass `image`) |
| `GET /badges/assertions/{id}.json` | anyone | A member's hosted Assertion |
| `GET /account/badges/umbraco-mvp-{year}.png` | the signed-in member | Their badge PNG with the assertion baked in |

The JSON documents are served as `application/ld+json` (plain `application/json` when that is all the client accepts, as the spec asks), with `Access-Control-Allow-Origin: *` and the `ExternalApi` output cache policy (varying on `Accept`). The download is `Cache-Control: no-store` and an attachment named `umbraco-mvp-{year}.png`.

Every `id` is the absolute URL the document is served from, built from the request's scheme and host. That matters: hosted verification only accepts an assertion served from the same origin as its issuer.

## Walkthrough

### Who gets a badge

[`MvpBadgeEligibility`](../../../src/UmbracoCommunity.Web/Features/OpenBadges/Infrastructure/MvpBadgeEligibility.cs) uses `ProfileMvp.Resolve`, the same rule the public profile uses for its MVP pill: the MVP years the external content platform reports for the GitHub handle (from `ProfileActivityService`'s per-handle cache), otherwise the years in `Features/Mvp/Data/mvp.json`, matched on handle without regard to case. A member is a *current* MVP when their newest year is the newest year known anywhere.

- A member can download a badge for **every year they were an MVP** that has artwork, current and past (newest first on the account page).
- A **past** year's badge resolves and verifies like the current one: MVP badges don't expire (see *Dates and expiry*).
- An id whose handle was not an MVP in that year returns 404.
- The one exception is `OpenBadges:AlwaysEligibleEmails`: a member signed in with one of those addresses can always download the current MVP year (the newest year in `mvp.json`), and its hosted assertion resolves.

### The assertion id

[`MvpBadgeTokenService`](../../../src/UmbracoCommunity.Web/Features/OpenBadges/Infrastructure/MvpBadgeTokenService.cs) makes the id as `base64url(utf8("{handle}:{year}") + emailHash + mac)`, where `emailHash` is the 32-byte salted SHA-256 of the member's email (see *The recipient*) and `mac` is the first 16 bytes of an HMAC-SHA256 (with `OpenBadges:SigningKey`) over everything before it. So the id:

- is stable: the same member, year and email always give the same id, so a re-download bakes the same URL;
- resolves back to handle, year and recipient without a lookup table, so the hosted assertion never has to look up an email, and never changes even if the member later changes theirs;
- can't be made up for someone else without the key (only the canonical base64url spelling is accepted, and the MAC is compared in constant time).

A bad id is rejected before anything is looked up.

### The documents

[`OpenBadgeDocuments`](../../../src/UmbracoCommunity.Web/Features/OpenBadges/Infrastructure/OpenBadgeDocuments.cs) builds the three JSON-LD documents with `@context: https://w3id.org/openbadges/v2`:

- **Issuer**: `id`, `type: Issuer`, `name` (`OpenBadges:IssuerName`), `url` (`OpenBadges:IssuerUrl`, or the site itself), and `email` only when `OpenBadges:IssuerEmail` is set.
- **BadgeClass**: `id`, `name`, `description`, `image`, `criteria` (a narrative, plus `OpenBadges:CriteriaUrl` as its `id` when set), `issuer`, `tags`.
- **Assertion**: `id`, `recipient` (`type: email`, `hashed: true`, `salt`, `identity`), `badge`, `verification: { type: HostedBadge }`, `issuedOn`, and `evidence` = the member's public profile URL.

### The recipient

Sessionize connects a badge to a speaker by email address, so the badge is issued to the member's email: the primary, verified address of their GitHub account, which sign-in stores on the member and refreshes on every sign-in. It is never sent in plain text. [`OpenBadgeRecipient`](../../../src/UmbracoCommunity.Web/Features/OpenBadges/Infrastructure/OpenBadgeRecipient.cs) makes the `identity` as `sha256$` followed by the hex SHA-256 of the address in lowercase with the salt added straight after it. Sessionize's own example to check against: `support@sessionize.com` with the salt `abc123` gives `sha256$f15790e1153887b8387a10d8b4f84897a82da00247ea23fb6c6b47056c3f7d2f`.

The salt is 16 hex characters of an HMAC (with the signing key) over the handle and year, so it differs per member and year, and the hosted assertion can be rebuilt without storing it. A member without an email gets no badge.

Sessionize prefers the address the MVP uses for their Sessionize account. If that's a different address, the MVP can still add the badge by confirming the badge's address from their inbox in Sessionize.

An assertion has exactly one recipient, so the profile page goes in `evidence` instead, which lets anyone looking at the badge find the person. [`CommunityProfileRecipientResolver`](../../../src/UmbracoCommunity.Web/Features/OpenBadges/Infrastructure/CommunityProfileRecipientResolver.cs) finds the `CommunityProfilePage` of the tenant whose domain matches the request (as `RobotsController` does) and appends the handle. On a site without a profile page the assertion has no `evidence`.

### Dates and expiry

Nothing is stored, so the date is derived from the year and never changes between requests: the MVP year runs **June to June**, and `issuedOn` is the start of it, `{year}-06-01T00:00:00Z`.

There is deliberately **no `expires`**. In Open Badges 2.0 it is optional and meant for achievements that lapse ("If the achievement has some notion of expiry"); an "Umbraco MVP 2015" badge names its year and stays true, so it shouldn't. In practice it also matters: Sessionize shows "Badge has expired" and doesn't display an expired badge on the speaker profile, so backdated badges would be useless. Microsoft's per-year MVP badges on Credly don't state an expiry either. That a year is over is shown by the year on the badge, and the account page marks the current one.

### Baking the PNG

[`PngBadgeBaker`](../../../src/UmbracoCommunity.Web/Features/OpenBadges/Infrastructure/PngBadgeBaker.cs) follows the Open Badges 2.0 Baking Specification by hand (no extra package): it inserts one `iTXt` chunk with the keyword `openbadges`, compression flag and method 0, empty language tag and translated keyword, straight before the first `IDAT`, with the CRC-32 computed over chunk type and data. Any existing `openbadges` chunk is dropped, since only one is allowed.

The baked text is the assertion JSON, as the 2.0 Baking Specification describes (a bare URL is the 1.x "legacy" style). Its `id` is the hosted URL, which a verifier re-fetches. If a consumer turns out to want the URL instead, set `OpenBadges:BakeAssertionUrl` to `true`.

### The artwork

[`MvpBadgeArtwork`](../../../src/UmbracoCommunity.Web/Features/OpenBadges/Infrastructure/MvpBadgeArtwork.cs) works from embedded resources in `Features/OpenBadges/Assets/` (`<EmbeddedResource Include="Features\OpenBadges\Assets\mvp-*.png" />` in `UmbracoCommunity.Web.csproj`):

- **Designed artwork wins.** A year with its own `mvp-{year}.png` uses it. Only 2026 has one.
- **Every other year is composed.** `mvp-template.png` is the 2026 artwork with its year covered in the badge's grey (`#F3F3F3`); `mvp-digits.png` holds the digits 0–9 in the badge's font, Lato Bold at 51 px in `#283A87`, one 40 px cell each. Lato's digits are all the same width (29.578 px) and digit pairs have no kerning, so the year is laid out digit by digit, centred on its ink like the designed year, with ImageSharp's `DrawImage`. No font is loaded and no drawing package is needed. A test composes 2026 and compares it with the designed file.

Either way the image is resized once to `OpenBadges:ImageSize` (default 400×400, Sessionize's recommendation) and kept in memory.

Which years exist is up to `MvpBadgeService.IsIssuable`: a year with designed artwork, or any year from `OpenBadges:FirstMvpYear` (2007) to the **current MVP year**. That is the newest year in `mvp.json`, or the MVP year the calendar is in when that is newer (they run June to June), so a new year's badge appears on 1 June without anyone adding files. Other years return 404 for their BadgeClass and image.

The template and digits were made once with Pillow from the 2026 artwork; to change the font or colour, remake both.

## Configuration

| Key | Default | Notes |
|-----|---------|-------|
| `OpenBadges:SigningKey` | *(empty)* | **Secret**, at least 32 characters. Set it in `appsettings.Local.json` locally and as an environment variable / Cloud secret elsewhere; never commit it. While it's empty (or too short) every badge endpoint returns 404 and the account page shows no badge. Changing it breaks every badge already downloaded. |
| `OpenBadges:IssuerName` | `Umbraco Community` | |
| `OpenBadges:IssuerUrl` | the site | |
| `OpenBadges:IssuerEmail` | `community@umbraco.com` (set in appsettings.json) | Public contact address shown in the issuer profile. |
| `OpenBadges:CriteriaUrl` | *(none)* | A page explaining the MVP programme. |
| `OpenBadges:ImageSize` | `400` | 0 keeps the artwork's own size. |
| `OpenBadges:BakeAssertionUrl` | `false` | Bake the URL instead of the JSON. |
| `OpenBadges:FirstMvpYear` | `2007` | The first year a badge is issued for. |
| `OpenBadges:AlwaysEligibleEmails` | *(none)* | Staff addresses that can always download the current MVP year's badge without being an MVP, for testing end to end with Sessionize. Matched without regard to case against the signed-in member's email; the hosted assertion recognises them by the email hash in the id. Everyone else needs to be a verified MVP. |

Generate a key with, for example, `openssl rand -base64 48`.

## Adding a new year

Nothing to do for the artwork: from 1 June the new year's badge is composed automatically.

1. Add the year's MVPs to `mvp.json` (or let the platform report them).
2. Optional: for designed artwork instead of the composed one, add `src/UmbracoCommunity.Web/Features/OpenBadges/Assets/mvp-{year}.png` (square; the glob in the csproj picks it up).
3. Deploy (only needed for step 1 or 2). Members who were an MVP in the new year now see its download at the top of their badges.

## How a member uploads it to Sessionize

On their account page, an MVP sees "Your Umbraco MVP badges": a preview and download button for each of their MVP years (or "Your Umbraco MVP {year} badge" when they have only one). In Sessionize they open their profile, choose Edit, go to Badges and upload the PNG. Sessionize reads the baked assertion and fetches the hosted copy from this site, so the site must be reachable on the same host the badge was downloaded from. The badge is issued to the member's GitHub primary email; when their Sessionize account uses another address, Sessionize warns "Badge email address doesn't match your account email" and offers *Fix*, which confirms the badge's address from their inbox. The account page says so.

## Trade-offs and known limits

- **No revocation.** Without a table there is no revocation list; removing someone from the MVP data makes their assertion 404, which verifiers treat as invalid.
- **The host is part of the badge.** Ids are built from the request host, so a badge downloaded on a staging host only verifies there. Download production badges from production.
- **A new email means a new badge.** The email hash is part of the id, so after a member changes their GitHub primary email a re-download gives a new assertion; the old one keeps verifying for the old address.
- **Key rotation breaks badges.** The signing key is part of every id; rotating it means members download their badge again.
- **Sessionize's own checks are untested here.** The documents follow the 2.0 spec and the tests check the PNG structure, but whether Sessionize accepts a given file can only be confirmed with a real upload.
