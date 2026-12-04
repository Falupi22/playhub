import { Alert, Badge, Button, Group, Paper, SimpleGrid, Slider, Stack, Text, Title } from "@mantine/core";
import { IconPlayerPlay } from "@tabler/icons-react";
import type { RoomSnapshot, TicTacToeMatch, TicTacToeSettings } from "../api/types";
import { AddBotButton } from "../components/RoomSide";
import { gameClient } from "../realtime/gameClient";
import { runAction } from "../realtime/useGame";

const PRESETS: { label: string; settings: TicTacToeSettings }[] = [
  { label: "Classic 3×3", settings: { boardSize: 3, sequence: 3 } },
  { label: "Ultimate 10×10 · 4", settings: { boardSize: 10, sequence: 4 } },
  { label: "Gomoku 15×15 · 5", settings: { boardSize: 15, sequence: 5 } },
];

export function TicTacToePanel({ room, meId }: { room: RoomSnapshot; meId: string }) {
  const ttt = room.ticTacToe!;
  const isLeader = room.leaderId === meId;

  if (ttt.match && room.status !== "Lobby") {
    return <Board match={ttt.match} meId={meId} isLeader={isLeader} matchOver={room.status === "Finished"} />;
  }

  const update = (s: TicTacToeSettings) => void runAction(() => gameClient.updateTicTacToeSettings(s));
  const s = ttt.settings;

  return (
    <Stack gap="lg">
      <Title order={2}>Game settings</Title>
      <SimpleGrid cols={{ base: 1, xs: 3 }} spacing="xs">
        {PRESETS.map((p) => (
          <Button
            key={p.label}
            variant={p.settings.boardSize === s.boardSize && p.settings.sequence === s.sequence ? "filled" : "default"}
            disabled={!isLeader}
            onClick={() => update(p.settings)}
          >
            {p.label}
          </Button>
        ))}
      </SimpleGrid>
      <Stack gap={6}>
        <Text fw={600}>
          Board: {s.boardSize}×{s.boardSize}
        </Text>
        <Slider
          disabled={!isLeader}
          min={3}
          max={20}
          defaultValue={s.boardSize}
          key={`size-${s.boardSize}`}
          onChangeEnd={(v) => update({ boardSize: v, sequence: Math.min(s.sequence, v, 8) })}
          aria-label="Board size"
        />
      </Stack>
      <Stack gap={6}>
        <Text fw={600}>In a row to win: {s.sequence}</Text>
        <Slider
          disabled={!isLeader}
          min={3}
          max={Math.min(s.boardSize, 8)}
          defaultValue={s.sequence}
          key={`seq-${s.sequence}-${s.boardSize}`}
          onChangeEnd={(v) => update({ ...s, sequence: v })}
          aria-label="Marks in a row to win"
        />
      </Stack>
      {isLeader ? (
        room.members.length < 2 ? (
          <Stack gap="xs" align="center">
            <Text>Waiting for an opponent. Share the room code, or play against the computer:</Text>
            <AddBotButton room={room} />
          </Stack>
        ) : (
          <Button size="lg" variant="filled" leftSection={<IconPlayerPlay />} onClick={() => void runAction(() => gameClient.startGame())}>
            Start match
          </Button>
        )
      ) : (
        <Text c="dimmed" ta="center">
          Waiting for the leader to start the match…
        </Text>
      )}
    </Stack>
  );
}

function Board({ match, meId, isLeader, matchOver }: { match: TicTacToeMatch; meId: string; isLeader: boolean; matchOver: boolean }) {
  const me = match.players.find((p) => p.userId === meId);
  const myTurn = match.status === "Playing" && match.currentTurn === meId && !matchOver;
  const winLine = new Set(match.winningLine);
  const turnName = match.players.find((p) => p.userId === match.currentTurn)?.name;
  const winnerName = match.players.find((p) => p.userId === match.winnerId)?.name;
  const fontSize = `clamp(0.7rem, ${Math.max(2, 22 / match.size)}vw, ${Math.max(1, 6 / Math.sqrt(match.size))}rem)`;

  let status: string;
  if (match.status === "Playing") status = myTurn ? "Your turn" : `${turnName}'s turn`;
  else if (match.status === "Draw") status = "It's a draw";
  else if (match.status === "Forfeit") status = `${winnerName} wins by forfeit`;
  else status = match.winnerId === meId ? "You win! 🎉" : `${winnerName} wins`;

  return (
    <Stack gap="md">
      <SimpleGrid cols={2} spacing="xs">
        {match.players.map((p) => (
          <Paper
            key={p.userId}
            withBorder
            p="sm"
            style={{ borderColor: match.status === "Playing" && match.currentTurn === p.userId ? "var(--mantine-color-brass-5)" : undefined, borderWidth: 2 }}
          >
            <Group justify="space-between" wrap="nowrap">
              <Text fw={700} truncate>
                <span style={{ color: `var(--mantine-color-${p.mark === "X" ? "coral" : "sky"}-6)` }}>{p.mark}</span> {p.name}
              </Text>
              <Text fw={900} size="xl">
                {p.score}
              </Text>
            </Group>
          </Paper>
        ))}
      </SimpleGrid>

      <Group justify="space-between">
        <Text fw={700} size="lg" aria-live="polite">
          {status}
        </Text>
        <Group gap="xs">
          <Badge variant="light">Round {match.round}</Badge>
          <Badge variant="light" color="gray">
            {match.sequence} in a row
          </Badge>
          {match.draws > 0 && (
            <Badge variant="light" color="gray">
              {match.draws} draws
            </Badge>
          )}
        </Group>
      </Group>

      <div className="ttt-board" style={{ gridTemplateColumns: `repeat(${match.size}, 1fr)` }} role="grid" aria-label="Tic Tac Toe board">
        {match.cells.map((cell, i) => {
          const row = Math.floor(i / match.size);
          const col = i % match.size;
          return (
            <button
              key={i}
              type="button"
              className="ttt-cell"
              data-mark={cell || undefined}
              data-win={winLine.has(i)}
              disabled={!myTurn || cell !== ""}
              style={{ fontSize }}
              aria-label={`Row ${row + 1}, column ${col + 1}${cell ? `, ${cell}` : ", empty"}`}
              onClick={() => void runAction(() => gameClient.playMove(row, col))}
            >
              {cell}
            </button>
          );
        })}
      </div>

      {match.status !== "Playing" && !matchOver && me && (
        <Button size="md" onClick={() => void runAction(() => gameClient.nextRound())} maw={560} mx="auto" fullWidth>
          Next round
        </Button>
      )}
      {matchOver && <Alert color="gray">Your opponent left, so the match is over.</Alert>}
      {match.status !== "Playing" && isLeader && (
        <Button variant="subtle" onClick={() => void runAction(() => gameClient.backToLobby())}>
          Change settings
        </Button>
      )}
    </Stack>
  );
}
