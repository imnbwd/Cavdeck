# Test strategy

Cavdeck uses xUnit across five Windows/.NET 10 test projects: `Cavdeck.Domain.Tests`, `Cavdeck.Application.Tests`, `Cavdeck.Infrastructure.Tests`, `Cavdeck.App.Tests`, and `Cavdeck.Cli.Tests`. They cover domain rules, connections and Explorer, transfers and journals, S3 adapters, WPF resources, localization, and updates.

Run the solution tests on Windows:

```powershell
dotnet restore Cavdeck.sln
dotnet build Cavdeck.sln -c Release --no-restore
dotnet test Cavdeck.sln -c Release --no-build
```

The [CI workflow](../.github/workflows/ci.yml) is configured to run these checks on Windows. Passing them does not prove interoperability with real cloud storage or the safety of an installed release.

## Optional MinIO integration tests

The `S3ObjectTransferIntegrationTests` and `AwsS3GatewayCopyIntegrationTests` classes exercise real S3-compatible operations when a MinIO endpoint is configured. Set these environment variables for a **dedicated test instance**:

| Variable | Purpose |
| --- | --- |
| `CAVDECK_TEST_MINIO_ENDPOINT` | Test server URL, such as `http://127.0.0.1:9000` |
| `CAVDECK_TEST_MINIO_ACCESS_KEY` | Test-only access key |
| `CAVDECK_TEST_MINIO_SECRET_KEY` | Test-only secret key |

The tests use fictional local default credentials if the access-key variables are unset. They create, write to, and delete randomly named test buckets. **Never aim them at a production endpoint or use production credentials.** The configured account must be permitted to create and delete buckets.

**Important:** In the current test implementation, if `CAVDECK_TEST_MINIO_ENDPOINT` is absent, the methods return early. xUnit can therefore report them as *passed*, not *skipped*, even though no integration requests were made. A green CI run alone must not be interpreted as successful MinIO validation.

## Optional CLI real-provider tests

The `Cavdeck.Cli.Tests/CloudStorageTests` checks exercise S3-compatible read/write behavior, conditional writes, and relevant copy/move/delete paths against **dedicated test storage**. They are intentionally not enabled by default.

Set `CAVDECK_CLI_TEST_<PROVIDER>_ENABLED=1` for each provider to test, plus these variables with the same prefix:

| Suffix | Purpose |
| --- | --- |
| `BUCKET` | Existing dedicated test bucket |
| `PREFIX` | Dedicated test object prefix **starting with `cavdeck-cli-test/`** |
| `ACCESS_KEY` | Test-only access key ID |
| `SECRET_KEY` | Test-only secret key |
| `ENDPOINT` | Required for `R2` and `MINIO`; not required for `AWS` |
| `REGION` | Optional; defaults to `auto` for R2 and `us-east-1` otherwise |

The supported `<PROVIDER>` values are `AWS`, `R2`, and `MINIO`. For example, R2 reads `CAVDECK_CLI_TEST_R2_ENABLED`, `CAVDECK_CLI_TEST_R2_BUCKET`, and the other `CAVDECK_CLI_TEST_R2_*` variables.

**Important:** These tests create objects, copy/move objects, and attempt to remove their test keys. They require permissions suitable for those operations and are **not safe to point at production storage or prefixes**. Use the `cavdeck-cli-test/` prefix, isolated credentials, and a dedicated test bucket. Missing configuration causes these `CloudFact` tests to be skipped.

For everyday CLI usage and provider limitations, see the [CLI User Guide](../docs/cli.md).

## Manual release testing

Manual release testing covers installed builds, AWS S3/R2/MinIO interoperability, Explorer, transfers, cross-connection copies, previews, security, localization, tray, DPI, and two-version upgrades. Release-blocking P0 cases must be completed on a release candidate, with PASS/FAIL/BLOCKED/N/A results and evidence recorded **outside source control**.

See [release validation](../CONTRIBUTING.md#release-validation). Passing CI does not prove installer trust or provider compatibility.

### Storage Analyzer release gate (1.6)

Run the complete Windows suite at least three times without rebuilding between
runs; record each result, including skipped tests. This is a stability check,
not a retry that masks failures:

```powershell
1..3 | ForEach-Object {
    dotnet test Cavdeck.sln -c Release --no-build
    if ($LASTEXITCODE -ne 0) { throw "Test run $_ failed" }
}
```

The existing manually dispatched [Preview Cloud Acceptance workflow](../.github/workflows/preview-cloud.yml)
also runs `CloudStorageTests` against explicitly configured dedicated test
buckets. Its analyzer checks include restricted/read-only local connection policy,
empty folders and zero-byte objects, real continuation tokens (page size one),
cancelled session and fresh scan. That does **not** replace the release-candidate
GUI/CLI acceptance below or establish actual read-only IAM permissions.

For each of AWS S3, Cloudflare R2 and MinIO, use an isolated bucket or prefix and
a genuinely read-only ListBucket credential restricted to that scope. Prepare
the fixture with a separate test writer: 1,001 one-byte objects under
`cavdeck-cli-test/analyzer/fixtures/`, one zero-byte regular object, and an
empty-folder marker. Do not use production buckets or credentials. Freeze the
fixture during validation.

| Check | Expected result |
| --- | --- |
| Bucket root and a nested prefix | Correct scope, counts and totals; bucket-root scan starts only after confirmation. |
| Multi-page scan of fixture | 1,002 files and 1,001 bytes; exactly two recursive LIST pages at page size 1,000; no per-object HEAD or body downloads. |
| Read-only restricted connection | Analysis succeeds inside allowed scope; outside-prefix and other-bucket access is rejected. |
| Zero-byte file, folder marker, empty prefix | Zero-byte regular file counts as one; marker does not count as a file; empty scan has zero files and bytes. |
| Cancel during a multi-page scan, then rescan | Explicit partial/cancelled status; fresh scan returns complete totals, no duplicate counts. |
| Interrupt network after first page | Explicit partial failure, not completed; reconnect and rescan restores exact totals. |
| Compare GUI JSON export with CLI JSON | Scope, size, files, top-level folders, distributions and largest files match; timing fields may differ. Compare age distributions away from bucket boundaries. |

Use the same connection/scope for GUI and CLI; e.g.
`cavdeck analyze 's3://test-bucket/cavdeck-cli-test/analyzer/fixtures/' -c test-readonly --json`.
Compare the CLI response's `data` with the GUI report. Record provider, build,
request count and PASS/FAIL/BLOCKED for every row outside source control.
Never treat skipped provider tests or a green ordinary CI as live acceptance.

### 1.6 desktop polish acceptance

- Windows app tests run serially within their assembly because WPF WindowChrome and property descriptor caches are shared across STA hosts. The collection owning the shared WPF Application runs last, before its one-time shutdown. Other test assemblies keep their normal execution settings.
- With an existing JSON or CSV report, a failed export must leave the original intact; successful export includes the chosen filename in the status and leaves no temporary sibling files.
- Filter and metric changes preserve a selected row or treemap cell when still present. An excluded result clears selection; changing analysis scope clears it. No-match and empty-scope messages appear only for completed scans. Verify Ctrl+F, Esc and Enter, including keyboard access in both themes.
- In Transfers history, reveal a completed, non-skipped download in Windows File Explorer; a deleted or inaccessible local file gives a non-blocking message. Uploads, skipped and incomplete transfers do not expose this action.
- Verify Favorites and Recent preserve selection across refreshes if the same location remains, clearing it when removed.
