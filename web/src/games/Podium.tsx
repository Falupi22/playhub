import { Badge, Stack, Table, Text, Title } from "@mantine/core";
import type { BingoStanding } from "../api/types";

const MEDALS = ["🥇", "🥈", "🥉"];

/** Podium for the top three places, followed by the full list of players. */
export function Podium({ standings, meId }: { standings: BingoStanding[]; meId: string }) {
  const byPlace = (place: number) => standings.filter((s) => s.placement === place && !s.left);
  const order = [2, 1, 3];

  return (
    <Stack gap="lg">
      <Title order={2} ta="center">
        Final results
      </Title>
      <div className="podium" role="list" aria-label="Podium">
        {order.map((place) => {
          const people = byPlace(place);
          return (
            <div key={place} role="listitem">
              <Text ta="center" fw={800} size="sm" mb={4} lineClamp={2}>
                {people.length ? people.map((p) => p.name).join(", ") : "—"}
              </Text>
              <div className="podium-step" data-place={place}>
                <span style={{ fontSize: 28 }} aria-hidden>
                  {MEDALS[place - 1]}
                </span>
                <span>#{place}</span>
              </div>
            </div>
          );
        })}
      </div>

      <Table striped highlightOnHover verticalSpacing="xs" aria-label="All players">
        <Table.Thead>
          <Table.Tr>
            <Table.Th>#</Table.Th>
            <Table.Th>Player</Table.Th>
            <Table.Th ta="right">Matched</Table.Th>
          </Table.Tr>
        </Table.Thead>
        <Table.Tbody>
          {standings.map((s) => (
            <Table.Tr key={s.userId} fw={s.userId === meId ? 700 : undefined}>
              <Table.Td>{s.placement <= 3 && !s.left ? MEDALS[s.placement - 1] : s.placement}</Table.Td>
              <Table.Td>
                {s.name}
                {s.isWinner && (
                  <Badge ml="xs" size="xs" color="yellow">
                    BINGO
                  </Badge>
                )}
                {s.left && (
                  <Badge ml="xs" size="xs" color="gray">
                    left
                  </Badge>
                )}
              </Table.Td>
              <Table.Td ta="right">{s.matched}</Table.Td>
            </Table.Tr>
          ))}
        </Table.Tbody>
      </Table>
    </Stack>
  );
}
