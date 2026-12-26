namespace ERP.Contracts.Sales;

/// <summary>
/// Minimal order read shape for cross-module consumers (Stage 31 Крок 4):
/// Delivery validates the order exists and prefills the shipment recipient
/// from <see cref="CustomerName"/>. Deliberately tiny — fields are added
/// additively (ADR 0004 §1) only when a second consumer needs them.
/// </summary>
/// <param name="OrderId">Sales order id (<c>sales."Orders".Id</c>).</param>
/// <param name="CustomerName">Order customer display name.</param>
public sealed record OrderSnapshot(int OrderId, string CustomerName);