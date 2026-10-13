# F2 — Chat tab (Google Gemini Flash)

## Goal
A fast, always-available assistant to "search anything anytime".

> **Agent:** model IDs and JSON fields change often. Before coding, open
> https://ai.google.dev/gemini-api/docs/models and https://ai.google.dev/api/generate-content and
> confirm the current Flash model ID and request shape. As of Oct 2026 the stable Flash IDs include
> `gemini-3.5-flash` and `gemini-3.6-flash` (newer may exist); `gemini-2.5-flash` retires Oct 16 2026 —
> **do not** use it. Default setting value: `gemini-3.6-flash`. The model must stay a user setting.

## API (REST, no SDK)
- Endpoint (streaming):
  `POST https://generativelanguage.googleapis.com/v1beta/models/{model}:streamGenerateContent?alt=sse`
- Header: `x-goog-api-key: <key>` (never put the key in the URL — it would end up in logs).
- Body (verify against docs):
```json
{
  "systemInstruction": { "parts": [{ "text": "You are AuraBar Assistant. Be concise. Use Markdown." }] },
  "contents": [
    { "role": "user",  "parts": [{ "text": "..." }] },
    { "role": "model", "parts": [{ "text": "..." }] }
  ],
  "tools": [{ "google_search": {} }]
}
```
  `tools` is included only when the "Search web" toggle is on (Google Search grounding).
- Response: SSE lines `data: {json}`; append `candidates[0].content.parts[*].text`. Read
  `groundingMetadata.groundingChunks[*].web {uri,title}` from the final chunk → show as source chips.
- Errors: 400 (bad request) / 401-403 (bad key → open Settings) / 429 (rate limit → "Try again in a moment") / 5xx (retry once with backoff). Show inline error bubble with Retry.
- Images (nice-to-have): paste from clipboard → `inline_data { mime_type, data(base64) }`, downscale to max 1536 px first.

## UI behaviors
- Enter = send, Shift+Enter = newline, `Ctrl+L` = new chat, Esc while streaming = stop (cancel token).
- Streaming text renders progressively; throttle UI updates to every 50 ms (batch chunks).
- Markdown subset renderer (own lightweight parser → RichTextBlock): headings, bold, italic, inline code,
  code blocks (monospace, copy button), bullet/numbered lists, links (open in default browser). No WebView.
- Message actions on hover: Copy, Regenerate (last only).
- Context window: send last 20 turns max; trim older.
- First-run empty state: "Add your Gemini API key" → button opens Settings; link to https://aistudio.google.com/apikey.
- Quick actions chips on empty chat: "Summarize clipboard", "Explain this error", "Translate to Hindi".

## Security
- API key stored with DPAPI (`ProtectedData.Protect`, `DataProtectionScope.CurrentUser`) in settings.
- Never log request bodies or headers in Release builds.

## Acceptance
- First token visible < 1.5 s on normal broadband.
- Stop button cancels the HTTP stream immediately.
- Works offline gracefully (clear message, no crash).
