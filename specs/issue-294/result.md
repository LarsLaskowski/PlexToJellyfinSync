# Result: issue #294, tier `patch/security`

No `plan.md` and no decision record. I changed no repository file.

## Tier

`patch/security`: one configuration value in a CI file plus documentation, about 20 changed lines (limit 30). No logic, permission, secret or dependency changes. It sets the build's provenance explicitly to the value it already has.

- **Security area touched:** CI/release workflow (`.github/workflows/release.yml`), so `squad-security` reviews in mode `diff`.
- **No decision record:** nothing is chosen that changes behavior.

## Finding: the issue's premise is wrong

The release already has provenance. The issue's command prints `null` for two other reasons:
- On a multi-platform image, `.Provenance` is keyed by platform.
- The attestation is SLSA v1, which has `buildDefinition.resolvedDependencies` instead of `materials`.

What is really missing is an explicit setting (today it is only the action's default) and documentation of the correct query.

| # | Claim | Evidence | Status |
| - | ----- | -------- | ------ |
| 1 | The release has no provenance attestation (issue, and decision 0034's *Consequences*) | Read from Docker Hub: 1.2.1, 1.3.3, 1.4.0, 1.4.3, 1.5.0, 1.6.0 and 1.6.1 each carry a `https://slsa.dev/provenance/v1` attestation for amd64 and arm64 | refuted |
| 2 | The issue's command prints `null` | Run on 1.6.1: `null`. `(index .Provenance "linux/amd64").SLSA.materials` is `null` too | confirmed, but it is the wrong query |
| 3 | The attestation lists the base image digest | On 1.6.1, `resolvedDependencies` lists aspnet `sha256:d39b72ad…` and sdk `sha256:52556c0f…` for both platforms. Both equal the `FROM` digests in `git show v1.6.1:Dockerfile` | confirmed |
| 4 | Without a `provenance` input, the pinned build-push-action v7.4.0 passes `type=provenance,mode=max,builder-id=<run URL>` for a public repository | `getAttestArgs` in its `src/context.ts`; the repository is public (`private: false`) | confirmed |
| 5 | `provenance: mode=max` gives the same arguments | `getProvenanceInput` and `resolveProvenanceAttrs` in actions-toolkit v0.100.0, `src/buildx/build.ts` | confirmed by reading |
| 6 | The image has no `base.digest` label | `Dockerfile` | confirmed |
| 7 | 1.6.1 has no SBOM | `{{json .SBOM}}` prints `{}` | confirmed |

## Acceptance criteria

- **AC1:** `release.yml` sets `provenance: mode=max` on *Build and push*. Permissions, secrets, action pins and other inputs are unchanged.
- **AC2:** The attestation of a release built with these arguments lists, for both platforms, the runtime base image's index digest from the `Dockerfile` at its tag. Verified on published 1.6.1, whose build arguments were the same (facts 4 and 5).
- **AC3:** `docs/areas/configuration.md` says where the base image digests are recorded and gives a command that prints them. `docs/ARCHITECTURE.md` mentions the attestation in the *Release* bullet.

## Exact edits (owner: orchestrator)

All three files are checked out with CRLF; keep it.

**1. `.github/workflows/release.yml`**, step *Build and push*: insert after `          push: true`:

```yaml
          # The default for a public repository, set explicitly: the attestation is the image's machine-readable
          # record of its base image digests (docs/areas/configuration.md, Container).
          provenance: mode=max
```

**2. `docs/areas/configuration.md` (about +75 words)**, *Container*: replace

```
  `org.opencontainers.image.base.name` label names that image and tag. It carries no
  `org.opencontainers.image.base.digest` label: the digest of a release is the one in the `Dockerfile` at its tag.
```

with

````
  `org.opencontainers.image.base.name` label names that image and tag. It carries no
  `org.opencontainers.image.base.digest` label: the digest of a release is recorded in its provenance and in the
  `Dockerfile` at its tag.
- **Provenance:** a release image carries one SLSA v1 provenance attestation per platform. Its resolved dependencies
  list the runtime and the build base image with their digests; the attestation is not signed. This prints them
  (for the other platform, `linux/arm64`):

  ```bash
  docker buildx imagetools inspect networlddev/plextojellyfinsync:latest \
    --format '{{json (index .Provenance "linux/amd64").SLSA.buildDefinition.resolvedDependencies}}'
  ```

````

The following line, `- Implemented in the …`, stays.

**3. `docs/ARCHITECTURE.md`**, *Deployment*, *Release* bullet: replace

```
  the version comes from the tag name. A second job, the only one with `contents: write`, then turns the
```

with

```
  the version comes from the tag name. The image carries a provenance attestation per platform
  ([*Container*](areas/configuration.md#container)). A second job, the only one with `contents: write`, then turns the
```

## Checks per edit

- **Edit 1 (AC1):** *Analyzer gate* with `--lint-only`. `actionlint` passes on a scratch copy with this edit. Also `--check "grep -q 'provenance: mode=max' .github/workflows/release.yml"`.
- **Edit 2 (AC2, AC3):** the `--check` below. I ran it: exit 0 in 3 seconds, no Docker daemon needed. It contains both quote types, so pass it through a quoted heredoc.

```bash
for p in linux/amd64 linux/arm64; do docker buildx imagetools inspect networlddev/plextojellyfinsync:1.6.1 --format "{{json (index .Provenance \"$p\").SLSA.buildDefinition.resolvedDependencies}}" | grep -qF "$(git show v1.6.1:Dockerfile | grep -oE 'aspnet:[^ ]*@sha256:[0-9a-f]{64}' | grep -oE '[0-9a-f]{64}')" || exit 1; done
```

- **Edits 2 and 3 (AC3):** *Format check*, and the review reads them against this result.

No production code changes, so there is no Tester launch.

## Decisions

- **No permanent check step in `release.yml`.** It could only run after the push, when `latest` has already moved, and the explicit setting already requests the attestation. The check the issue asks for is AC2.
- **No SBOM.** It lists the image's packages, not its base digest, so it does not serve the issue's goal. It would also run an extra scanner image in the release build. It is a separate feature if the Product Manager wants it, so I propose no follow-up issue. Name the omission in the PR description and to the user, because the issue mentions `sbom`.
- **Decision 0034 stays unedited.** It is released (contained in v1.6.1), so its sentence "The release has no provenance attestation" cannot be changed. The decision itself stands, and the area document it links to will state the correct behavior.
- **`mode=max` exposes nothing new.** It is what is already published. The workflow passes no build arguments or build secrets, and the action adds its Git token secret only for a Git context, not for `context: .`.

The PR description should say that releases already carried provenance, and that this PR makes the setting explicit and documents the correct query.

RESULT: DONE
