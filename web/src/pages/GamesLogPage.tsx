import { Badge, Card, Group, Pagination, SegmentedControl, Stack, Switch, Text, Title } from "@mantine/core";
import { useState } from "react";
import { useSearchParams } from "react-router";
import { useGames, useMe } from "../api/queries";
import { GAME_LABELS, type GameLogEntry, type GameType } from "../api/types";

const RESULT_COLOR = { Win: "green", Loss: "red", Draw: "gray", Finished: "blue", Forfeit: "orange" } as const;

export function GameCard({ game, meId }: { game: GameLogEntry; meId?: string }) {
  const minutes = Math.max(1, Math.round((new Date(game.endedAt).getTime() - new Date(game.startedAt).getTime()) / 60000));
  const settings = JSON.parse(game.settingsJson) as Record<string, unknown>;
  const detail =
    game.gameType === "bingo"
      ? `${String(settings.theme ?? "")} · ${String(settings.cardSize)}×${String(settings.cardSize)} · ${String(settings.wordsCalled ?? "?")} words called`
      : game.gameType === "tictactoe"
        ? `${String(settings.boardSize)}×${String(settings.boardSize)} · ${String(settings.sequence)} in a row · round ${String(settings.round)}`
        : `Game ${String(settings.game)} · ${settings.forfeit ? "forfeit" : settings.declined ? "double declined" : String(settings.result ?? "").toLowerCase()}${Number(settings.cube ?? 1) > 1 ? ` · cube ${String(settings.cube)}` : ""} · ${String(settings.points)} point${settings.points === 1 ? "" : "s"}`;
  const bots = (settings.bots as { name: string; placement: number }[] | undefined) ?? [];

  return (
    <Card padding="md">
      <Stack gap={6}>
        <Group justify="space-between" wrap="nowrap">
          <Group gap="xs">
            <Badge variant="light">{GAME_LABELS[game.gameType]}</Badge>
            <Text fw={600} size="sm" truncate>
              {game.roomName ?? `Room ${game.roomCode}`}
            </Text>
          </Group>
          <Text size="xs" c="dimmed">
            {new Date(game.endedAt).toLocaleString()} · {minutes} min
          </Text>
        </Group>
        <Text size="xs" c="dimmed">
          {detail}
          {game.botCount > 0 && " · with bots (not counted in stats)"}
        </Text>
        <Group gap={6}>
          {game.participants.map((p) => (
            <Badge
              key={p.userId}
              color={RESULT_COLOR[p.result]}
              variant={p.userId === meId ? "filled" : "light"}
              tt="none"
            >
              #{p.placement} {p.displayName}
            </Badge>
          ))}
          {bots.map((b) => (
            <Badge key={`bot-${b.name}`} color="gray" variant="outline" tt="none">
              #{b.placement} {b.name} 🤖
            </Badge>
          ))}
        </Group>
      </Stack>
    </Card>
  );
}

export function GamesLogPage() {
  const [params] = useSearchParams();
  const [mine, setMine] = useState(params.get("mine") === "1");
  const [gameType, setGameType] = useState<"all" | GameType>("all");
  const [page, setPage] = useState(1);
  const { data: me } = useMe();
  const { data } = useGames({ gameType: gameType === "all" ? undefined : gameType, mine, page });

  return (
    <Stack>
      <Title order={1}>Games log</Title>
      <Group justify="space-between">
        <SegmentedControl
          value={gameType}
          onChange={(v) => {
            setGameType(v as "all" | GameType);
            setPage(1);
          }}
          data={[
            { label: "All", value: "all" },
            { label: "Bingo", value: "bingo" },
            { label: "Tic Tac Toe", value: "tictactoe" },
            { label: "Backgammon", value: "backgammon" },
          ]}
        />
        <Switch
          label="Only my games"
          checked={mine}
          onChange={(e) => {
            setMine(e.currentTarget.checked);
            setPage(1);
          }}
        />
      </Group>
      {data?.items.length === 0 && <Text c="dimmed">No games yet.</Text>}
      {data?.items.map((g) => <GameCard key={g.id} game={g} meId={me?.id} />)}
      {data && data.total > data.pageSize && (
        <Pagination total={Math.ceil(data.total / data.pageSize)} value={page} onChange={setPage} mx="auto" />
      )}
    </Stack>
  );
}
