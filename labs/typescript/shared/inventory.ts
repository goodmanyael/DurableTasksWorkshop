import { DatabaseSync } from "node:sqlite";
import { mkdirSync } from "node:fs";
import { dirname } from "node:path";
import { Order, validateOrder } from "./contracts.js";

interface Hold {
  business_key: string;
  request: string;
  quantity: number;
  expires_at: number;
  status: string;
}

function requestIdentity(order: Order): string {
  return JSON.stringify({
    orderId: order.orderId,
    sku: order.sku,
    quantity: order.quantity,
    approvalSeconds: order.approvalSeconds
  });
}

export class Inventory {
  private readonly db: DatabaseSync;

  constructor(path: string) {
    mkdirSync(dirname(path), { recursive: true });
    this.db = new DatabaseSync(path);
    this.db.exec(`
      PRAGMA busy_timeout = 5000;
      PRAGMA journal_mode = WAL;
      CREATE TABLE IF NOT EXISTS stock (sku TEXT PRIMARY KEY, quantity INTEGER NOT NULL CHECK(quantity >= 0));
      INSERT OR IGNORE INTO stock VALUES ('WIDGET', 5);
      CREATE TABLE IF NOT EXISTS holds (
        business_key TEXT PRIMARY KEY, request TEXT NOT NULL, quantity INTEGER NOT NULL,
        expires_at INTEGER NOT NULL, status TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS turns (
        turn_key TEXT PRIMARY KEY, request TEXT NOT NULL, result TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS injections (business_key TEXT PRIMARY KEY);
    `);
  }

  close(): void {
    this.db.close();
  }

  private transaction<T>(action: () => T): T {
    this.db.exec("BEGIN IMMEDIATE");
    try {
      const result = action();
      this.db.exec("COMMIT");
      return result;
    } catch (error) {
      this.db.exec("ROLLBACK");
      throw error;
    }
  }

  private expire(now: number): void {
    this.db.prepare("UPDATE holds SET status = 'expired' WHERE status = 'held' AND expires_at <= ?").run(now);
  }

  private find(order: Order): Hold | undefined {
    const hold = this.db.prepare("SELECT * FROM holds WHERE business_key = ?").get(order.orderId) as
      unknown as Hold | undefined;
    if (hold && hold.request !== requestIdentity(order)) {
      throw new Error("Business key reused with a mismatched immutable request.");
    }
    return hold;
  }

  reserve(order: Order, now = Date.now()): string {
    validateOrder(order);
    return this.transaction(() => {
      this.expire(now);
      const existing = this.find(order);
      if (existing) {
        return existing.status;
      }
      const stock = this.db.prepare("SELECT quantity FROM stock WHERE sku = ?").get(order.sku)!;
      const held = this.db.prepare("SELECT COALESCE(SUM(quantity), 0) AS quantity FROM holds WHERE status = 'held'").get()!;
      if (Number(stock.quantity) - Number(held.quantity) < order.quantity) {
        throw new Error("Insufficient unreserved stock.");
      }
      this.db.prepare("INSERT INTO holds VALUES (?, ?, ?, ?, 'held')").run(
        order.orderId, requestIdentity(order), order.quantity, now + order.approvalSeconds * 1000);
      return "held";
    });
  }

  finish(order: Order, approved: boolean, now = Date.now()): string {
    validateOrder(order);
    return this.transaction(() => {
      this.expire(now);
      const hold = this.find(order);
      if (!hold) {
        throw new Error("No reservation for this business key.");
      }
      if (hold.status !== "held") {
        if ((hold.status === "confirmed" && !approved) || (hold.status === "released" && approved)) {
          throw new Error("A final decision cannot be reversed.");
        }
        return hold.status;
      }
      const status = approved ? "confirmed" : "released";
      if (approved) {
        const update = this.db.prepare("UPDATE stock SET quantity = quantity - ? WHERE sku = ? AND quantity >= ?")
          .run(order.quantity, order.sku, order.quantity);
        if (update.changes !== 1) {
          throw new Error("Stock invariant violated.");
        }
      }
      this.db.prepare("UPDATE holds SET status = ? WHERE business_key = ?").run(status, order.orderId);
      return status;
    });
  }

  scriptedTurn(key: string, request: unknown, produce: () => unknown): unknown {
    return this.transaction(() => {
      const serialized = JSON.stringify(request);
      const existing = this.db.prepare("SELECT request, result FROM turns WHERE turn_key = ?").get(key);
      if (existing) {
        if (existing.request !== serialized) {
          throw new Error("Turn key reused with a different request.");
        }
        return JSON.parse(String(existing.result));
      }
      const result = produce();
      this.db.prepare("INSERT INTO turns VALUES (?, ?, ?)").run(key, serialized, JSON.stringify(result));
      return result;
    });
  }

  injectOnce(key: string): boolean {
    return this.db.prepare("INSERT OR IGNORE INTO injections VALUES (?)").run(key).changes === 1;
  }

  snapshot(): unknown {
    return this.transaction(() => {
      this.expire(Date.now());
      return {
        stock: this.db.prepare("SELECT * FROM stock").all(),
        holds: this.db.prepare("SELECT * FROM holds ORDER BY business_key").all(),
        turns: this.db.prepare("SELECT * FROM turns ORDER BY turn_key").all(),
        injections: this.db.prepare("SELECT * FROM injections").all()
      };
    });
  }
}
