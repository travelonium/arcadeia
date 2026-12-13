# Testing

## Backend (.NET)

**Framework:** xUnit + Moq  
**Target:** .NET 10.0  
**Location:** `Arcadeia.Tests/`

### Running

```bash
# All tests
dotnet test

# Specific project
dotnet test Arcadeia.Tests/Arcadeia.Tests.csproj

# With JUnit XML output
dotnet test --logger "junit;LogFilePath=test-results/dotnet-junit.xml"
```

### Test Suites

| Suite | Tests | Description |
|---|---|---|
| `MediaContainerPathTests` | 28 | Static path parsing — Windows/Unix formats, UNC paths, edge cases |
| `MediaContainerFlagsTests` | 23 | Flag management (Favorite, Deleted) — set/unset, case-insensitive parsing, serialization |
| `MediaContainerModelTests` | 23 | `Models.MediaContainer` data model — equality, comparison, DateTime truncation, `Differences()` |
| `MediaFileExtensionTests` | 19 | File extension extraction and content-type detection |
| `ResolutionTypeTests` | 22 | Resolution parsing, comparison, equality operators, `GetHashCode` |
| `PlatformTests` | 13 | Cross-platform behavior — executable extensions, path/root separators |
| `SolrSelectTests` | 32 | The search proxy — allowed parameters, refused cross-core and write vectors |
| `UserStoreTests` | 25 | Accounts — first admin created once, usernames, passwords, roles, security stamps |
| `ThumbnailsDatabaseTests` | 8 | Thumbnail rows — atomic upsert, non-destructive sharing by content key, parameterized ids |
| `MediaFolderRenameTests` (thumbnails) | 5 | Shared thumbnails — moved only once the index is told, kept while another file or an unopened library may have them |
| `RestrictionTests` | 11 | Permissions — hidden paths left out of a library, rules kept, moved and removed, only the targeted indexes purged and never the original one |
| **Total** | **139** | |

### Adding Tests

- Use `[Fact]` for single-case tests, `[Theory]` + `[InlineData]` for parameterized ones.
- Keep tests focused on public methods and pure logic; avoid mocking constructor chains.

---

## Frontend (React/Vite)

**Framework:** Vitest + jsdom  
**Location:** `UI/src/`

### Running

```bash
cd UI
npm test
```

### Test Files

| File | Tests | Description |
|---|---|---|
| `src/App.test.jsx` | 1 | App renders without crashing (jsdom, full Redux + Router setup) |
| `src/features/ui/slice.test.js` | 11 | `queueUpload` URL deduplication logic |
| `src/features/auth/slice.test.js` | 7 | Who is signed in, and what an admin, a user and a public instance may do |
| `src/components/Settings.test.jsx` | 4 | The settings tabs offered to an admin, a user and a public instance |
| **Total** | **12** | |

### Adding Tests

- Place test files alongside the source they test, named `*.test.js(x)`.
- Use `// @vitest-environment jsdom` at the top of files that render React components.
- Use `vi.mock()` for external dependencies (SignalR, etc.).

---

## CI

Two jobs run in the `test` stage on every pipeline:

| Job | Image | Reports |
|---|---|---|
| `test:backend` | `dotnet-core-build` | `test-results/dotnet-junit.xml` |
| `test:frontend` | `dotnet-core-build` | `test-results/ui-junit.xml` |

Both jobs upload JUnit XML via `artifacts.reports.junit` (with `when: always`), so pass/fail details appear in the GitLab pipeline UI even when tests fail.
