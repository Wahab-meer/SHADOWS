# SHADOW Feature-Parity Implementation Plan

Reference reviewed: Stonic AI public website, releases, and changelog (reviewed 2026-12-11).
This is a feature-behaviour reference, not a request to copy proprietary code, branding, artwork, paid cloud services, or private models.

## Product target

Build SHADOW as one Windows desktop assistant with a central animated core and connected workspaces. The assistant must be honest about capability state: Available means implemented and tested; Partial means a limited implementation exists; Planned means not shipped.

## Reference feature inventory and SHADOW status

| Reference capability | SHADOW target | Current repository evidence | Status |
|---|---|---|---|
| Central character/core with animated visualizer | Animated central core with idle/listening/thinking/speaking states | MainWindow has a newly committed pulsing core; no state-linked audio/agent visualizer yet | Partial |
| Voice conversation | Natural voice input/output, visible listening/responding state, text fallback | Windows speech adapters, microphone selection, push-to-talk; Urdu STT/TTS still limited by installed Windows components/provider | Partial |
| Push-to-talk global hotkey | Configurable global hotkey, usable over other apps, clear capture feedback | Push-to-talk UI exists; global system-wide hotkey not verified | Partial |
| Memory | Shared persistent memory across chat and voice; recall, review, edit, pin, delete, pause learning | SQLite memory CRUD and optional chat context injection exist; automatic extraction/shared voice recall not verified | Partial |
| Skills | Reusable learned procedures, retrieval during task planning, reviewed practice | Skill store, search, save/delete tools, practice records exist; broader automatic task-planner integration incomplete | Partial |
| Character / Soul | User-defined assistant name, persona, tone, voice and behaviour | Language/provider settings exist; dedicated persona editor/runtime not verified | Planned |
| Settings | Provider, model, voice, mic, language, privacy, hotkeys, permissions and diagnostics | Provider, speech language, voice and microphone settings exist; other controls incomplete | Partial |
| Your World / daily briefing | User-controlled daily personalized picks based on chosen interests and optional web research | Not present | Planned |
| Computer agent | Natural-language plans, app/window/screen interaction, observe-act-verify loop, progress and stop | Strict allow-list launch for Calculator/Notepad/Explorer; broader keyboard/mouse automation intentionally disabled | Partial |
| Safety and approvals | Scoped approvals, visible action log, cancellation, reversible operations | Per-action launch approvals, audit log, file quarantine/restore exist; broad agent permission model not present | Partial |
| Visual Hub | Generate useful visual workspaces/pages from requests, preview and export with verification | Not present | Planned |
| Sub-agents | Main assistant delegates bounded tasks to specialist agents and reports results | Agent tool engine exists for bounded tool calls; specialist agent lifecycle/orchestration not verified | Partial |
| Floating desktop character / overlay | Optional always-on-top compact assistant with controls and safe focus behaviour | Not present | Planned |
| Living wallpaper / particle avatar | Optional animated desktop presence, independently switchable | Central WPF core animation only; desktop overlay/wallpaper/particle avatar not present | Planned |
| Awareness / proactive assistance | Opt-in, privacy-visible proactive reminders/briefings with quiet controls | Not present | Planned |
| Visual memories | User-selected image memories with editable descriptions; private local storage | Not present | Planned |
| Stonic Remote equivalent | Secure paired phone remote for the running PC, revocation and scoped approvals | Multi-device plan only; no remote service/client | Planned |
| Chats, logs, notes, tasks | Unified activity and history surfaces connected to actual services | Chat history, audit log, memory and task-related primitives exist in separate windows | Partial |
| Browser and web research | Search, browser workflows and safe handoff for CAPTCHA/OTP/payment | Browser automation service and HTTPS open tool exist; end-to-end browser agent workflows incomplete | Partial |
| Offline/local AI | Optional local model adapter with explicit download and measured resource use | OpenAI-compatible provider path; local compatible endpoint possible, no bundled model | Planned |

## Delivery sequence

1. **Core shell and visual states** — finish the central experience, responsive layout, navigation and visible idle/listening/thinking/speaking/task states.
2. **One conversation runtime** — unify chat and voice over the same conversation, history, persona, memory and cancellation services.
3. **Character and memory** — add editable persona profiles and user-controlled memory capture/recall/review.
4. **Voice quality and hotkeys** — add a dedicated Urdu-capable provider adapter with explicit consent, Roman Urdu/mixed-language tests, global push-to-talk, and no silent language substitution.
5. **Computer agent** — add plan/approve/act/observe/verify/stop loop, visible progress, scoped permissions and reversible actions; keep admin/destructive operations disabled by default.
6. **Skills and sub-agents** — connect learned skills to planning and add specialist delegation with bounded scope and audit.
7. **Visual Hub and Your World** — implement only against real rendering/search providers; label unavailable integrations honestly.
8. **Floating presence and remote** — optional desktop overlay first; secure phone pairing only after authentication, revocation and threat-model tests.
9. **Release acceptance** — build, smoke tests, UI tests where feasible, installer checks, clean Windows 10/11 install/launch/uninstall and low-memory measurements.

## Acceptance rules

- Do not mark a feature Available until its tests and relevant Windows-device checks pass.
- No paid cloud plan or API usage is enabled silently. The user supplies credentials and consents to provider use.
- Never claim offline AI unless a local model is installed and actually used.
- Never silently replace Urdu with Hindi or English.
- Computer actions show the plan, ask before consequential steps, expose progress and Stop, and verify outcomes.
- Sensitive actions (payments, account changes, destructive file operations, administrator commands) remain confirmation-gated or disabled.
- Keep SHADOW's own name, visual identity and implementation; do not copy Stonic branding, proprietary assets or code.
