import assert from "node:assert/strict";
import test from "node:test";
import { createWorker } from "./cloudflare-worker.mjs";

const model = "@cf/meta/llama-3.3-70b-instruct-fp8-fast";
const gatewayKey = "fixture-gateway-key-not-a-secret-0123456789";
const decision = {
  action: "Contact",
  reason: "Ожидает оплаты",
  message: "Можно вернуться к покупке"
};
const usage = { prompt_tokens: 80, completion_tokens: 24, total_tokens: 104 };

function payload(overrides = {}) {
  return {
    model,
    messages: [
      { role: "system", content: "Return the recovery decision." },
      { role: "user", content: '{"paymentStatus":"pending","currency":"RUB"}' }
    ],
    max_completion_tokens: 1200,
    reasoning_effort: "none",
    response_format: {
      type: "json_schema",
      json_schema: {
        name: "AgentDecision",
        strict: true,
        schema: {
          type: "object",
          properties: { action: { type: "string" } },
          required: ["action"],
          additionalProperties: false
        }
      }
    },
    ...overrides
  };
}

function request({ body = JSON.stringify(payload()), headers = {}, path = "/api/v1/chat/completions", method = "POST" } = {}) {
  return new Request(`https://model-gateway.example${path}`, {
    method,
    headers: {
      "cf-connecting-ip": "31.177.109.84",
      "authorization": `Bearer ${gatewayKey}`,
      "content-type": "application/json",
      ...headers
    },
    ...(method === "POST" ? { body, duplex: "half" } : {})
  });
}

function nativeResponse(response = JSON.stringify(decision)) {
  return Response.json({ response, usage });
}

function fixture(run = () => nativeResponse(), options = {}) {
  const calls = [];
  const environment = {
    ALLOWED_SOURCE_IPS: "31.177.109.84,2a06:dd00:1:4::4d9",
    GATEWAY_KEY: gatewayKey,
    AI: {
      run(modelName, inputs, runOptions) {
        calls.push({ model: modelName, inputs, options: runOptions });
        return run(modelName, inputs, runOptions);
      }
    }
  };
  return { worker: createWorker(options), environment, calls };
}

test("public health and rejected access never call AI binding", async () => {
  const { worker, environment, calls } = fixture();

  assert.equal((await worker.fetch(request({ method: "GET", path: "/health" }), {})).status, 200);
  for (const incoming of [
    request({ headers: { authorization: "" } }),
    request({ headers: { authorization: "Bearer wrong" } }),
    request({ headers: { "cf-connecting-ip": "203.0.113.7" } }),
    request({ headers: { "cf-connecting-ip": "" } })
  ]) {
    const response = await worker.fetch(incoming, environment);
    assert.ok(response.status === 401 || response.status === 404);
    assert.equal(response.headers.get("access-control-allow-origin"), null);
  }
  const noBinding = await worker.fetch(request(), { ...environment, AI: undefined });
  assert.equal(noBinding.status, 503);
  assert.equal(calls.length, 0);
});

test("SDK payload maps to one native AI call and returns a ChatCompletion", async () => {
  const { worker, environment, calls } = fixture();
  const response = await worker.fetch(request({ headers: { cookie: "incoming=secret" } }), environment);

  assert.equal(response.status, 200);
  const completion = await response.json();
  assert.equal(completion.object, "chat.completion");
  assert.equal(completion.model, model);
  assert.match(completion.id, /^chatcmpl-/);
  assert.ok(Number.isInteger(completion.created));
  assert.deepEqual(completion.choices, [{
    index: 0,
    message: { role: "assistant", content: JSON.stringify(decision) },
    finish_reason: "stop"
  }]);
  assert.deepEqual(completion.usage, usage);
  assert.equal(response.headers.get("set-cookie"), null);
  assert.equal(response.headers.get("cache-control"), "no-store");
  assert.equal(calls.length, 1);
  assert.equal(calls[0].model, model);
  assert.deepEqual(calls[0].inputs, {
    messages: payload().messages,
    max_tokens: 1200,
    stream: false,
    response_format: { type: "json_schema", json_schema: payload().response_format.json_schema.schema }
  });
  assert.equal(calls[0].options.returnRawResponse, true);
  assert.ok(calls[0].options.signal instanceof AbortSignal);
  assert.equal(calls[0].options.signal.aborted, false);
});

test("IPv6, legacy max_tokens and structured native response preserve JSON semantics", async () => {
  const { worker, environment, calls } = fixture(() => nativeResponse(decision));
  const body = payload({ max_tokens: 1200 });
  delete body.max_completion_tokens;
  const response = await worker.fetch(request({
    body: JSON.stringify(body),
    headers: { "cf-connecting-ip": "2a06:dd00:1:4::4d9" }
  }), environment);

  assert.equal(response.status, 200);
  const completion = await response.json();
  assert.deepEqual(JSON.parse(completion.choices[0].message.content), decision);
  assert.equal(calls.length, 1);
  assert.equal(calls[0].inputs.max_tokens, 1200);
});

test("routes, model, limits and unsupported SDK extensions fail before AI", async () => {
  const { worker, environment, calls } = fixture();
  const badRequests = [
    request({ path: "/api/v1/models" }),
    request({ path: "/api/v1/chat/completions?upstream=https://evil.example" }),
    request({ path: "/health?secret=value", method: "GET" }),
    request({ method: "GET" }),
    request({ method: "OPTIONS" }),
    ...[
      { model: "paid-model" },
      { models: ["another-model"] },
      { max_completion_tokens: 1201 },
      { max_completion_tokens: 0 },
      { max_completion_tokens: 1.5 },
      { max_completion_tokens: "1200" },
      { max_completion_tokens: null },
      { max_completion_tokens: undefined },
      { max_tokens: 1199 },
      { stream: true },
      { stream: "false" },
      { reasoning_effort: "high" },
      { response_format: { type: "json_schema", json_schema: {} } },
      { response_format: { type: "json_schema", json_schema: { schema: null } } },
      { response_format: { type: "json_schema", json_schema: { schema: [] } } },
      { n: 2 },
      { plugins: [{ id: "web" }] }
    ].map((overrides) => request({ body: JSON.stringify(payload(overrides)) })),
    request({ body: "{bad-json" }),
    request({ headers: { "content-type": "text/plain" } })
  ];
  for (const incoming of badRequests) {
    const response = await worker.fetch(incoming, environment);
    assert.ok(response.status >= 400 && response.status < 500);
  }
  assert.equal(calls.length, 0);
});

test("duplicate and escaped JSON keys cannot select another native model or token budget", async () => {
  const { worker, environment, calls } = fixture();
  const body = '{"model":"paid-model","max_completion_tokens":9000,'
    + JSON.stringify(payload()).slice(1);
  const response = await worker.fetch(request({ body }), environment);

  assert.equal(response.status, 200);
  assert.equal(calls.length, 1);
  assert.equal(calls[0].model, model);
  assert.equal(calls[0].inputs.max_tokens, 1200);
  assert.equal(Object.hasOwn(calls[0].inputs, "model"), false);
  const forbiddenLast = JSON.stringify(payload()).slice(0, -1)
    + ',"mo\\u0064el":"paid-model"}';
  assert.equal((await worker.fetch(request({ body: forbiddenLast }), environment)).status, 400);
  assert.equal(calls.length, 1);
});

test("UTF-8 request boundary permits 16 KiB and rejects one byte more", async () => {
  const { worker, environment, calls } = fixture();
  const messages = [{ role: "user", content: "😀" }];
  const base = JSON.stringify(payload({ messages }));
  const exact = base + " ".repeat(16 * 1024 - Buffer.byteLength(base));

  assert.equal((await worker.fetch(request({ body: exact }), environment)).status, 200);
  assert.equal((await worker.fetch(request({ body: exact + " " }), environment)).status, 413);
  assert.equal((await worker.fetch(request({ body: "{}", headers: { "content-length": "16385" } }), environment)).status, 413);
  assert.equal(calls.length, 1);
  assert.deepEqual(calls[0].inputs.messages, messages);
});

test("chunked request overflow cancels its reader without running the model", async () => {
  let cancelled = false;
  const { worker, environment, calls } = fixture();
  const body = new ReadableStream({
    start(controller) {
      controller.enqueue(new Uint8Array(8192));
      controller.enqueue(new Uint8Array(8193));
    },
    cancel() {
      cancelled = true;
    }
  });
  const response = await worker.fetch(request({ body }), environment);

  assert.equal(response.status, 413);
  assert.equal(cancelled, true);
  assert.equal(calls.length, 0);
});

test("native response byte limit accepts exactly 256 KiB and rejects chunked overflow", async () => {
  let size = 256 * 1024;
  const base = JSON.stringify({ response: decision });
  const { worker, environment, calls } = fixture(() => {
    const bytes = new TextEncoder().encode(base + " ".repeat(size - Buffer.byteLength(base)));
    return new Response(new ReadableStream({
      start(controller) {
        controller.enqueue(bytes.slice(0, 8192));
        controller.enqueue(bytes.slice(8192));
        controller.close();
      }
    }));
  });

  const exact = await worker.fetch(request(), environment);
  assert.equal(exact.status, 200);
  assert.deepEqual(JSON.parse((await exact.json()).choices[0].message.content), decision);

  size++;
  const exceeded = await worker.fetch(request(), environment);
  assert.equal(exceeded.status, 502);
  assert.equal((await exceeded.json()).error.code, "provider_response_too_large");
  assert.equal(calls.length, 2);
});

test("declared native response overflow cancels before buffering", async () => {
  let cancelled = false;
  const { worker, environment, calls } = fixture(() => new Response(new ReadableStream({
    start(controller) {
      controller.enqueue(new TextEncoder().encode("partial"));
    },
    cancel() {
      cancelled = true;
    }
  }), { headers: { "content-length": String(256 * 1024 + 1) } }));
  const response = await worker.fetch(request(), environment);

  assert.equal(response.status, 502);
  assert.equal((await response.json()).error.code, "provider_response_too_large");
  assert.equal(cancelled, true);
  assert.equal(calls.length, 1);
});

test("OpenAI wrapping cannot expand a native result beyond 256 KiB", async () => {
  const nativeBody = JSON.stringify({ response: "x".repeat(256 * 1024 - 100) });
  assert.ok(Buffer.byteLength(nativeBody) < 256 * 1024);
  const { worker, environment, calls } = fixture(() => new Response(nativeBody));
  const response = await worker.fetch(request(), environment);

  assert.equal(response.status, 502);
  assert.equal((await response.json()).error.code, "provider_response_too_large");
  assert.equal(calls.length, 1);
});

test("native failures do not leak raw errors or headers and are never retried", async () => {
  let status = 403;
  const privateError = "private binding failure must not escape";
  const { worker, environment, calls } = fixture(() => {
    if (status === 0) {
      throw new Error(privateError);
    }
    return new Response(privateError, {
      status,
      headers: { location: "https://must-not-follow.example", "set-cookie": "private=secret" }
    });
  });
  for (const providerStatus of [302, 403, 429, 500, 0]) {
    status = providerStatus;
    const response = await worker.fetch(request(), environment);
    assert.equal(response.status, 502);
    assert.equal(response.headers.get("location"), null);
    assert.equal(response.headers.get("set-cookie"), null);
    const body = await response.text();
    assert.equal(body.includes(privateError), false);
    assert.equal(body.includes("private=secret"), false);
  }
  assert.equal(calls.length, 5);
});

test("missing, empty and malformed native completions cannot become SDK success", async () => {
  let nativeBody = "{}";
  const { worker, environment, calls } = fixture(() => new Response(nativeBody));
  for (const result of [{}, { response: null }, { response: "" }, { response: [] }, { response: 0 }]) {
    nativeBody = JSON.stringify(result);
    const response = await worker.fetch(request(), environment);
    assert.equal(response.status, 502);
    assert.equal((await response.json()).error.code, "provider_invalid_response");
  }
  nativeBody = "not-json-private-error";
  const malformed = await worker.fetch(request(), environment);
  assert.equal(malformed.status, 502);
  assert.equal((await malformed.text()).includes(nativeBody), false);
  assert.equal(calls.length, 6);
});

test("native inference deadline signals cancellation and returns one safe 504", async () => {
  const { worker, environment, calls } = fixture((_model, _inputs, options) => new Promise((_resolve, reject) => {
    options.signal.addEventListener("abort", () => reject(new Error("private timeout failure")), { once: true });
  }), { timeoutMs: 10 });
  const response = await worker.fetch(request(), environment);

  assert.equal(response.status, 504);
  assert.equal((await response.json()).error.code, "provider_timeout");
  assert.equal(calls.length, 1);
  assert.equal(calls[0].options.signal.aborted, true);
});

test("the same deadline cancels a stalled native response body without retry", async () => {
  const { worker, environment, calls } = fixture((_model, _inputs, options) => new Response(new ReadableStream({
    start(controller) {
      controller.enqueue(new TextEncoder().encode('{"response":'));
      options.signal.addEventListener("abort", () => controller.error(new Error("private body failure")), { once: true });
    }
  })), { timeoutMs: 10 });
  const response = await worker.fetch(request(), environment);

  assert.equal(response.status, 504);
  assert.equal((await response.json()).error.code, "provider_timeout");
  assert.equal(calls.length, 1);
  assert.equal(calls[0].options.signal.aborted, true);
});
