import { describe, expect, it } from "vitest";
import { GameClient, hubErrorMessage } from "./gameClient";
import type { ChatMessage, RoomSnapshot } from "../api/types";

function snapshot(code: string, version: number): RoomSnapshot {
  return {
    version,
    code,
    name: null,
    gameType: "bingo",
    hasPassword: false,
    leaderId: "a",
    status: "Lobby",
    maxPlayers: 30,
    members: [],
    bingo: null,
    ticTacToe: null,
  backgammon: null, twentyQ: null, story: null,
  };
}

describe("hubErrorMessage", () => {
  it("extracts the server's HubException text", () => {
    const e = new Error("An unexpected error occurred invoking 'JoinRoom' on the server. HubException: Wrong password.");
    expect(hubErrorMessage(e)).toBe("Wrong password.");
  });
  it("passes other errors through", () => {
    expect(hubErrorMessage(new Error("boom"))).toBe("boom");
  });
});

describe("GameClient snapshots", () => {
  it("ignores out-of-order (older) snapshots for the same room", () => {
    const client = new GameClient();
    const apply = (s: RoomSnapshot) => (client as unknown as { applySnapshot(s: RoomSnapshot): void }).applySnapshot(s);
    apply(snapshot("ABCDEF", 5));
    apply(snapshot("ABCDEF", 3));
    expect(client.getState().room?.version).toBe(5);
    apply(snapshot("ABCDEF", 6));
    expect(client.getState().room?.version).toBe(6);
  });

  it("notifies subscribers on change", () => {
    const client = new GameClient();
    let calls = 0;
    const unsubscribe = client.subscribe(() => calls++);
    (client as unknown as { applySnapshot(s: RoomSnapshot): void }).applySnapshot(snapshot("ZZZZZZ", 1));
    unsubscribe();
    (client as unknown as { applySnapshot(s: RoomSnapshot): void }).applySnapshot(snapshot("ZZZZZZ", 2));
    expect(calls).toBe(1);
  });
});

describe("GameClient chat", () => {
  type Internals = { addChat(m: ChatMessage[]): void; sendChat(text: string): Promise<void> };
  const line = (id: string, userId: string, text: string): ChatMessage => ({
    id,
    userId,
    name: userId,
    text,
    sentAt: new Date().toISOString(),
    system: false,
    aiInteractionId: null,
  });

  it("shows our line at once and swaps it for the server's copy", async () => {
    const client = new GameClient();
    const internals = client as unknown as Internals;
    let release!: () => void;
    internals.sendChat = () => new Promise<void>((r) => (release = r));
    const sending = client.sendChatFrom({ id: "me", name: "Tal" }, "hello");
    expect(client.getState().chat.map((m) => [m.text, m.pending])).toEqual([["hello", true]]);

    internals.addChat([line("s1", "me", "hello")]);
    release();
    await sending;
    expect(client.getState().chat.map((m) => [m.id, m.pending])).toEqual([["s1", undefined]]);
  });

  it("takes our line back out when sending fails", async () => {
    const client = new GameClient();
    (client as unknown as Internals).sendChat = () => Promise.reject(new Error("You are sending messages too fast."));
    await expect(client.sendChatFrom({ id: "me", name: "Tal" }, "spam")).rejects.toThrow("too fast");
    expect(client.getState().chat).toEqual([]);
  });
});

describe("GameClient typing", () => {
  it("stops showing a bot as typing once its line arrives", () => {
    const client = new GameClient();
    const internals = client as unknown as { set(p: object): void; addChat(m: ChatMessage[]): void };
    internals.set({ typing: [{ userId: "bot", name: "Captain Byte" }] });
    internals.addChat([
      { id: "b1", userId: "bot", name: "Captain Byte", text: "Ahoy!", sentAt: new Date().toISOString(), system: false, aiInteractionId: null },
    ]);
    expect(client.getState().typing).toEqual([]);
  });
});
