# Configure AI Chat

The first AI Chat milestone supports APIs using the OpenAI Chat Completions-compatible request format.

## 1. Set environment variables

Open **Windows PowerShell** (not Command Prompt) and run the following commands, replacing the example values with the credentials and model supplied by your AI provider:

```powershell
[Environment]::SetEnvironmentVariable("SHADOW_API_KEY", "YOUR_API_KEY", "User")
[Environment]::SetEnvironmentVariable("SHADOW_MODEL", "YOUR_MODEL_NAME", "User")
[Environment]::SetEnvironmentVariable("SHADOW_API_BASE_URL", "https://api.openai.com/v1", "User")
```

For OpenAI, the default model is `gpt-4o-mini` and the default base URL is `https://api.openai.com/v1`; you only need to set the API key if using those defaults. For another compatible provider, use the base URL and model name documented by that provider.

Close and restart SHADOW after changing environment variables. Do not paste API keys into chat messages, source code, screenshots, or public issues. Anyone who can access your Windows user account may be able to use environment variables available to that account.

## 2. Send a message

Open SHADOW, choose **AI Chat**, enter a message and press **Send**. Press Enter to send, or Shift+Enter for a new line.

## Current limitations
- Chat history exists only in the open window and is lost when it closes.
- Streaming, cancellation, attachments, conversation switching and usage tracking are not implemented.
- Only providers compatible with the Chat Completions JSON format are supported.
- Provider errors are shown in the chat window. Do not share error output publicly if it contains private information.
- This feature requires internet access unless you configure a compatible local server on localhost.

## Remove a saved key

In PowerShell:

```powershell
[Environment]::SetEnvironmentVariable("SHADOW_API_KEY", $null, "User")
```

Restart SHADOW after changing or removing environment variables.
