# F8 — Settings page (gear icon in header)

## Sections
1. **General**: Start with Windows, Global hotkey (recorder control: press keys to set; validate with
   `RegisterHotKey`, show conflict), Open panel on [last tab | Chat], Pill on/off, Pill position (Top center / Top right), Hide pill in fullscreen.
2. **AI (Gemini)**: API key (PasswordBox + "Test key" button → calls `GET https://generativelanguage.googleapis.com/v1beta/models` with key header and shows ✓ / error), Model ID (editable ComboBox prefilled from that list filtered to names containing `flash`), Search grounding default, Custom system prompt, Clear chat history.
3. **Appearance**: App theme, Accent, Reduce motion (overrides system), Panel size [Compact 640×420 | Default 720×480 | Large 860×560].
4. **Folders & Wallpaper**: Manage gallery folders.
5. **About**: version, links, "Open logs folder", memory usage readout (`Process.GetCurrentProcess().PrivateMemorySize64`).

## Behavior
- Changes save immediately (debounced 500 ms) to `settings.json`.
- API key field shows `••••••••` + last 4 chars once saved; never display full key again.
