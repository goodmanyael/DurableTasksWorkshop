import { DatabaseSync } from "node:sqlite";
import { mkdirSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { createHash } from "node:crypto";

export interface ConferenceTrip { tripId: string; passes: number; approvalSeconds: number }
export interface PassProposal {
  tripId: string; passes: number; proposalId: string; reservationId: string;
  budgetCents: number; holdExpiresAt: number; priceValidUntil: number;
}
export function validateTrip(trip: ConferenceTrip): void {
  if (!/^[A-Za-z0-9_-]{1,80}$/.test(trip.tripId) || !Number.isInteger(trip.passes) ||
      trip.passes < 1 || trip.passes > 3 || !Number.isInteger(trip.approvalSeconds) || trip.approvalSeconds < 1) {
    throw new Error("ConferenceTrip requires a safe tripId, 1–3 passes and positive approvalSeconds.");
  }
}

export function withSeats<T>(action: (seats: Seats) => T): T {
  if (!process.env.WORKSHOP_STATE_DIR) throw new Error("Set WORKSHOP_STATE_DIR");
  const seats = new Seats(process.env.WORKSHOP_DB ?? resolve(process.env.WORKSHOP_STATE_DIR, "conference-passes.db"));
  try { return action(seats); } finally { seats.close(); }
}

export class Seats {
  private readonly db: DatabaseSync;
  constructor(path: string) {
    mkdirSync(dirname(path), { recursive: true });
    this.db = new DatabaseSync(path);
    this.db.exec(`
      PRAGMA busy_timeout=30000; PRAGMA journal_mode=WAL;
      CREATE TABLE IF NOT EXISTS stock(sku TEXT PRIMARY KEY,quantity INTEGER NOT NULL CHECK(quantity>=0));
      INSERT OR IGNORE INTO stock VALUES('conference-pass',3);
      CREATE TABLE IF NOT EXISTS holds(trip_id TEXT PRIMARY KEY,request TEXT NOT NULL,proposal TEXT NOT NULL,status TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS turns(turn_key TEXT PRIMARY KEY,request TEXT NOT NULL,result TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS injections(trip_id TEXT PRIMARY KEY);
    `);
  }
  close(): void { this.db.close(); }
  private transaction<T>(action: () => T): T {
    this.db.exec("BEGIN IMMEDIATE");
    try { const result = action(); this.db.exec("COMMIT"); return result; }
    catch (error) { this.db.exec("ROLLBACK"); throw error; }
  }
  private expire(): void {
    const expired = this.db.prepare("SELECT trip_id,proposal FROM holds WHERE status='held'").all();
    for (const row of expired) {
      const pass = JSON.parse(String(row.proposal)) as PassProposal;
      if (pass.holdExpiresAt <= Date.now()) {
        this.db.prepare("UPDATE holds SET status='expired' WHERE trip_id=?").run(pass.tripId);
        this.db.prepare("UPDATE stock SET quantity=quantity+?").run(pass.passes);
      }
    }
  }
  hold(trip: ConferenceTrip): PassProposal {
    validateTrip(trip);
    return this.transaction(() => {
      this.expire();
      const request = JSON.stringify(trip);
      const existing = this.db.prepare("SELECT * FROM holds WHERE trip_id=?").get(trip.tripId);
      if (existing) {
        if (existing.request !== request) throw new Error("HoldSeat key reused with mismatched trip");
        return JSON.parse(String(existing.proposal));
      }
      const changed = this.db.prepare("UPDATE stock SET quantity=quantity-? WHERE quantity>=?")
        .run(trip.passes, trip.passes);
      if (changed.changes !== 1) throw new Error("No conference passes available");
      const now = Date.now();
      const proposal = { tripId: trip.tripId, passes: trip.passes, reservationId: `pass:${trip.tripId}:v1`,
        budgetCents: 134000 + trip.passes * 45000, holdExpiresAt: now + trip.approvalSeconds * 1000,
        priceValidUntil: now + 600000 };
      const result = { ...proposal, proposalId: createHash("sha256").update(JSON.stringify(proposal)).digest("hex") };
      this.db.prepare("INSERT INTO holds VALUES(?,?,?,'held')").run(trip.tripId, request, JSON.stringify(result));
      return result;
    });
  }
  finish(proposal: PassProposal, approved: boolean): string {
    return this.transaction(() => {
      this.expire();
      const hold = this.db.prepare("SELECT * FROM holds WHERE trip_id=?").get(proposal.tripId);
      if (!hold || hold.proposal !== JSON.stringify(proposal)) throw new Error("Immutable pass proposal mismatch");
      if (hold.status !== "held") {
        if (hold.status === "confirmed" && !approved || hold.status === "released" && approved)
          throw new Error("Final manager decision cannot be reversed");
        return String(hold.status);
      }
      const status = approved && Date.now() < proposal.priceValidUntil ? "confirmed" : "released";
      this.db.prepare("UPDATE holds SET status=? WHERE trip_id=?").run(status, proposal.tripId);
      if (status === "released") this.db.prepare("UPDATE stock SET quantity=quantity+?").run(proposal.passes);
      return status;
    });
  }
  draft(key: string, request: unknown, response: unknown): unknown {
    return this.transaction(() => {
      const serialized = JSON.stringify(request);
      const saved = this.db.prepare("SELECT * FROM turns WHERE turn_key=?").get(key);
      if (saved) {
        if (saved.request !== serialized) throw new Error("Travel draft key mismatch");
        return JSON.parse(String(saved.result));
      }
      this.db.prepare("INSERT INTO turns VALUES(?,?,?)").run(key, serialized, JSON.stringify(response));
      return response;
    });
  }
  snapshot(): unknown {
    return this.transaction(() => {
      this.expire();
      return { stock: this.db.prepare("SELECT * FROM stock").all(),
        holds: this.db.prepare("SELECT * FROM holds").all(), turns: this.db.prepare("SELECT * FROM turns").all(),
        injections: this.db.prepare("SELECT * FROM injections").all() };
    });
  }
  injectOnce(tripId: string): boolean {
    return this.db.prepare("INSERT OR IGNORE INTO injections VALUES(?)").run(tripId).changes === 1;
  }
  status(tripId: string): string {
    return String(this.db.prepare("SELECT status FROM holds WHERE trip_id=?").get(tripId)!.status);
  }
}
