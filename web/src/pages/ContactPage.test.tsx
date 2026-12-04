import { MantineProvider } from "@mantine/core";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { afterEach, describe, expect, it, vi } from "vitest";
import { ContactPage, validateContact } from "./ContactPage";

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });

function setup(contactResponse: () => Response, me: unknown = null) {
  const fetchMock = vi.fn((url: string, _init?: RequestInit) =>
    Promise.resolve(url === "/api/me" ? (me ? json(200, me) : json(401, { title: "Unauthorized" })) : contactResponse()),
  );
  vi.stubGlobal("fetch", fetchMock);
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <MantineProvider env="test">
        <MemoryRouter>
          <ContactPage />
        </MemoryRouter>
      </MantineProvider>
    </QueryClientProvider>,
  );
  const contactCalls = () => fetchMock.mock.calls.filter(([url]) => url === "/api/contact");
  const sentBody = (i: number) => JSON.parse(contactCalls()[i]![1]!.body as string);
  return { contactCalls, sentBody };
}

const fill = (label: RegExp, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } });
const fillValid = () => {
  fill(/^name/i, "Dana");
  fill(/^email/i, "dana@example.com");
  fill(/^subject/i, "New game idea");
  fill(/^message/i, "Could you add Connect Four, please?");
};

describe("ContactPage", () => {
  afterEach(() => {
    cleanup();
    vi.unstubAllGlobals();
  });

  it("sends the message, with an empty honeypot, and confirms it", async () => {
    const { contactCalls, sentBody } = setup(() => new Response(null, { status: 204 }));
    fillValid();
    fireEvent.click(screen.getByRole("button", { name: /send message/i }));

    expect(await screen.findByText("Message sent")).toBeInTheDocument();
    expect(contactCalls()).toHaveLength(1);
    expect(sentBody(0)).toEqual({
      name: "Dana",
      email: "dana@example.com",
      subject: "New game idea",
      message: "Could you add Connect Four, please?",
      website: "",
    });
  });

  it("checks the fields before sending anything", async () => {
    const { contactCalls } = setup(() => new Response(null, { status: 204 }));
    fill(/^email/i, "not-an-email");
    fireEvent.click(screen.getByRole("button", { name: /send message/i }));

    expect(await screen.findByText("Tell me your name.")).toBeInTheDocument();
    expect(screen.getByText("Enter an email address I can reply to.")).toBeInTheDocument();
    expect(screen.getByText("Write at least a sentence.")).toBeInTheDocument();
    expect(contactCalls()).toHaveLength(0);
  });

  it("shows the server's field errors next to the fields", async () => {
    setup(() => json(400, { title: "One or more validation errors occurred.", errors: { subject: ["Add a subject."] } }));
    fillValid();
    fireEvent.click(screen.getByRole("button", { name: /send message/i }));
    expect(await screen.findByText("Add a subject.")).toBeInTheDocument();
  });

  it("explains the hourly limit", async () => {
    setup(() => json(429, { title: "Too Many Requests", detail: "You've sent a few messages already. Try again in an hour." }));
    fillValid();
    fireEvent.click(screen.getByRole("button", { name: /send message/i }));
    expect(await screen.findByText(/try again in an hour/i)).toBeInTheDocument();
  });

  it("fills in the name and email of a signed-in player", async () => {
    setup(() => new Response(null, { status: 204 }), { id: "u1", displayName: "Dana", email: "dana@example.com" });
    await waitFor(() => expect(screen.getByLabelText(/^name/i)).toHaveValue("Dana"));
    expect(screen.getByLabelText(/^email/i)).toHaveValue("dana@example.com");
  });
});

describe("validateContact", () => {
  it("matches the server's rules", () => {
    expect(validateContact({ name: "Dana", email: "dana@example.com", subject: "Hi", message: "Long enough message." })).toEqual({});
    const errors = validateContact({ name: "D", email: "a@b", subject: "", message: "x".repeat(4001) });
    expect(Object.keys(errors).sort()).toEqual(["email", "message", "name", "subject"]);
  });
});
