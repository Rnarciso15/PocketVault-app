# Release and rollback process

This process keeps Desktop, Web, browser extension, and Help Center releases independent. Public evidence comes from the official GitHub Release for the relevant product; a branch or CI artifact does not prove distribution.

## Prepare an application release

1. Compare merged changes since the last distributed release. Pull requests, issues, labels, and commits are candidates for review, not final release notes.
2. Confirm implemented behavior, platform, dependencies, compatibility, publishable security changes, and limitations with the applicable checks.
3. Prepare a release candidate and PT-PT/EN notes using `added`, `changed`, `fixed`, `security`, `deprecated`, and `removed`. Include confirmed facts only; say “no publishable changes” when appropriate.
4. Review artifacts and digests in a clean environment. Verify signatures where applicable and state clearly when none exists.
5. Obtain the owner's explicit approval before creating a final tag, publishing an application release, or making a download available. Existing manual workflows do not replace that authorization.

## Update the Help Center

1. After official distribution, add one record to `catalog.yml`; keep its ID stable and include the version (SemVer where appropriate), date, and shared metadata.
2. Verify the GitHub Release, tag, prerelease state, each asset URL, and SHA-256. `npm run validate:releases` and the production build compare these with the official GitHub API.
3. Review both languages. Article translations point to the exact PT-PT source digest. Keep missing or in-review translations out of public output.
4. Run tests, production and preview builds, and inspect links, sitemap, robots, canonical, `hreflang`, CSP, and draft exclusion.
5. Before a documentation deployment, confirm the destination and directory, create a backup outside the webroot, retain the previous package, and rehearse rollback. Preserve `web.config`, `iisstart.htm`, and `.well-known`; do not replace the whole site without an inventory.
6. The build generates `/release-manifest.json` with a candidate ID, no private branch/commit, and SHA-256 values for payload files; the ZIP hash stays in its sidecar. Before an approved transfer, update the manifest to the published Help Center ID/date/status, mark the destination published, then reverify the complete package. Never upload a `candidate` manifest as a live release.
7. Obtain editorial and publication approval before transferring files. CI does not publish. After extraction, compare payload hashes and verify HTTPS, CSP, MIME, robots, sitemap, manifest, and the error route. Record sanitized evidence.

## Rollback

- If the new package fails before activation, do not activate it; keep the current site.
- If it fails after activation, restore the verified file backup at the same path, preserving IIS configuration and `.well-known`; compare hashes and check critical routes.
- Do not delete public tags/releases or rewrite history. For an incorrect application artifact, suspend its download where possible and publish a clearly identified correction after approval; retain incident records and hashes.
- Restoring static content does not roll back DNS, certificates, or vault data. Those operations require their own runbook and gate.

## Automation and current limits

The `security-checks.yml` workflow validates the portal, metadata, content links, diagrams, and generated output; it does not publish. GitHub labels observed in this audit are sparse/inconsistent, so there is no automatic note generation from PRs/issues or label grouping. Any tool-assisted draft requires human review and evidence before entering the catalog.
