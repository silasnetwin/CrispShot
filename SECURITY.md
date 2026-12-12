# Security Policy

## Supported versions

Only the latest release receives security fixes. Please update before reporting an issue that may already be fixed.

## Reporting a vulnerability

Please use GitHub's private vulnerability reporting on this repository:

<https://github.com/silasnetwin/CrispShot/security/advisories/new>

Do not open a public issue for an exploitable problem. Include the CrispShot version, reproduction steps, and any relevant logs.

## Update integrity

- Release assets are downloaded from the GitHub Releases API over HTTPS.
- CrispShot verifies the SHA-256 digest published for the release asset and the exact asset size before applying an update.
- If a release is Authenticode-signed, the updater also requires a valid signature; a broken signature is rejected. Unsigned releases are still accepted because the SHA-256 digest pins the exact published bytes.
- Release builds can be signed in CI. Signing requires a code-signing certificate supplied as `CRISPSHOT_SIGN_PFX_BASE64` and `CRISPSHOT_SIGN_PASSWORD` repository secrets. Without a certificate, releases are unsigned and Windows SmartScreen may warn on first launch. Verify the published SHA-256 if you want to confirm a download.

## Plugin security

- Plugins that execute code (`powershell`, `process`) or open URLs require explicit approval before they run.
- Approvals are tied to a SHA-256 fingerprint of the plugin id, folder, action and referenced script/executable contents. An updated plugin asks again.
- `openUrl` accepts only `http`/`https` URLs.
- PowerShell scripts must stay inside the plugin directory after resolving symlinks and junctions.

## Upload security

- Webhook, Nextcloud and S3 upload targets must use `https://`.
- Plain `http://` is accepted only for loopback addresses (for example a local test server).
- Upload credentials are encrypted with Windows DPAPI for the current user before being written to `settings.json`.

## Local data

- Settings are stored in `%AppData%\CrispShot\settings.json`.
- Upload credentials are encrypted with Windows DPAPI for the current user. Copying the file to another Windows account will not reveal the secrets.
- Logs are stored in `%LocalAppData%\CrispShot\logs\crispshot.log` and rotate at 1 MB. They contain timestamps, messages and exception stacks, but no screenshot pixels or stored credentials.
- Screenshots and OCR run locally. Nothing is uploaded unless you configure an upload target.
