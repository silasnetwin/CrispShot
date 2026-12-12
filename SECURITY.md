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
- Release executables are currently **not Authenticode-signed**. Windows SmartScreen may therefore warn on first launch. Verify the SHA-256 digest shown on the release page if you want to confirm a download.

## Local data

- Settings are stored in `%AppData%\CrispShot\settings.json`.
- Upload credentials are encrypted with Windows DPAPI for the current user. Copying the file to another Windows account will not reveal the secrets.
- Screenshots and OCR run locally. Nothing is uploaded unless you configure an upload target.
