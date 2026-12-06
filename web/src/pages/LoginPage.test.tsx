import { MantineProvider } from "@mantine/core";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { afterEach, describe, expect, it, vi } from "vitest";
import { LoginPage } from "./LoginPage";

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });

function setup(login: (body: { username: string; password: string }) => Response) {
  const fetchMock = vi.fn((url: string, init?: RequestInit) => {
    if (url === "/api/me") return Promise.resolve(new Response(null, { status: 401 }));
    if (url === "/api/auth/providers") return Promise.resolve(json(200, { providers: [{ id: "google", name: "Google" }], devLogin: false, password: true }));
    if (url === "/api/auth/username-available/tal") return Promise.resolve(json(200, { username: "tal", available: false, reason: "@tal is already taken. Try another one." }));
    if (url.startsWith("/api/auth/username-available/")) return Promise.resolve(json(200, { username: "x", available: true, reason: null }));
    if (url === "/api/auth/password-login" || url === "/api/auth/register") return Promise.resolve(login(JSON.parse(init!.body as string)));
    return Promise.resolve(new Response(null, { status: 204 }));
  });
  vi.stubGlobal("fetch", fetchMock);
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <MantineProvider env="test">
        <MemoryRouter>
          <LoginPage />
        </MemoryRouter>
      </MantineProvider>
    </QueryClientProvider>,
  );
  return fetchMock;
}

describe("LoginPage username and password", () => {
  afterEach(() => {
    cleanup();
    vi.unstubAllGlobals();
  });

  it("signs in with a username and password and shows a wrong password", async () => {
    const fetchMock = setup(() => json(401, { title: "Unauthorized", status: 401, detail: "Wrong username or password." }));
    expect(await screen.findByRole("link", { name: /Continue with Google/ })).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText(/^Username/), { target: { value: "@Tal" } });
    fireEvent.change(screen.getByLabelText(/^Password/), { target: { value: "not my password" } });
    fireEvent.click(screen.getByRole("button", { name: "Sign in" }));
    expect(await screen.findByText("Wrong username or password.")).toBeInTheDocument();
    const call = fetchMock.mock.calls.find(([url]) => url === "/api/auth/password-login")!;
    expect(JSON.parse((call[1] as RequestInit).body as string)).toEqual({ username: "tal", password: "not my password" });
  });

  it("creating an account says right away when a username has spaces or is taken", async () => {
    const fetchMock = setup(() => json(201, { id: "u1", username: "tal_f" }));
    fireEvent.click(await screen.findByText("Create account"));
    fireEvent.change(screen.getByLabelText(/^Username/), { target: { value: "tal f" } });
    expect(screen.getByText(/No spaces/)).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText(/^Username/), { target: { value: "tal" } });
    expect(await screen.findByText("@tal is already taken. Try another one.")).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText(/^Username/), { target: { value: "tal_f" } });
    fireEvent.change(screen.getByLabelText(/^Password/), { target: { value: "long enough pw" } });
    fireEvent.click(screen.getByRole("button", { name: "Create account" }));
    await waitFor(() => expect(fetchMock.mock.calls.some(([url]) => url === "/api/auth/register")).toBe(true));
  });
});
