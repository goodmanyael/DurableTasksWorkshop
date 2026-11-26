import { logs, SeverityNumber } from "@opentelemetry/api-logs";
import { OTLPLogExporter } from "@opentelemetry/exporter-logs-otlp-grpc";
import { OTLPMetricExporter } from "@opentelemetry/exporter-metrics-otlp-grpc";
import { OTLPTraceExporter } from "@opentelemetry/exporter-trace-otlp-grpc";
import { ExpressInstrumentation } from "@opentelemetry/instrumentation-express";
import { HttpInstrumentation } from "@opentelemetry/instrumentation-http";
import { BatchLogRecordProcessor } from "@opentelemetry/sdk-logs";
import { PeriodicExportingMetricReader } from "@opentelemetry/sdk-metrics";
import { NodeSDK } from "@opentelemetry/sdk-node";
import type { LogEvent, StructuredLogger } from "@microsoft/durabletask-js";

const sdk = process.env.OTEL_EXPORTER_OTLP_ENDPOINT ? new NodeSDK({
  traceExporter: new OTLPTraceExporter(),
  metricReaders: [new PeriodicExportingMetricReader({
    exporter: new OTLPMetricExporter(),
    exportIntervalMillis: 5000
  })],
  logRecordProcessors: [new BatchLogRecordProcessor({ exporter: new OTLPLogExporter() })],
  instrumentations: [
    new HttpInstrumentation({
      ignoreIncomingRequestHook: request => request.url === "/health" || request.url === "/alive"
    }),
    new ExpressInstrumentation()
  ]
}) : undefined;

// Aspire preloads this module before Express and the Durable Task SDK.
sdk?.start();

const severity = {
  error: SeverityNumber.ERROR,
  warn: SeverityNumber.WARN,
  info: SeverityNumber.INFO,
  debug: SeverityNumber.DEBUG
};

function emit(level: keyof typeof severity, message: string, event?: LogEvent): void {
  const attributes: Record<string, string | number | boolean> = {};
  if (event) {
    attributes["event.id"] = event.eventId;
    for (const [key, value] of Object.entries(event.properties ?? {})) {
      if (typeof value === "string" || typeof value === "number" || typeof value === "boolean") {
        attributes[key] = value;
      }
    }
  }
  logs.getLogger(event?.category ?? "Workshop").emit({
    severityNumber: severity[level],
    severityText: level.toUpperCase(),
    body: message,
    attributes
  });
  if (level !== "debug") {
    console[level](message);
  }
}

export const workshopLogger: StructuredLogger = {
  error(message, ...args) {
    emit("error", [message, ...args].join(" "));
  },
  warn(message, ...args) {
    emit("warn", [message, ...args].join(" "));
  },
  info(message, ...args) {
    emit("info", [message, ...args].join(" "));
  },
  debug(message, ...args) {
    emit("debug", [message, ...args].join(" "));
  },
  logEvent(level, event, message) {
    emit(level, message, event);
  }
};

export async function stopTelemetry(): Promise<void> {
  await sdk?.shutdown();
}
