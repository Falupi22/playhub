import { Card, Group, SegmentedControl, Stack, Table, Text, Title } from "@mantine/core";
import { useState } from "react";
import { useLeaderboard, useMe } from "../api/queries";
import type { GameType } from "../api/types";

export function LeaderboardPage() {
  const [gameType, setGameType] = useState<GameType>("bingo");
  const [days, setDays] = useState("0");
  const { data, isLoading } = useLeaderboard(gameType, Number(days));
  const { data: me } = useMe();

  return (
    <Stack>
      <Title order={1}>Leaderboard</Title>
      <Group justify="space-between">
        <SegmentedControl
          value={gameType}
          onChange={(v) => setGameType(v as GameType)}
          data={[
            { label: "Bingo", value: "bingo" },
            { label: "Tic Tac Toe", value: "tictactoe" },
            { label: "Backgammon", value: "backgammon" },
            { label: "20 Questions", value: "twentyq" },
            { label: "Story Duel", value: "storyduel" },
          ]}
        />
        <SegmentedControl
          value={days}
          onChange={setDays}
          data={[
            { label: "All time", value: "0" },
            { label: "30 days", value: "30" },
            { label: "7 days", value: "7" },
          ]}
        />
      </Group>
      <Card padding={0}>
        <Table.ScrollContainer minWidth={420}>
          <Table striped highlightOnHover verticalSpacing="sm" horizontalSpacing="md">
            <Table.Thead>
              <Table.Tr>
                <Table.Th w={60}>#</Table.Th>
                <Table.Th>Player</Table.Th>
                <Table.Th ta="right">Wins</Table.Th>
                <Table.Th ta="right">{gameType === "bingo" ? "Podiums" : "Top"}</Table.Th>
                <Table.Th ta="right">Played</Table.Th>
                <Table.Th ta="right">Win rate</Table.Th>
              </Table.Tr>
            </Table.Thead>
            <Table.Tbody>
              {data?.map((e) => (
                <Table.Tr key={e.userId} fw={e.userId === me?.id ? 700 : undefined}>
                  <Table.Td>{e.rank <= 3 ? ["🥇", "🥈", "🥉"][e.rank - 1] : e.rank}</Table.Td>
                  <Table.Td>{e.displayName}</Table.Td>
                  <Table.Td ta="right">{e.wins}</Table.Td>
                  <Table.Td ta="right">{e.podiums}</Table.Td>
                  <Table.Td ta="right">{e.played}</Table.Td>
                  <Table.Td ta="right">{Math.round(e.winRate * 100)}%</Table.Td>
                </Table.Tr>
              ))}
            </Table.Tbody>
          </Table>
        </Table.ScrollContainer>
        {!isLoading && data?.length === 0 && (
          <Text c="dimmed" p="md" ta="center">
            No games yet for this period.
          </Text>
        )}
      </Card>
    </Stack>
  );
}
