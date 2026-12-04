import { InjectionToken } from '@angular/core';
import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr';

/**
 * The slice of SignalR's `HubConnection` the app uses. Components and `RoomLive` depend on this, not on the
 * library, so tests can swap in a fake connection.
 */
export interface HubConnectionLike {
  on(methodName: string, handler: (...args: unknown[]) => void): void;
  onreconnecting(handler: (error?: Error) => void): void;
  onreconnected(handler: (connectionId?: string) => void): void;
  onclose(handler: (error?: Error) => void): void;
  start(): Promise<void>;
  stop(): Promise<void>;
}

export type HubConnectionFactory = (code: string) => HubConnectionLike;

/** Where the hub lives. Same origin as the page (the dev proxy forwards `/hubs`), so the HTTP-only cookie is sent. */
export function hubUrl(code: string): string {
  return `/hubs/room?room=${encodeURIComponent(code)}`;
}

/**
 * Creates the real connection (the URL is made absolute first, which every SignalR build resolves the same way). It authenticates with the room's cookie, never with a token in the URL, and
 * retries on its own after a drop (0, 2, 10 and 30 seconds, then it reports the connection closed).
 */
export const HUB_CONNECTION_FACTORY = new InjectionToken<HubConnectionFactory>(
  'HUB_CONNECTION_FACTORY',
  {
    providedIn: 'root',
    factory: () => (code: string) =>
      new HubConnectionBuilder()
        .withUrl(new URL(hubUrl(code), window.location.href).toString())
        .withAutomaticReconnect()
        .configureLogging(LogLevel.Warning)
        .build(),
  },
);
