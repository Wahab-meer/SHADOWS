# Configure AI Chat

SHADOW supports AI providers that use the OpenAI Chat Completions-compatible request format.

## Configure in the app (recommended)

1. Open SHADOW.
2. Select **Settings** from the left navigation.
3. Enter the provider's API base URL and model name.
4. Paste the API key into the password field.
5. Select **Save settings**.
6. Open **AI Chat** and send a message.

The API key is saved in the current Windows user's **Credential Manager** using a generic Windows credential. It is not written to the repository or the plain-text settings file. Select **Remove saved key** in Settings to delete it.

The non-secret provider settings are stored in `%LOCALAPPDATA%\\SHADOW\\settings.json`.

Default values:
- API base URL: `https://api.openai.com/v1`
- Model: `gpt-4o-mini`

Use the exact base URL and model identifier supplied by your provider. The app adds `/chat/completions` to the base URL.

## Environment variable compatibility

For existing setups, SHADOW still accepts:
- `SHADOW_API_KEY`
- `SHADOW_MODEL`
- `SHADOW_API_BASE_URL`

A key saved in Windows Credential Manager takes priority over `SHADOW_API_KEY`. Environment variables for model and base URL override the values saved in Settings.

## Security notes

- Use HTTPS for remote providers. HTTP is accepted only for localhost endpoints.
- Never paste an API key into chat, source files, screenshots, or public issue reports.
- Anyone with access to your Windows user account may be able to use credentials saved for that account.
- Chat history is stored locally in an unencrypted SQLite database at `%LOCALAPPDATA%\\SHADOW\\shadow.db`. Existing JSON history is migrated on first launch and retained as a `.migrated` backup. Do not put passwords or other secrets in chat.

## Current limitations

- Responses stream as they arrive and the Stop button cancels an active request. Attachments, multiple conversation profiles, and usage tracking are not implemented.
- Only providers compatible with the Chat Completions JSON format are supported.
- A provider must be reachable from the PC. A local compatible server may be configured using a localhost URL.
