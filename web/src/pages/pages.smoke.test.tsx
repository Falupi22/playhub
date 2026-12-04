import { MantineProvider } from "@mantine/core";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { MemoryRouter, Route, Routes } from "react-router";
import { afterEach, describe, expect, it, vi } from "vitest";
import { AppLayout } from "../components/AppLayout";
import { FriendsPage } from "./FriendsPage";
import { HomePage } from "./HomePage";
import { LobbyPage } from "./LobbyPage";

const me = { id: "me", displayName: "Dana", username: "dana", email: "dana@example.com", avatarUrl: null, role: "Player", createdAt: "2026-01-01", providers: ["google"] };

const API: Record<string, unknown> = {
  "/api/me": me,
  "/api/live": { online: 3, rooms: 2, playing: { bingo: 1 } },
  "/api/friends": {
    friends: [{ id: "f1", name: "Yoni", avatarUrl: null, online: true, inRoomGame: "backgammon", since: "2026-11-01T10:00:00Z", unread: 2 }],
    incoming: [{ userId: "f2", name: "Noa", avatarUrl: null, sentAt: "2026-12-01T10:00:00Z" }],
    outgoing: [],
  },
  "/api/parties": [
    {
      id: "p1",
      name: "Friday crew",
      ownerId: "me",
      members: [
        { id: "me", name: "Dana", avatarUrl: null, online: true },
        { id: "f1", name: "Yoni", avatarUrl: null, online: true },
      ],
      unread: 1,
      createdAt: "2026-11-01T10:00:00Z",
    },
  ],
  "/api/friends/f1/messages": [{ id: 1, fromId: "f1", toId: "me", text: "rematch?", sentAt: "2026-12-04T10:00:00Z", read: false }],
  "/api/rooms?gameType=twentyq": [],
};

function renderAt(path: string, page: React.ReactNode, routePath: string) {
  Element.prototype.scrollTo ??= function () {}; // not in jsdom
  vi.stubGlobal(
    "fetch",
    vi.fn((url: string) => {
      const body = API[url];
      return Promise.resolve(
        body === undefined ? new Response(null, { status: 204 }) : new Response(JSON.stringify(body), { status: 200, headers: { "Content-Type": "application/json" } }),
      );
    }),
  );
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <MantineProvider env="test">
        <MemoryRouter initialEntries={[path]}>
          <Routes>
            <Route element={<AppLayout />}>
              <Route path={routePath} element={page} />
            </Route>
          </Routes>
        </MemoryRouter>
      </MantineProvider>
    </QueryClientProvider>,
  );
}

describe("redesigned pages render without errors", () => {
  afterEach(() => {
    cleanup();
    vi.unstubAllGlobals();
  });

  it("home shows every game and the live counter", async () => {
    renderAt("/", <HomePage />, "/");
    expect(await screen.findByText(/3 players online/)).toBeInTheDocument();
    for (const name of ["Bingo", "Tic Tac Toe", "Backgammon", "20 Questions", "Story Duel"]) {
      expect(screen.getAllByText(name).length).toBeGreaterThan(0);
    }
    // Friend requests + unread messages show up as a badge on the Friends link.
    expect((await screen.findAllByText("4")).length).toBeGreaterThan(0);
  });

  it("friends page lists friends, requests and opens a chat", async () => {
    renderAt("/friends?chat=f1", <FriendsPage />, "/friends");
    expect(await screen.findByText("rematch?")).toBeInTheDocument();
    expect(screen.getByText("Playing Backgammon")).toBeInTheDocument();
    expect(screen.getByText(/Waiting for you \(1\)/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole("tab", { name: "Parties" }));
    expect(await screen.findByText("Friday crew")).toBeInTheDocument();
  });

  it("an AI game lobby offers a solo game with the AI host", async () => {
    renderAt("/play/twentyq", <LobbyPage />, "/play/:gameType");
    expect(await screen.findByRole("button", { name: /play solo with the ai/i })).toBeInTheDocument();
  });
});
