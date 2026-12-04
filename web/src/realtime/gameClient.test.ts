import { describe, expect, it } from "vitest";
import { GameClient, hubErrorMessage } from "./gameClient";
import type { RoomSnapshot } from "../api/types";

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
