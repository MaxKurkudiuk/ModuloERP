// Messaging admin models (Stage 30 Крок 8). Mirror
// ERP.Messaging/Admin/MessagingAdminDtos.cs: dates are ISO strings, Guid?
// arrives as a string or null. Queue depths are `long` on the wire — plain
// TS numbers are safe at realistic queue sizes.

export interface QueueSnapshot {
  name: string;
  isErrorQueue: boolean;
  ready: number;
  unacked: number;
  total: number;
  consumers: number;
}

export interface DlqMessage {
  messageId: string | null;
  queue: string;
  contentType: string | null;
  messageType: string | null;
  routingKey: string | null;
  enqueuedAt: string | null;
  payloadPreview: string | null;
}

// Success body of the replay/discard endpoints: { message } in Ukrainian.
export interface MessagingAction {
  message: string;
}
