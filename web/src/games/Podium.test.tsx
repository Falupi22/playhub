import { render, screen, within } from "@testing-library/react";
import { MantineProvider } from "@mantine/core";
import { describe, expect, it } from "vitest";
import { Podium } from "./Podium";

describe("Podium", () => {
  it("shows the top three on the podium and every player in the table", () => {
    render(
      <MantineProvider>
        <Podium
          meId="b"
          standings={[
            { userId: "a", name: "Alice", placement: 1, isWinner: true, matched: 9, left: false },
            { userId: "b", name: "Bob", placement: 2, isWinner: true, matched: 8, left: false },
            { userId: "c", name: "Cara", placement: 3, isWinner: false, matched: 6, left: false },
            { userId: "d", name: "Dan", placement: 4, isWinner: false, matched: 2, left: true },
          ]}
        />
      </MantineProvider>,
    );
    const podium = screen.getByRole("list", { name: "Podium" });
    expect(within(podium).getByText("Alice")).toBeInTheDocument();
    expect(within(podium).queryByText("Dan")).not.toBeInTheDocument();
    const table = screen.getByRole("table", { name: "All players" });
    expect(within(table).getAllByRole("row")).toHaveLength(5);
    expect(within(table).getByText("left")).toBeInTheDocument();
  });
});
