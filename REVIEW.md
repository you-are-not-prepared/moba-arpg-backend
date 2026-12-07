# Review rules

What the automated PR review (`.github/workflows/claude-review.yml`) checks in this repo, on top of correctness. People reviewing PRs can use it as a checklist too. The general rules for branches, issues and PRs are in [CONTRIBUTING.md](CONTRIBUTING.md).

## PR rules

- The title starts with the issue number: `#42 Add friends list endpoint`.
- A PR into `dev` doesn't say `Closes #N` (it does nothing there; issues close at release).
- The description says what changed and how it was tested, and mentions any new migration.

## Database and migrations

- **At most one migration per PR**, created with `dotnet ef migrations add` (see "Changing the schema" in the README), with its `.Designer.cs` file and the updated `MobaDbContextModelSnapshot.cs`.
- **Never edit or delete a migration that's already on `dev` or `main`.** Databases have applied it. Fix it with a new migration instead.
- A migration doesn't lose data by accident: a renamed column shouldn't become a drop and an add, and a new required column on an existing table has a default.
- Queries don't load more than they need: no N+1 loops over the database, and filtering happens in SQL, not after `ToListAsync`, unless the PR explains why (like the in-memory stats in `/admin/builds`).

## API

- **Access control:** account endpoints require a session (`RequireAuthorization()`), admin endpoints the admin policy, and game-server endpoints check the `X-Game-Server-Key` header. A new endpoint that's open to everyone says why.
- **Input:** request bodies and query strings are validated before use (lengths, ranges, enum values, ids that belong to the caller). Errors return the right status code (400, 401, 403, 404, 409) with a clear message, never a 500 for bad input.
- **Contracts:** request and response records live in the `*Contracts.cs` files. A change to an existing response doesn't break the game client or the backoffice, or the PR says which of them needs an update.
- **The API table in the README** is updated when endpoints are added, removed or changed.

## Secrets

- No passwords, keys or tokens in the diff, including `appsettings*.json` and `docker-compose.yml`. The local-only defaults (`local-dev-only`, `local-dev-only-server-key`) are the only exception.
- Passwords and session tokens are never logged or returned. Only token hashes are stored.

## Not worth a comment

- Formatting and naming preferences, unless they make the code misleading.
- Issues in code the PR doesn't change. Mention a serious one in the summary instead.
