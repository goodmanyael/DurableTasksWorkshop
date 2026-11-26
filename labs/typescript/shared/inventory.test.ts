import { test } from "node:test";
import assert from "node:assert/strict";
import { randomUUID } from "node:crypto";
import { resolve } from "node:path";
import { Inventory } from "./inventory.js";
import { Order } from "./contracts.js";

function order(orderId: string, quantity = 1): Order {
  return { orderId, sku: "WIDGET", quantity, approvalSeconds: 60 };
}

function store(): Inventory {
  return new Inventory(resolve(".workshop", `ts-unit-${randomUUID()}`, "inventory.db"));
}

test("commit survives reopen; exact retries cannot oversell or reverse a final decision", () => {
  const path = resolve(".workshop", `ts-unit-${randomUUID()}`, "inventory.db");
  const first = new Inventory(path);
  const second = new Inventory(path);
  try {
    assert.equal(first.reserve(order("last", 5), 1000), "held");
    assert.throws(() => second.reserve(order("loser"), 1000), /Insufficient/);
    assert.equal(second.reserve(order("last", 5), 1000), "held");
    assert.equal(second.reserve({ approvalSeconds: 60, quantity: 5, sku: "WIDGET", orderId: "last" }, 1000), "held");
    assert.throws(() => second.reserve(order("last", 4), 1000), /mismatched/);
    assert.equal(first.finish(order("last", 5), true, 2000), "confirmed");
    assert.equal(second.finish(order("last", 5), true, 2000), "confirmed");
    assert.throws(() => first.finish(order("last", 5), false, 2000), /reversed/);
  } finally {
    first.close();
    second.close();
  }
  const reopened = new Inventory(path);
  try {
    assert.equal(reopened.finish(order("last", 5), true, 2000), "confirmed");
    assert.throws(() => reopened.reserve(order("new"), 2000), /Insufficient/);
  } finally {
    reopened.close();
  }
});

test("expiry and release restore capacity but never resurrect or alter the old hold", () => {
  const inventory = store();
  try {
    assert.equal(inventory.reserve(order("old", 5), 1000), "held");
    assert.equal(inventory.finish(order("old", 5), true, 61000), "expired");
    assert.equal(inventory.reserve(order("old", 5), 62000), "expired");
    assert.throws(() => inventory.finish(order("old", 4), true, 62000), /mismatched/);
    assert.equal(inventory.reserve(order("new", 5), 62000), "held");
    assert.equal(inventory.finish(order("new", 5), false, 63000), "released");
    assert.equal(inventory.finish(order("new", 5), false, 64000), "released");
    assert.throws(() => inventory.finish(order("new", 5), true, 64000), /reversed/);
    assert.equal(inventory.reserve(order("next", 5), 65000), "held");
  } finally {
    inventory.close();
  }
});

test("scripted provider records one result per immutable turn key", () => {
  const inventory = store();
  let calls = 0;
  try {
    const produce = (): unknown => {
      calls++;
      return { reply: "synthetic" };
    };
    assert.deepEqual(inventory.scriptedTurn("ticket:Policy", { ticket: "ticket" }, produce), { reply: "synthetic" });
    assert.deepEqual(inventory.scriptedTurn("ticket:Policy", { ticket: "ticket" }, produce), { reply: "synthetic" });
    assert.equal(calls, 1);
    assert.throws(() => inventory.scriptedTurn("ticket:Policy", { ticket: "other" }, produce), /different request/);
  } finally {
    inventory.close();
  }
});
