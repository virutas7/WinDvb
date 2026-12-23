# WinDvb Telemetry Collector (Cloudflare Worker)

This Worker receives **strictly opt-in, anonymous** RF and crash diagnostic events from WinDvb and stores them in the private GitHub repository `virutas7/WinDvb-Telemetry`.

No GitHub tokens or secrets are ever bundled inside the WinDvb client binary. The Worker keeps your fine-grained PAT securely in Cloudflare Secrets, validates the schema and size limit (16 KB max), drops IP addresses completely (attaching only coarse country/region for the RF frequency map), and rejects any unknown event type.

## Deploy in 3 Commands

1. **Create a Fine-Grained GitHub Personal Access Token:**
   - GitHub → Settings → Developer settings → Personal access tokens → Fine-grained tokens.
   - Repository access: **Only select repositories** → `virutas7/WinDvb-Telemetry`.
   - Permissions: **Repository permissions → Contents → Read and write**.

2. **Authenticate & set secret in Cloudflare (free tier: 100,000 req/day):**
   ```powershell
   cd tools\telemetry-worker
   npx wrangler login
   npx wrangler secret put GITHUB_TOKEN
   ```

3. **Deploy 24/7:**
   ```powershell
   npx wrangler deploy
   ```
   Copy the resulting `https://windvb-telemetry.<your-subdomain>.workers.dev` URL. If your subdomain differs from `virutas7`, update `TelemetryEndpoint` in `src/WinDvb.Core/Services/AppSettings.cs`.
