# Changelog

All notable changes to JellyCAP are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [Unreleased]

## [1.0.0.0] - 2026-12-09

JellyCAP's first stable release for Jellyfin 12.4 adds collection artwork and metadata audits, hardens credential handling, and improves queue recovery.

### Upgrading from Beta 8

- Preserve JellyCAP's configuration, proposal database, and credential data during installation. Restart Jellyfin after installing the update.
- If JellyCAP previously saved your API key, re-enter it in Settings to bind it to the provider endpoint. If you no longer need it, select **Remove stored API key when saving**.
- If you use an environment variable, verify the provider and endpoint, then save JellyCAP Settings once to bind the variable. Keep the key value in the Jellyfin server process environment.
- After saving, use **Test connection** to verify the provider.

### Security

- Bind saved API keys to their provider and endpoint, read credentials with the matching settings snapshot, and create temporary credential files with owner-only permissions on Unix.
- Enforce enabled metadata fields on the server during individual and bulk approval.
- Bind environment-variable credentials to their saved provider destination and discard generated responses that contain the active API key.

### Added

- Show configurable artwork indicators on collection cards for registered posters, backdrops, logos, thumbnails, and banners.
- Filter collections and Queue All by missing monitored artwork. The filter is hidden when artwork monitoring is disabled.
- Filter collections and Queue All by missing values for enabled metadata fields.

### Fixed

- Retry database writes for interrupted or failed generation jobs so recovered storage can unblock the queue.
- Require a fresh plugin build for every release package.
- Discard outdated collection results and enable Queue All only after the current filters load successfully.
- Preserve provider HTTP error reporting for non-object JSON responses.
- Enable Test connection only when the displayed settings match the saved provider configuration and its credential requirements.
- Preserve exact release dates from the earliest-year collection members when their release date and production year differ.

## [0.8.0.0] - 2026-11-04

### Added

- Added an automated test project and read-only GitHub Actions workflow covering configuration security rules, metadata fingerprint compatibility, and isolated SQLite queue persistence and recovery. Release packaging now requires the complete suite to pass before building.

### Changed

- Collection pages and dashboard polling now query durable activity only for the visible collection IDs instead of loading every recorded collection status.
- Settings text areas now share a full-width, equal-height layout, and the remaining checkbox options are grouped with the primary settings toggles.

## [0.7.0.0] - 2026-11-03

### Added

- Added durable apply-intent recovery so interrupted metadata approvals can be reconciled safely after Jellyfin restarts.

### Changed

- Stabilized global, server queue, and settings status messages so updates no longer shift surrounding dashboard content; truncated text remains available as a tooltip.
- Bulk approval and rejection now process pending proposals in bounded batches instead of loading the full queue into memory.
- Unexpected dashboard errors now provide a Jellyfin log reference without exposing internal exception details.

### Fixed

- Made settings and stored-credential updates rollback-aware, prevented replacement keys from being deleted before they are written, and separated retention maintenance from the settings commit.
- Persisted metadata-application intent before updating Jellyfin and finalized the proposal state with non-cancellable storage after a successful metadata write.

## [0.6.0.0] - 2026-11-02

### Changed

- Reduced the space between the dashboard navigation and each section's controls.
- Collection activity summaries now reserve active queue and generation messaging for the dedicated status controls instead of adding duplicate lines.
- Pending reviews now hide metadata fields disabled in the saved settings, prevent empty individual approvals, and exclude disabled fields from bulk approval.
- Manual installation instructions now use exact four-part versioned directories and include safer upgrade guidance to prevent conflicts with catalog-installed releases.

## [0.5.0.0] - 2026-10-31

### Added

- Optional local calculation of collection year and release date from the earliest eligible movies or TV series, with reviewable field-level application controls.

### Changed

- Collection cards now hide metadata fields that are disabled in the saved generation settings while pending reviews continue to show every proposed field.

## [0.4.0.0] - 2026-10-30

### Changed

- Restyled dashboard section navigation to match Jellyfin's understated tab-bar pattern.

### Fixed

- Prevented the release script from wrapping single-plugin manifests in PowerShell array metadata.

## [0.3.0.0] - 2026-10-29

### Added

- Configurable server-wide spacing between AI provider requests to help avoid provider rate limits.
- Collection filtering for metadata that has never been applied through JellyCAP.
- Bulk approval for all pending proposals, with stale and failed proposals left pending for review.

### Changed

- Reduced collection dashboard pages to 30 entries so the three-column layout ends on a complete row.

### Fixed

- Preserved the pending-review scroll position after approving or rejecting a proposal.
- Aligned generation checkboxes into consistent responsive columns.

## [0.2.0.0] - 2026-10-28

### Added

- Bulk rejection for all pending metadata proposals from the review screen.
- Browser-local persistence for the selected collection and pending-review sort orders.
- Added Catalog artwork

### Fixed

- Normalized OpenAI provider names, improved provider-test error details, refined generated-tag guidance, and polished dashboard wording.

## [0.1.0.0] - 2026-10-27

Beta 1 is the first public test release of JellyCAP for Jellyfin 12.4.

### Added

- Administrator dashboard for generating, reviewing, editing, approving, and rejecting collection metadata proposals.
- OpenAI Responses, Anthropic Messages, and OpenAI-compatible Chat Completions provider support.
- Suggestions for overviews, genres, tags, sort titles, content ratings, and optional AI-generated community ratings.
- Locally calculated community ratings based on eligible collection members.
- TV-aware collection context that uses series metadata without including seasons or episodes.
- Durable SQLite-backed generation queue that continues after the dashboard closes and recovers interrupted jobs after a server restart.
- Individual generation, Queue All, cancellation, failed-job retry, and pending-review skip controls.
- Per-collection generation totals, activity timestamps, queue state, failure state, and activity filters.
- Paginated collection and pending-review views, configurable proposal retention, and stale-metadata conflict detection.
- English-script output enforcement, bounded provider context and responses, endpoint validation, redirect blocking, secret redaction, and administrator-only routes.
- Jellyfin-integrated error logging for provider, configuration, storage, queue, and review failures.

### Changed

- Aligned the project license with Jellyfin's preferred GPL-3.0-only license for public plugins.
- Added packaged third-party license and attribution notices.
- Updated Microsoft.Data.Sqlite.Core to 10.0.14.
- Updated the Jellyfin plugin ABI and server package references to 12.4.

### Notes

- This is beta software. Back up Jellyfin metadata and test with a small number of collections before using Queue All.
- Generated metadata is always presented for administrator review before it can be applied.

[Unreleased]: https://github.com/KristopherPeck/JellyCAP/compare/1.0.0.0...HEAD
[1.0.0.0]: https://github.com/KristopherPeck/JellyCAP/releases/tag/1.0.0.0
[0.8.0.0]: https://github.com/KristopherPeck/JellyCAP/releases/tag/0.8.0.0
[0.7.0.0]: https://github.com/KristopherPeck/JellyCAP/releases/tag/0.7.0.0
[0.6.0.0]: https://github.com/KristopherPeck/JellyCAP/releases/tag/0.6.0.0
[0.5.0.0]: https://github.com/KristopherPeck/JellyCAP/releases/tag/0.5.0.0
[0.4.0.0]: https://github.com/KristopherPeck/JellyCAP/releases/tag/0.4.0.0
[0.3.0.0]: https://github.com/KristopherPeck/JellyCAP/releases/tag/0.3.0.0
[0.2.0.0]: https://github.com/KristopherPeck/JellyCAP/releases/tag/0.2.0.0
[0.1.0.0]: https://github.com/KristopherPeck/JellyCAP/releases/tag/0.1.0.0
