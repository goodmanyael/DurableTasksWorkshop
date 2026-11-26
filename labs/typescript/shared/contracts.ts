export interface Order {
  orderId: string;
  sku: string;
  quantity: number;
  approvalSeconds: number;
}

export interface Proposal {
  order: Order;
  price: number;
  delivery: string;
}

export interface Decision {
  proposalKey: string;
  approved: boolean;
}

export function proposalKey(proposal: Proposal): string {
  return JSON.stringify(proposal);
}

export function validateOrder(order: Order): void {
  if (!order || !/^[a-zA-Z0-9_-]{1,80}$/.test(order.orderId) || order.sku !== "WIDGET" ||
      !Number.isSafeInteger(order.quantity) || order.quantity < 1 || order.quantity > 5 ||
      !Number.isSafeInteger(order.approvalSeconds) || order.approvalSeconds < 1 ||
      order.approvalSeconds > 3600) {
    throw new Error("Use an order business key, WIDGET, quantity 1..5 and approvalSeconds 1..3600.");
  }
}

export function calculatePrice(order: Order): number {
  return order.quantity * 20;
}

export function estimateDelivery(_order: Order): string {
  return "standard";
}
