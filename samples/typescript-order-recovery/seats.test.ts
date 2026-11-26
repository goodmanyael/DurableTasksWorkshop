import { test } from "node:test";
import assert from "node:assert/strict";
import { rmSync } from "node:fs";
import { resolve } from "node:path";
import { randomUUID } from "node:crypto";
import { Seats } from "./seats.js";

test("conference pass proposal survives retry; altered budget or approval cannot consume another pass", () => {
  const folder = resolve(".workshop", "tests", randomUUID());
  const seats = new Seats(resolve(folder, "passes.db"));
  try {
    const trip = { tripId: "conference", passes: 1, approvalSeconds: 180 };
    const proposal = seats.hold(trip);
    assert.deepEqual(seats.hold(trip), proposal);
    assert.throws(() => seats.hold({ ...trip, passes: 2 }), /mismatched trip/);
    assert.throws(() => seats.finish({ ...proposal, budgetCents: proposal.budgetCents + 1 }, true), /mismatch/);
    assert.equal(seats.finish(proposal, true), "confirmed");
    assert.equal(seats.finish(proposal, true), "confirmed");
    assert.throws(() => seats.finish(proposal, false), /cannot be reversed/);
    const snapshot = seats.snapshot() as { stock: { quantity: number }[]; holds: unknown[] };
    assert.equal(snapshot.stock[0].quantity, 2);
    assert.equal(snapshot.holds.length, 1);
  } finally { seats.close(); rmSync(folder, { recursive: true, force: true }); }
});
