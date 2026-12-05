const allowedModel = "@cf/meta/llama-3.3-70b-instruct-fp8-fast";
const maximumRequestBytes = 16 * 1024;
const maximumResponseBytes = 256 * 1024;
const allowedParameters = new Set([
  "model",
  "messages",
  "max_tokens",
  "max_completion_tokens",
  "reasoning_effort",
  "response_format",
  "stream"
]);

const responseHeaders = {
  "cache-control": "no-store",
  "content-type": "application/json; charset=utf-8",
  "x-content-type-options": "nosniff"
};

function json(status, body) {
  return new Response(JSON.stringify(body), { status, headers: responseHeaders });
}

function error(status, code, message, providerStatus) {
  return json(status, { error: { type: "model_gateway_error", code, message, providerStatus } });
}

function isExpectedSource(request, allowedSourceIps) {
  const sourceIp = request.headers.get("cf-connecting-ip");
  return typeof allowedSourceIps === "string"
    && allowedSourceIps.split(",").map((value) => value.trim()).includes(sourceIp);
}

async function isAuthorized(request, expectedKey) {
  const authorization = request.headers.get("authorization") ?? "";
  if (typeof expectedKey !== "string" || expectedKey.length < 32
    || !authorization.startsWith("Bearer ") || authorization.length > 1024) {
    return false;
  }

  const encoder = new TextEncoder();
  const [actual, expected] = await Promise.all([
    crypto.subtle.digest("SHA-256", encoder.encode(authorization.slice(7))),
    crypto.subtle.digest("SHA-256", encoder.encode(expectedKey))
  ]);
  const actualBytes = new Uint8Array(actual);
  const expectedBytes = new Uint8Array(expected);
  let difference = 0;
  for (let index = 0; index < actualBytes.length; index++) {
    difference |= actualBytes[index] ^ expectedBytes[index];
  }
  return difference === 0;
}

async function readBoundedBody(message, maximumBytes) {
  const declaredLength = message.headers.get("content-length");
  if (declaredLength !== null && (!/^\d+$/.test(declaredLength)
    || Number(declaredLength) > maximumBytes)) {
    await message.body?.cancel();
    return null;
  }

  if (!message.body) {
    return new Uint8Array();
  }

  const reader = message.body.getReader();
  const chunks = [];
  let size = 0;
  try {
    while (true) {
      const { done, value } = await reader.read();
      if (done) {
        break;
      }
      size += value.byteLength;
      if (size > maximumBytes) {
        await reader.cancel();
        return null;
      }
      chunks.push(value);
    }
  } finally {
    reader.releaseLock();
  }

  const body = new Uint8Array(size);
  let offset = 0;
  for (const chunk of chunks) {
    body.set(chunk, offset);
    offset += chunk.byteLength;
  }
  return body;
}

function isAllowedPayload(payload) {
  if (payload === null || typeof payload !== "object" || Array.isArray(payload)
    || Object.keys(payload).some((key) => !allowedParameters.has(key))
    || payload.model !== allowedModel
    || (payload.stream !== undefined && payload.stream !== false)
    || (payload.reasoning_effort !== undefined && payload.reasoning_effort !== "none")
    || !isAllowedResponseFormat(payload.response_format)
    || !Array.isArray(payload.messages) || payload.messages.length === 0) {
    return false;
  }

  const limits = [payload.max_tokens, payload.max_completion_tokens]
    .filter((value) => value !== undefined);
  return limits.length > 0
    && limits.every((value) => Number.isInteger(value) && value > 0 && value <= 1200)
    && (limits.length === 1 || limits[0] === limits[1]);
}

function isAllowedResponseFormat(format) {
  return format === undefined
    || (format?.type === "json_schema"
      && format.json_schema?.schema !== null
      && typeof format.json_schema?.schema === "object"
      && !Array.isArray(format.json_schema.schema));
}

function toChatCompletion(result) {
  const nativeContent = result?.response;
  if (typeof nativeContent !== "string"
    && (nativeContent === null || typeof nativeContent !== "object" || Array.isArray(nativeContent))) {
    return null;
  }
  const content = typeof nativeContent === "string" ? nativeContent : JSON.stringify(nativeContent);
  if (!content.trim()) {
    return null;
  }

  const completion = {
    id: `chatcmpl-${crypto.randomUUID()}`,
    object: "chat.completion",
    created: Math.floor(Date.now() / 1000),
    model: allowedModel,
    choices: [{
      index: 0,
      message: { role: "assistant", content },
      finish_reason: "stop"
    }]
  };
  const usage = result.usage;
  if (usage && [usage.prompt_tokens, usage.completion_tokens, usage.total_tokens]
    .every((value) => Number.isInteger(value) && value >= 0)) {
    completion.usage = {
      prompt_tokens: usage.prompt_tokens,
      completion_tokens: usage.completion_tokens,
      total_tokens: usage.total_tokens
    };
  }
  return completion;
}

export function createWorker({ timeoutMs = 50_000 } = {}) {
  return {
    async fetch(request, environment = {}) {
      const url = new URL(request.url);
      if (request.method === "GET" && url.pathname === "/health" && !url.search) {
        return json(200, { status: "ok" });
      }
      if (request.method !== "POST" || url.pathname !== "/api/v1/chat/completions"
        || url.search || !isExpectedSource(request, environment.ALLOWED_SOURCE_IPS)) {
        return error(404, "not_found", "Not found.");
      }
      if (!await isAuthorized(request, environment.GATEWAY_KEY)) {
        return error(401, "unauthorized", "Authentication is required.");
      }
      if (typeof environment.AI?.run !== "function") {
        return error(503, "not_configured", "The model gateway is unavailable.");
      }
      if (!/^application\/json(?:\s*;|$)/i.test(request.headers.get("content-type") ?? "")) {
        return error(415, "unsupported_media_type", "Send an application/json request.");
      }

      let body;
      try {
        body = await readBoundedBody(request, maximumRequestBytes);
      } catch {
        return error(400, "invalid_request", "The request body could not be read.");
      }
      if (body === null) {
        return error(413, "request_too_large", "The request exceeds 16 KiB.");
      }
      let payload;
      try {
        payload = JSON.parse(new TextDecoder("utf-8", { fatal: true }).decode(body));
        if (!isAllowedPayload(payload)) {
          return error(400, "invalid_request", "Use the configured model, a token limit up to 1200 and non-streaming chat.");
        }
      } catch {
        return error(400, "invalid_json", "Send a valid UTF-8 JSON object.");
      }

      const controller = new AbortController();
      const timeout = setTimeout(() => {
        controller.abort();
      }, timeoutMs);
      try {
        const inputs = {
          messages: payload.messages,
          max_tokens: payload.max_completion_tokens ?? payload.max_tokens,
          stream: false
        };
        if (payload.response_format !== undefined) {
          // Workers AI expects the schema itself, not the OpenAI named wrapper.
          inputs.response_format = {
            type: "json_schema",
            json_schema: payload.response_format.json_schema.schema
          };
        }
        const upstream = await environment.AI.run(allowedModel, inputs, {
          signal: controller.signal,
          returnRawResponse: true
        });
        if (!upstream.ok) {
          await upstream.body?.cancel();
          return error(502, "provider_unavailable", "The model provider is unavailable.", upstream.status);
        }

        const responseBody = await readBoundedBody(upstream, maximumResponseBytes);
        if (responseBody === null) {
          return error(502, "provider_response_too_large", "The model provider response exceeds 256 KiB.");
        }
        const nativeResult = JSON.parse(new TextDecoder("utf-8", { fatal: true }).decode(responseBody));
        const completion = toChatCompletion(nativeResult);
        if (completion === null) {
          return error(502, "provider_invalid_response", "The model provider returned no completion.");
        }
        const completionBody = JSON.stringify(completion);
        if (new TextEncoder().encode(completionBody).byteLength > maximumResponseBytes) {
          return error(502, "provider_response_too_large", "The model provider response exceeds 256 KiB.");
        }
        return new Response(completionBody, { status: 200, headers: responseHeaders });
      } catch {
        return controller.signal.aborted
          ? error(504, "provider_timeout", "The model provider did not respond in time.")
          : error(502, "provider_unavailable", "The model provider is unavailable.");
      } finally {
        clearTimeout(timeout);
      }
    }
  };
}

export default createWorker();
