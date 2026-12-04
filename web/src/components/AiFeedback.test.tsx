import { MantineProvider } from "@mantine/core";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { AiFeedback } from "./AiFeedback";

function setup(words?: string[]) {
  const fetchMock = vi.fn().mockResolvedValue(new Response(null, { status: 204 }));
  vi.stubGlobal("fetch", fetchMock);
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MantineProvider env="test">
        <AiFeedback interactionId="abc" label="these words" words={words} />
      </MantineProvider>
    </QueryClientProvider>,
  );
  const body = (call: number) => JSON.parse((fetchMock.mock.calls[call]![1] as RequestInit).body as string);
  return { fetchMock, body };
}

describe("AiFeedback", () => {
  afterEach(() => {
    cleanup();
    vi.unstubAllGlobals();
  });

  it("sends a thumbs up and shows it as pressed", async () => {
    const { fetchMock, body } = setup();
    fireEvent.click(screen.getByRole("button", { name: "Rate these words as good" }));
    await waitFor(() => expect(screen.getByRole("button", { name: "Rate these words as good" })).toHaveAttribute("aria-pressed", "true"));
    expect(fetchMock.mock.calls[0]![0]).toBe("/api/ai/feedback");
    expect(body(0)).toEqual({ interactionId: "abc", positive: true });
  });

  it("lets the player flag the words that don't fit", async () => {
    const { body } = setup(["Ship", "Banana", "Parrot"]);
    fireEvent.click(screen.getByRole("button", { name: "Rate these words as not good" }));
    fireEvent.click(await screen.findByText("Banana"));
    fireEvent.click(await screen.findByRole("button", { name: "Send" }));
    await waitFor(() => expect(body(0)).toEqual({ interactionId: "abc", positive: false, flaggedWords: ["Banana"] }));
  });
});
