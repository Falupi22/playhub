import { MantineProvider } from "@mantine/core";
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { BackgammonMatch, RoomSnapshot } from "../api/types";
import { gameClient } from "../realtime/gameClient";
import { BackgammonPanel } from "./BackgammonPanel";

// Standard opening position (absolute indexes; White positive).
const START = Array<number>(24).fill(0);
Object.entries({ 23: 2, 12: 5, 7: 3, 5: 5 }).forEach(([i, n]) => {
  START[Number(i)] = n;
  START[23 - Number(i)] = -n;
});

function room(match: Partial<BackgammonMatch>, me: "White" | "Black" = "White"): RoomSnapshot {
  const white = me === "White" ? "me" : "bot";
  const black = me === "White" ? "bot" : "me";
  return {
    version: 1,
    code: "ABC123",
    name: null,
    gameType: "backgammon",
    hasPassword: false,
    leaderId: "me",
    status: "Playing",
    maxPlayers: 2,
    members: [],
    bingo: null,
    ticTacToe: null,
    twentyQ: null,
    story: null,
    backgammon: {
      match: {
        points: START,
        players: [
          { userId: white, name: white === "me" ? "Tal" : "Robo Rita", color: "White", score: 0, bar: 0, off: 0, pips: 167 },
          { userId: black, name: black === "me" ? "Tal" : "Robo Rita", color: "Black", score: 0, bar: 0, off: 0, pips: 167 },
        ],
        currentTurn: "me",
        phase: "Moving",
        dice: [3, 1],
        remaining: [3, 1],
        legalMoves: [
          { from: 7, to: 4, die: 3 },
          { from: 5, to: 4, die: 1 },
          { from: 5, to: 2, die: 3 },
        ],
        canUndo: false,
        winnerId: null,
        result: null,
        forfeited: false,
        gameNumber: 1,
        lastTurnBy: null,
        lastTurnNotation: null,
        cubeValue: 1,
        cubeOwner: null,
        canDouble: false,
        declined: false,
        gamePoints: 0,
        toAct: match.currentTurn ?? "me",
        turnSeconds: 60,
        timeLeftMs: 42_000,
        ...match,
      },
    },
  };
}

const renderPanel = (snapshot: RoomSnapshot) =>
  render(
    <MantineProvider>
      <BackgammonPanel room={snapshot} meId="me" />
    </MantineProvider>,
  );

describe("BackgammonPanel", () => {
  afterEach(cleanup);

  it("shows the board from the player's side and moves a checker by clicking source then target", () => {
    const move = vi.spyOn(gameClient, "bgMove").mockResolvedValue(undefined);
    renderPanel(room({}));

    // White's 8-point holds 3 white checkers; its 5-point is empty and not yet a target.
    const eight = screen.getByRole("button", { name: "Point 8: 3 white" });
    const five = screen.getByRole("button", { name: "Point 5: empty" });
    expect(five).toBeDisabled();

    fireEvent.click(eight);
    const target = screen.getByRole("button", { name: "Point 5: empty, move here" });
    fireEvent.click(target);
    expect(move).toHaveBeenCalledWith(7, 3);
    move.mockRestore();
  });

  it("numbers points from Black's side for the Black player", () => {
    renderPanel(room({ currentTurn: "bot", legalMoves: [] }, "Black"));
    // Black's 6-point is absolute index 18, where Black has 5 checkers.
    expect(screen.getByRole("button", { name: "Point 6: 5 black" })).toBeInTheDocument();
    expect(screen.getByText("Robo Rita is moving…")).toBeInTheDocument();
  });

  it("offers the double before rolling and shows the clock", () => {
    const double = vi.spyOn(gameClient, "bgDouble").mockResolvedValue(undefined);
    renderPanel(room({ phase: "Rolling", dice: [], remaining: [], legalMoves: [], canDouble: true }));
    expect(screen.getByLabelText("Your time left: 42 seconds")).toHaveTextContent("0:42");
    fireEvent.click(screen.getByRole("button", { name: "Double to 2" }));
    expect(double).toHaveBeenCalled();
    double.mockRestore();
  });

  it("lets the player accept or decline a double", () => {
    const respond = vi.spyOn(gameClient, "bgRespondDouble").mockResolvedValue(undefined);
    renderPanel(room({ phase: "Doubled", currentTurn: "bot", toAct: "me", cubeValue: 2, cubeOwner: "me", dice: [], remaining: [], legalMoves: [] }));
    expect(screen.getByText("Robo Rita doubles: play for 4 or give up 2?")).toBeInTheDocument();
    expect(screen.getByLabelText(/Doubling cube: game worth 2, you own it/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: /Decline \(lose 2\)/ }));
    expect(respond).toHaveBeenCalledWith(false);
    respond.mockRestore();
  });

  it("asks to end the turn when there is no legal move", () => {
    renderPanel(room({ legalMoves: [] }));
    expect(screen.getByText("No legal moves with this roll: end your turn")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /End turn/ })).toBeEnabled();
  });

  it("says the turn is done once every die is used", () => {
    renderPanel(room({ legalMoves: [], remaining: [], canUndo: true }));
    expect(screen.getByText("Done: end your turn")).toBeInTheDocument();
  });
});
