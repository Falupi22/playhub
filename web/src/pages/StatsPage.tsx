import { Card, Group, RingProgress, SimpleGrid, Stack, Text, Title } from "@mantine/core";
import { useGames, useMe, useMyStats } from "../api/queries";
import { GAME_LABELS, type GameStats } from "../api/types";
import { GameCard } from "./GamesLogPage";

function Stat({ label, value }: { label: string; value: number | string }) {
  return (
    <div>
      <Text size="xs" c="dimmed" tt="uppercase" fw={700}>
        {label}
      </Text>
      <Text fw={800} size="xl">
        {value}
      </Text>
    </div>
  );
}

function StatsCard({ s }: { s: GameStats }) {
  const rate = Math.round(s.winRate * 100);
  return (
    <Card padding="lg">
      <Group justify="space-between" align="flex-start" wrap="nowrap">
        <Stack gap="sm">
          <Title order={3}>{GAME_LABELS[s.gameType]}</Title>
          <SimpleGrid cols={3} spacing="lg">
            <Stat label="Played" value={s.played} />
            <Stat label="Wins" value={s.wins} />
            {s.gameType === "bingo" ? <Stat label="Podiums" value={s.podiums} /> : <Stat label="Draws" value={s.draws} />}
            <Stat label="Losses" value={s.losses} />
          </SimpleGrid>
          <Text size="xs" c="dimmed">
            {s.lastPlayedAt ? `Last played ${new Date(s.lastPlayedAt).toLocaleDateString()}` : "Not played yet"}
          </Text>
        </Stack>
        <RingProgress
          size={110}
          thickness={10}
          roundCaps
          sections={[{ value: rate, color: "brass" }]}
          label={
            <Text ta="center" fw={800}>
              {rate}%
              <Text component="span" display="block" size="xs" c="dimmed" fw={400}>
                win rate
              </Text>
            </Text>
          }
        />
      </Group>
    </Card>
  );
}

export function StatsPage() {
  const { data: me } = useMe();
  const { data: stats } = useMyStats();
  const { data: recent } = useGames({ mine: true, page: 1 });

  return (
    <Stack>
      <Title order={1}>My stats</Title>
      <SimpleGrid cols={{ base: 1, md: 2 }} spacing="lg">
        {stats?.map((s) => <StatsCard key={s.gameType} s={s} />)}
      </SimpleGrid>
      <Title order={2} mt="md">
        Recent games
      </Title>
      {recent?.items.length === 0 && <Text c="dimmed">Play a game and it will show up here.</Text>}
      {recent?.items.slice(0, 10).map((g) => <GameCard key={g.id} game={g} meId={me?.id} />)}
    </Stack>
  );
}
