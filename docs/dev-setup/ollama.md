# Local AI dev setup — Ollama

`appsettings.Development.json` ships with `Ai:DefaultProvider = Ollama`, so any
local `func start` against the API will try to reach an Ollama daemon at
`http://localhost:11434` and call the `llama3.1:8b` model. This is intentional:
it means contributors can exercise `/api/ai/*` end-to-end without provisioning
an Azure OpenAI account or holding an Anthropic key.

Cloud environments (Dev / Prod) use Foundry — see
`appsettings.json`, `infra/modules/foundry.bicep`, and AB#683.

---

## One-time install

### macOS (Apple Silicon recommended; Intel Macs work but generation is slow)

```bash
brew install ollama
brew services start ollama        # launches the daemon at boot
# or, for a one-off run:
ollama serve &
```

### Linux

```bash
curl -fsSL https://ollama.com/install.sh | sh
sudo systemctl enable --now ollama
```

### Windows

Download and run the installer from <https://ollama.com/download/windows>.
The daemon registers as a service and starts automatically.

---

## Pull the default model

The API expects `llama3.1:8b` because that is what
`appsettings.Development.json` and the `Ai:ProviderCapabilities:Ollama`
capability rows are pinned to:

```bash
ollama pull llama3.1:8b
```

8B parameters ≈ 4.7 GB on disk and 6–8 GB resident RAM during generation.

---

## Verify

The Ollama daemon exposes its native REST API at `http://localhost:11434`
(endpoints like `/api/tags`, `/api/chat`, `/api/generate`). The API's
`OllamaChatClientProvider` constructs an `IChatClient` against that base URL
using the native Ollama protocol — not the `/v1` OpenAI-compatibility shim.
No API key, no auth.

```bash
# Daemon is up — pretty-print model list if you have jq, otherwise just
# look at the raw JSON for the "name" field of each model entry:
curl -s http://localhost:11434/api/tags | jq '.models[].name' 2>/dev/null \
  || curl -s http://localhost:11434/api/tags
#   "llama3.1:8b"

# End-to-end smoke from API:
cd src/Api && func start --useHttps
# in another shell:
curl -k -X POST https://localhost:7071/api/ai/ask \
  -H "Content-Type: application/json" \
  -H "Authorization: Bearer <dev-token>" \
  -d '{"question":"What is 2+2?"}'
```

---

## Hardware notes

| Setup | Generation speed (llama3.1:8b) | Recommendation |
|---|---|---|
| Apple Silicon M1 / M2 / M3 / M4 (16 GB+ unified memory) | 25–50 tok/s | ✅ Fine for dev |
| NVIDIA GPU with ≥ 8 GB VRAM (CUDA) | 50–100 tok/s | ✅ Fastest |
| Intel/AMD CPU only | 2–5 tok/s | ⚠️ Painful — switch to a smaller model (`llama3.2:3b`) or run against cloud Foundry instead |

If you must run CPU-only, switch to a 3B-class model. Two coupled changes are
required — the API validates the configured model against an exact capability
row at startup, so missing the second step makes the API fail fast before
ever calling the daemon:

1. Pull the model: `ollama pull llama3.2:3b`
2. Update **both** keys in `appsettings.Development.json`:

   ```jsonc
   "Ai": {
     "Providers": {
       "Ollama": {
         "Model": "llama3.2:3b",          // ← change to the new model
         "BaseUrl": "http://localhost:11434"
       }
     },
     "ProviderCapabilities": {
       "Ollama": [
         {
           "Model": "llama3.2:3b",        // ← MUST match the Model above
           "StructuredOutputMode": "JsonModeWithValidationRetry"
         }
       ]
     }
   }
   ```

The integration test suite (`tests/IntegrationTests`) does not exercise
`/api/ai/*` endpoints and does not require Ollama to run. Ollama is only
needed when smoke-testing the AI endpoints by hand (e.g., the `curl`
commands in the "Verify" section above). If you're running CPU-only and
not touching AI, skip the install entirely.

---

## Falling back to Foundry locally

If Ollama is unavailable (no GPU, no install, daemon down), override the
provider for a single `func start` invocation by exporting:

```bash
export Ai__DefaultProvider=Foundry
export Ai__Providers__Foundry__BaseUrl="https://cog-rajfinancial-dev.openai.azure.com/"
export Ai__Providers__Foundry__Model="gpt-4o-mini"
# DefaultAzureCredential resolves via `az login` for your developer principal.
# Your principal must have **Cognitive Services OpenAI User** (data-plane
# role for inference) on cog-rajfinancial-dev. The Function App MI grant
# lives in infra/modules/identity.bicep; grant your own dev principal the
# same role. `az role assignment create` is NOT a no-op on duplicates — it
# fails with `RoleAssignmentExists` if the assignment is already there —
# so guard with a list query first (same pattern as
# scripts/infra/configure-github-sp.ps1).
#
# IMPORTANT: explicitly switch to the dev subscription BEFORE deriving the
# scope — otherwise these commands target whichever subscription is currently
# active in your CLI session and the grant lands in the wrong place while the
# Foundry BaseUrl exported above (Ai__Providers__Foundry__BaseUrl) still
# points at cog-rajfinancial-dev (so the local smoke test continues to 403
# with no obvious clue why). Get the dev subscription ID from a teammate
# or the dev environment owner.
#
#   DEV_SUBSCRIPTION_ID=<dev-subscription-guid>
#   az account set --subscription "$DEV_SUBSCRIPTION_ID"
#   ACTIVE=$(az account show --query name -o tsv)
#   echo "Active subscription: $ACTIVE  (verify this is the DEV subscription)"
#   SUBSCRIPTION_ID="$DEV_SUBSCRIPTION_ID"
#   PRINCIPAL_ID=$(az ad signed-in-user show --query id -o tsv)
#   SCOPE="/subscriptions/$SUBSCRIPTION_ID/resourceGroups/raj-financial-dev-rg/providers/Microsoft.CognitiveServices/accounts/cog-rajfinancial-dev"
#   EXISTING=$(az role assignment list \
#     --assignee "$PRINCIPAL_ID" \
#     --role "Cognitive Services OpenAI User" \
#     --scope "$SCOPE" \
#     --query "[].id" -o tsv)
#   if [ -z "$EXISTING" ]; then
#     az role assignment create \
#       --role "Cognitive Services OpenAI User" \
#       --assignee-object-id "$PRINCIPAL_ID" \
#       --assignee-principal-type User \
#       --scope "$SCOPE"
#   else
#     echo "Role assignment already present — skipping."
#   fi
#
# Per AGENTS.md "Script everything" — do not grant this through the portal.
```

This routes local API calls to the real Dev Foundry account using your AAD
identity. Use sparingly — it spends real tokens.

---

## Troubleshooting

| Symptom | Likely cause | Fix |
|---|---|---|
| `connection refused localhost:11434` | Daemon not running | `ollama serve` (macOS: `brew services start ollama`) |
| `model "llama3.1:8b" not found, try pulling it first` | Skipped `ollama pull` | `ollama pull llama3.1:8b` |
| `func start` 500s on `/api/ai/ask`, log says "BaseUrl required" | Working tree on a branch that flipped `DefaultProvider` to Foundry and you don't have the override env vars exported | Either revert `appsettings.Development.json`, or export the Foundry env vars above |
| Very slow first response, then fast | Cold model load | First call pages the model into RAM; subsequent calls are fast. Not a bug. |

---

## See also

- `src/Api/Services/Ai/Providers/OllamaChatClientProvider.cs` — provider impl
- `src/Api/appsettings.Development.json` — default local config
- `infra/modules/foundry.bicep` — cloud counterpart (AB#683)
- `docs/features/09-ai-insights.md` — provider matrix and capability rules
