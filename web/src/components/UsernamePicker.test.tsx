import { MantineProvider } from "@mantine/core";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { UsernameGate, usernameProblem } from "./UsernamePicker";

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });

function setup(me: unknown) {
  const fetchMock = vi.fn((url: string, init?: RequestInit) => {
    if (url === "/api/me") return Promise.resolve(json(200, me));
    if (url === "/api/usernames/tal") return Promise.resolve(json(200, { username: "tal", available: false, reason: "@tal is already taken. Try another one." }));
    if (url.startsWith("/api/usernames/")) return Promise.resolve(json(200, { username: decodeURIComponent(url.split("/").pop()!), available: true, reason: null }));
    if (url === "/api/me/username" && init?.method === "PUT") return Promise.resolve(json(200, { username: "tal_f" }));
    return Promise.resolve(new Response(null, { status: 204 }));
  });
  vi.stubGlobal("fetch", fetchMock);
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <MantineProvider env="test">
        <UsernameGate />
      </MantineProvider>
    </QueryClientProvider>,
  );
  return fetchMock;
}

const type = (value: string) => fireEvent.change(screen.getByLabelText(/^username/i), { target: { value } });

describe("UsernameGate", () => {
  afterEach(() => {
    cleanup();
    vi.unstubAllGlobals();
  });

  it("asks a player without a username to pick one, says when it's taken, and claims a free one", async () => {
    const fetchMock = setup({ id: "u1", displayName: "Tal F", username: null, email: null, avatarUrl: null, role: "Player", createdAt: "", providers: [] });
    expect(await screen.findByText("Pick your @username")).toBeInTheDocument();

    type("tal f");
    expect(screen.getByText(/No spaces/)).toBeInTheDocument();

    type("@Tal");
    expect(await screen.findByText("@tal is already taken. Try another one.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Continue" })).toBeDisabled();

    type("tal_f");
    expect(await screen.findByText("@tal_f is available.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Continue" }));
    await waitFor(() => expect(fetchMock.mock.calls.some(([url, init]) => url === "/api/me/username" && JSON.parse((init as RequestInit).body as string).username === "tal_f")).toBe(true));
  });

  it("stays away once the player has a username", async () => {
    const fetchMock = setup({ id: "u1", displayName: "Tal", username: "tal", email: null, avatarUrl: null, role: "Player", createdAt: "", providers: [] });
    await waitFor(() => expect(fetchMock).toHaveBeenCalled());
    expect(screen.queryByText("Pick your @username")).toBeNull();
  });
});

describe("usernameProblem", () => {
  it("matches the server's rules", () => {
    expect(usernameProblem("tal_f")).toBeNull();
    expect(usernameProblem("@Tal_F")).toBeNull();
    expect(usernameProblem("tal f")).toMatch(/No spaces/);
    expect(usernameProblem("ta")).toMatch(/3-20/);
    expect(usernameProblem("tal-f")).toMatch(/English letters/);
    expect(usernameProblem("123")).toMatch(/one letter/);
  });
});
