// WinDvb Transparent Opt-In Telemetry Collector (Cloudflare Worker)
// Stores anonymous RF/diagnostic JSON events in the private virutas7/WinDvb-Telemetry GitHub repo.
// ZERO secrets in client binaries: GITHUB_TOKEN is stored strictly as a Cloudflare Secret.
// Does NOT store IP addresses, usernames, hostnames, or any video/audio streams.

const ALLOWED_TYPES = new Set([
  "session_start",
  "install_complete",
  "startup_perf",
  "device_open",
  "tune_sample",
  "scan_summary",
  "playback_proof",
  "fm_scan",
  "fm_rds",
  "dab_scan",
  "dab_tune",
  "isdbt_scan",
  "isdbt_tune",
  "analog_tune",
  "analog_scan",
  "error"
]);

const MAX_BODY_BYTES = 65536;
const textEncoder = new TextEncoder();

function utf8ToBase64(str) {
  const bytes = textEncoder.encode(str);
  const chunkSize = 0x8000;
  let binary = "";
  for (let i = 0; i < bytes.length; i += chunkSize) {
    binary += String.fromCharCode(...bytes.subarray(i, i + chunkSize));
  }
  return btoa(binary);
}

export default {
  async fetch(request, env) {
    if (request.method === "OPTIONS") {
      return new Response(null, {
        status: 204,
        headers: {
          "Access-Control-Allow-Origin": "*",
          "Access-Control-Allow-Methods": "POST, OPTIONS",
          "Access-Control-Allow-Headers": "Content-Type"
        }
      });
    }

    const url = new URL(request.url);
    if (url.pathname === "/health") {
      return Response.json({ ok: true, service: "windvb-telemetry" });
    }

    if (request.method !== "POST" || url.pathname !== "/v1/event") {
      return new Response("Not Found", { status: 404 });
    }

    if (!env.GITHUB_TOKEN || !env.GITHUB_OWNER || !env.GITHUB_REPO) {
      return Response.json({ ok: false, error: "Server misconfigured" }, { status: 500 });
    }

    const rawText = await request.text();
    const byteLen = textEncoder.encode(rawText).byteLength;
    if (byteLen === 0 || byteLen > MAX_BODY_BYTES) {
      return Response.json({ ok: false, error: "Invalid payload size" }, { status: 413 });
    }

    let payload;
    try {
      payload = JSON.parse(rawText);
    } catch {
      return Response.json({ ok: false, error: "Invalid JSON" }, { status: 400 });
    }

    if (!payload || payload.schema !== 1 || !ALLOWED_TYPES.has(payload.type)) {
      return Response.json({ ok: false, error: "Invalid schema or event type" }, { status: 400 });
    }

    // Build sanitized envelope with coarse country/region only (no IP stored)
    const now = new Date();
    const datePrefix = now.toISOString().slice(0, 10);
    const stamp = now.toISOString().replace(/[:.]/g, "-");
    const rand = crypto.randomUUID().slice(0, 8);

    const record = {
      schema: 1,
      type: payload.type,
      ts: now.toISOString(),
      appVersion: String(payload.appVersion || "").slice(0, 20),
      installId: String(payload.installId || "").replace(/[^a-f0-9-]/gi, "").slice(0, 40),
      geo: {
        country: request.cf?.country || null,
        region: request.cf?.region || null
      },
      data: payload.data && typeof payload.data === "object" && !Array.isArray(payload.data) ? payload.data : {}
    };

    const filePath = `events/${datePrefix}/${stamp}-${payload.type}-${rand}.json`;
    const apiUrl = `https://api.github.com/repos/${env.GITHUB_OWNER}/${env.GITHUB_REPO}/contents/${filePath}`;

    const contentBase64 = utf8ToBase64(JSON.stringify(record, null, 2));

    const ghResp = await fetch(apiUrl, {
      method: "PUT",
      headers: {
        "Authorization": `Bearer ${env.GITHUB_TOKEN}`,
        "User-Agent": "windvb-telemetry-worker/1.0",
        "Accept": "application/vnd.github+json",
        "Content-Type": "application/json"
      },
      body: JSON.stringify({
        message: `telemetry(${payload.type}): ${datePrefix}`,
        content: contentBase64,
        branch: env.GITHUB_BRANCH || "main"
      })
    });

    if (!ghResp.ok) {
      return Response.json({ ok: false, status: ghResp.status }, { status: 502 });
    }

    return Response.json({ ok: true });
  }
};
