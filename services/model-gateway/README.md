# Private Workers AI gateway

This separate Cloudflare Worker connects the recovery agent to native Workers AI. Its only backend is @cf/meta/llama-3.3-70b-instruct-fp8-fast through env.AI.run. It does not use OpenRouter, an upstream API key, regional placement or a fallback provider. It does not change the existing ChoicerVoicer Telegram gateway

## Access and request handling

Only POST /api/v1/chat/completions is accepted. The request must come from an exact IP in ALLOWED_SOURCE_IPS and carry the private GATEWAY_KEY Bearer credential. GET /health is public and never invokes the model. Other routes, query parameters, models, streaming and extra top-level API extensions are rejected before inference

The model is fixed. Either max_tokens or max_completion_tokens must specify 1 to 1200 tokens; if both are present, they must match. The optional reasoning_effort value must be none. Llama has no published reasoning_effort input, so this SDK field is accepted but not forwarded

The adapter takes the schema from the OpenAI named wrapper at response_format.json_schema.schema and passes it to Workers AI as response_format.json_schema. Native response text, or a JSON Mode response object, becomes a string in choices[0].message.content of an OpenAI Chat Completions envelope. Usage is included when valid. Missing or invalid completions return a safe error; the gateway does not manufacture a business decision

Request bodies are bounded while reading to 16 KiB. Native responses and the final serialized completion are limited to 256 KiB. One 50-second deadline covers the binding request and body read. AI.run receives signal and returnRawResponse:true, allowing bounded reading before JSON parsing. Canceling the binding request does not prove that already-started GPU work stopped or incurred no usage

There are no retries, application logs, CORS, caches or persistent storage. Provider failures expose a safe error and, when available, the numeric HTTP status rather than the provider body or private headers

## Local verification

Node.js 22 or later, with no installed runtime dependencies:

```sh
node --check cloudflare-worker.mjs
node --test cloudflare-worker.test.mjs
```

The 14 tests use a local binding fixture. They do not contact Workers AI, consume its quota or require real credentials. These local checks are separate from the deployed scenario described below

## Quota and account setup

[Workers AI pricing](https://developers.cloudflare.com/workers-ai/platform/pricing/) includes 10,000 free Neurons per day on Workers Free. Requests beyond that allowance fail on Free. On a Workers Paid account, usage beyond the free allowance is billed. Confirm the account plan before setup; do not enable a paid upgrade, prepaid AI Gateway credits or unified billing for this demo

The selected model is not listed as requiring a paid billing method. Both local and deployed real binding calls consume the account's quota. Review the model's applicable license and any account consent step before accepting new terms

## Deployment

The checked-in Wrangler configuration contains a native AI binding and non-secret source IPs:

```json
{
  "ai": {
    "binding": "AI"
  }
}
```

After authorizing publication in the intended account, run from this directory:

```sh
npx wrangler deploy
npx wrangler secret put GATEWAY_KEY
```

Enter a gateway key of at least 32 characters through the secret prompt. The AI binding needs no separate model API key. Keep local development secrets in an ignored .dev.vars file, never in vars or source code. Do not enable request-body logging or tail private payloads

Configure the agent with Recovery__ModelEndpoint=https://WORKER.workers.dev/api/v1/, Recovery__ModelKey equal to GATEWAY_KEY, and Recovery__Model=@cf/meta/llama-3.3-70b-instruct-fp8-fast. Retain the former private configuration and container for rollback. Verify /health, denied anonymous requests and one authenticated model request from the allowed server before switching the agent. A health response alone does not prove inference availability

## Verification status

The native backend is deployed as Worker version e9ed7206-60e7-4cec-93fd-f2a45bc2d06a. The agent runs revision ab1f093, while product integration 95921f5 remains unchanged. Health, authorization, DemoMode and preservation of existing cases were checked during the switch

The server scenario passed on 5 December 2026: MCP found the existing 1 RUB test payment, one model analysis through the agent SDK produced a draft, approval and dispatch reached Queued, and repeating the completed dispatch returned the same receipt. The isolated demo database contains exactly one receipt. No new payments were created and no message was delivered externally

After the user signed in, the deployed product admin was also checked: session-based connection, payment discovery, the case and the same receipt remained available. Reloading preserved access, search and filter reset worked, and the 390-pixel layout had no horizontal overflow. Approval and dispatch were verified by the server scenario above, without repeating those commands from the UI. Delivery to real recipients remains outside this isolated demo

The previous OpenRouter proxy received an upstream 403 and was replaced. The provider's reason for that refusal was not established; this deployment does not attribute it to geography

## Primary references

- [Workers AI bindings](https://developers.cloudflare.com/workers-ai/configuration/bindings/)
- [Model and its native API schemas](https://developers.cloudflare.com/workers-ai/models/llama-3.3-70b-instruct-fp8-fast/)
- [JSON Mode](https://developers.cloudflare.com/workers-ai/features/json-mode/)
- [Binding implementation: signal and returnRawResponse](https://github.com/cloudflare/workerd/blob/main/src/cloudflare/internal/ai-api.ts)
