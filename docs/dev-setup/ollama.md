# Local AI dev setup — Ollama

`appsettings.Development.json` ships with `Ai:DefaultProvider = Ollama`, so any
local `func start` against the API will try to reach an Ollama daemon at
`http://localhost:11434` and call the `llama3.1:8b` model. This is intentional:
it means contributors can exercise `/api/ai/*` end-to-end without provisioning
an Azure OpenAI account or holding an Anthropic key.

Cloud environments (Dev / Staging / Prod) use Foundry — see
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

The Ollama daemon exposes an OpenAI-compatible endpoint at
`http://localhost:11434`. The API's `OllamaChatClientProvider` constructs an
`IChatClient` against that base URL — no API key, no auth.

```bash
# Daemon is up:
curl -s http://localhost:11434/api/tags | jq '.models[].name'
#   "llama3.1:8b"

# End-to-end smoke from API:
cd src/Api && func start --useHttps
# in another shell:
curl -k -X POST https://localhost:7071/api/ai/ask \
  -H "Content-Type: application/json" \
  -H "Authorization: Bearer <dev-token>" \
  -d '{"prompt":"What is 2+2?"}'
```

---

## Hardware notes

| Setup | Generation speed (llama3.1:8b) | Recommendation |
|---|---|---|
| Apple Silicon M1 / M2 / M3 / M4 (16 GB+ unified memory) | 25–50 tok/s | ✅ Fine for dev |
| NVIDIA GPU with ≥ 8 GB VRAM (CUDA) | 50–100 tok/s | ✅ Fastest |
| Intel/AMD CPU only | 2–5 tok/s | ⚠️ Painful — switch to a smaller model (`llama3.2:3b`) or run against cloud Foundry instead |

If you must run CPU-only, override the model in `appsettings.Development.json`
to a 3B-class model and `ollama pull llama3.2:3b` to match. The integration
test suite does not assume any specific model — it only requires the daemon to
respond on `http://localhost:11434`.

---

## Falling back to Foundry locally

If Ollama is unavailable (no GPU, no install, daemon down), override the
provider for a single `func start` invocation by exporting:

```bash
export Ai__DefaultProvider=Foundry
export Ai__Providers__Foundry__BaseUrl="https://cog-rajfinancial-dev.openai.azure.com/"
export Ai__Providers__Foundry__Model="gpt-4o-mini"
# DefaultAzureCredential resolves via `az login` for your developer principal.
# Your principal must have Cognitive Services User on cog-rajfinancial-dev
# (granted via infra/modules/identity.bicep for the Function App MI, plus
# whichever developers you've added by hand in the portal).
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
