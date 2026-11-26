import { createRequire } from "node:module";
import { dirname, join } from "node:path";
import express, { type ErrorRequestHandler } from "express";
import { apiReference } from "@scalar/express-api-reference";
import { OrchestrationStatus, type TaskHubGrpcClient } from "@microsoft/durabletask-js";
import { calculatePrice, estimateDelivery, validateOrder } from "./contracts.js";
import { stopTelemetry, workshopLogger } from "./telemetry.js";

interface ApiOptions {
  collection: "orders" | "trips";
  orchestrator: string;
  client?: TaskHubGrpcClient;
  validate(input: unknown): void;
  example(id: string): unknown;
  naive(id: string): unknown;
  stock?: () => unknown;
  stop?: () => Promise<void>;
}

const statusNames: Record<number, string> = {
  [OrchestrationStatus.RUNNING]: "Running",
  [OrchestrationStatus.COMPLETED]: "Completed",
  [OrchestrationStatus.FAILED]: "Failed",
  [OrchestrationStatus.TERMINATED]: "Terminated",
  [OrchestrationStatus.PENDING]: "Pending",
  [OrchestrationStatus.SUSPENDED]: "Suspended",
  [OrchestrationStatus.CONTINUED_AS_NEW]: "ContinuedAsNew"
};

export async function serveApi(options: ApiOptions): Promise<void> {
  const app = express();
  app.use(express.json());
  const root = `/${options.collection}`;
  const naiveRoot = `/naive${root}`;
  const idParameter = [{ name: "id", in: "path", required: true, schema: { type: "string" } }];
  const responses = { "200": { description: "Result" }, "400": { description: "Invalid request" } };
  const spec = {
    openapi: "3.1.0",
    info: { title: `Durable workshop ${options.collection} API`, version: "1.0.0" },
    paths: {
      [`${naiveRoot}/{id}`]: {
        post: { summary: "Start an in-memory example", parameters: idParameter, responses },
        get: { summary: "Inspect in-memory state", parameters: idParameter, responses }
      },
      [`${naiveRoot}/{id}/decision`]: {
        post: { summary: "Decide the in-memory example", parameters: idParameter,
          requestBody: { required: true, content: { "application/json": {
            schema: { type: "object", properties: { approved: { type: "boolean" } }, required: ["approved"] },
            example: { approved: true }
          } } }, responses }
      },
      [`${root}/{id}`]: {
        post: { summary: "Start a durable workflow", parameters: idParameter,
          requestBody: { required: true, content: { "application/json": {
            schema: { type: "object" }, example: options.example("example")
          } } }, responses },
        get: { summary: "Inspect durable state", parameters: idParameter, responses }
      },
      [`${root}/{id}/history`]: {
        get: { summary: "Inspect durable history", parameters: idParameter, responses }
      },
      [`${root}/{id}/decision`]: {
        post: { summary: "Submit the inspected proposal decision", parameters: idParameter,
          requestBody: { required: true, content: { "application/json": {
            schema: { type: "object", properties: {
              proposalKey: { type: "string" }, approved: { type: "boolean" }
            }, required: ["proposalKey", "approved"] },
            example: { proposalKey: "copy from custom status", approved: true }
          } } }, responses }
      },
      ...(options.stock ? { "/stock": { get: { summary: "Inspect stock", responses } } } : {})
    }
  };
  const require = createRequire(import.meta.url);
  const bundle = join(dirname(require.resolve("@scalar/api-reference")), "browser", "standalone.js");
  app.get("/scalar.js", (_request, response) => response.sendFile(bundle, { dotfiles: "allow" }));
  app.get("/openapi.json", (_request, response) => response.json(spec));
  app.get("/scalar", apiReference({
    url: "/openapi.json",
    cdn: "/scalar.js",
    telemetry: false,
    agent: { disabled: true },
    showDeveloperTools: "never",
    hideClientButton: true,
    withDefaultFonts: false
  }));
  app.get("/", (_request, response) => response.redirect("/scalar"));
  app.get("/health", (_request, response) => response.json({ status: "ready" }));

  const naive = new Map<string, { details: unknown; status: string }>();
  app.post(`${naiveRoot}/:id`, (request, response) => {
    const id = request.params.id;
    if (!/^[A-Za-z0-9_-]{1,80}$/.test(id)) {
      response.status(400).json({ error: "Use a safe ID of 1–80 letters, digits, hyphens or underscores." });
      return;
    }
    if (naive.has(id)) {
      response.status(409).json({ error: "The in-memory example already exists." });
      return;
    }
    const value = { details: options.naive(id), status: "AwaitingApproval" };
    naive.set(id, value);
    response.status(201).json(value);
  });
  app.get(`${naiveRoot}/:id`, (request, response) => {
    const value = naive.get(request.params.id);
    if (!value) {
      response.sendStatus(404);
      return;
    }
    response.json(value);
  });
  app.post(`${naiveRoot}/:id/decision`, (request, response) => {
    const value = naive.get(request.params.id);
    if (!value) {
      response.sendStatus(404);
      return;
    }
    if (typeof request.body?.approved !== "boolean") {
      response.status(400).json({ error: "approved must be a boolean." });
      return;
    }
    if (value.status !== "AwaitingApproval") {
      response.status(409).json({ error: "This example is no longer waiting." });
      return;
    }
    value.status = request.body.approved ? "Approved" : "Declined";
    response.json(value);
  });
  app.post(`${root}/:id`, async (request, response) => {
    if (!options.client) {
      response.status(501).json({ error: "Add the Durable Task worker and client to complete this lab." });
      return;
    }
    if (!/^[A-Za-z0-9_-]{1,80}$/.test(request.params.id)) {
      response.status(400).json({ error: "Use a safe instance ID." });
      return;
    }
    try {
      options.validate(request.body);
    } catch (error) {
      response.status(400).json({ error: error instanceof Error ? error.message : "Invalid input." });
      return;
    }
    const id = await options.client.scheduleNewOrchestration(options.orchestrator, request.body, request.params.id);
    response.status(202).json({ instanceId: id });
  });
  app.get(`${root}/:id`, async (request, response) => {
    if (!options.client) {
      response.sendStatus(501);
      return;
    }
    const state = await options.client.getOrchestrationState(request.params.id, true);
    if (!state) {
      response.sendStatus(404);
      return;
    }
    response.json({ ...state, runtimeStatus: statusNames[state.runtimeStatus] });
  });
  app.get(`${root}/:id/history`, async (request, response) => {
    if (!options.client) {
      response.sendStatus(501);
      return;
    }
    response.json(await options.client.getOrchestrationHistory(request.params.id));
  });
  app.post(`${root}/:id/decision`, async (request, response) => {
    if (!options.client) {
      response.sendStatus(501);
      return;
    }
    if (typeof request.body?.proposalKey !== "string" || !request.body.proposalKey ||
        typeof request.body.approved !== "boolean") {
      response.status(400).json({ error: "Provide the inspected proposalKey and a boolean approved value." });
      return;
    }
    await options.client.raiseOrchestrationEvent(request.params.id, "Approval", request.body);
    response.sendStatus(202);
  });
  if (options.stock) {
    app.get("/stock", (_request, response) => response.json(options.stock!()));
  }
  const onError: ErrorRequestHandler = (error, _request, response, _next) => {
    workshopLogger.error(error instanceof Error ? error.stack ?? error.message : String(error));
    response.status(500).json({ error: "Request failed; inspect worker logs." });
  };
  app.use(onError);
  const port = Number(process.env.PORT ?? "3000");
  if (!Number.isInteger(port) || port < 0 || port > 65535) {
    throw new Error("PORT must be an integer between 0 and 65535.");
  }
  const server = await new Promise<ReturnType<typeof app.listen>>((resolve, reject) => {
    const listener = app.listen(port, "0.0.0.0", () => resolve(listener));
    listener.once("error", reject);
  });
  workshopLogger.info(`WORKSHOP API AND WORKER pid=${process.pid} listening on ${port}`);
  let stopping = false;
  for (const signal of ["SIGINT", "SIGTERM"] as const) {
    process.on(signal, () => {
      if (stopping) {
        return;
      }
      stopping = true;
      server.close(async () => {
        try {
          await options.stop?.();
        } catch (error) {
          workshopLogger.error(String(error));
          process.exitCode = 1;
        } finally {
          await stopTelemetry().catch(error => {
            console.error("Telemetry shutdown failed", error);
            process.exitCode = 1;
          });
        }
      });
    });
  }
}

export function naiveOrder(id: string): unknown {
  const order = { orderId: id, sku: "WIDGET", quantity: 1, approvalSeconds: 180 };
  validateOrder(order);
  console.log(`NAIVE Validate order=${id}`);
  const price = calculatePrice(order);
  console.log(`NAIVE Price order=${id}`);
  const delivery = estimateDelivery(order);
  console.log(`NAIVE Delivery order=${id}`);
  return { order, price, delivery };
}
