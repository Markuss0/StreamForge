# Security policy

StreamForge is a public beta. There is no guaranteed security-response time or long-term support commitment. Use the latest public beta when reporting a problem.

## Reporting a concern

If private vulnerability reporting is enabled for this repository, use **Security → Report a vulnerability**. If it is unavailable, open a minimal issue asking the maintainer for a private reporting channel. Do not include an exploit, secret values or private media in that public request.

For ordinary download errors, use a bug report with sanitized diagnostic text. Before sharing logs or screenshots, remove cookies, credentials, private URLs, personal filenames and account information. Keep executable samples or suspicious downloads out of public issues.

## Dependency trust

The app downloads pinned tools from upstream HTTPS URLs and verifies their SHA-256 values against the application manifest before use. This checks that the downloaded bytes match the recorded version; it is not a guarantee that a tool has no vulnerabilities. Dependency updates require review of the upstream release, provenance, hashes and license notices.
