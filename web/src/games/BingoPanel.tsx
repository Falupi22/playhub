import {
  Alert,
  Badge,
  Button,
  Chip,
  Group,
  Loader,
  Paper,
  Progress,
  SegmentedControl,
  Select,
  Slider,
  Spoiler,
  Stack,
  Text,
  TextInput,
  Title,
} from "@mantine/core";
import { notifications } from "@mantine/notifications";
import { IconInfoCircle, IconPlayerPlay, IconSparkles } from "@tabler/icons-react";
import { useEffect, useState } from "react";
import { useThemes } from "../api/queries";
import type { BingoSettings, BingoView, RoomSnapshot } from "../api/types";
import { gameClient } from "../realtime/gameClient";
import { runAction } from "../realtime/useGame";
import { AiFeedback } from "../components/AiFeedback";
import { Podium } from "./Podium";

const SOURCE_LABEL = { Library: "Theme library", Ai: "AI generated", Fallback: "Library fallback" } as const;

export function BingoPanel({ room, meId }: { room: RoomSnapshot; meId: string }) {
  const bingo = room.bingo!;
  const isLeader = room.leaderId === meId;

  if (room.status === "Finished" && bingo.results) {
    return (
      <Stack>
        <Podium standings={bingo.results} meId={meId} />
        {isLeader ? (
          <Button size="md" onClick={() => void runAction(() => gameClient.backToLobby())}>
            Play again
          </Button>
        ) : (
          <Text c="dimmed" ta="center">
            Waiting for the leader to start another game…
          </Text>
        )}
      </Stack>
    );
  }

  if (room.status === "Playing" && bingo.game) return <BingoBoard bingo={bingo} />;
  return <BingoLobby room={room} bingo={bingo} isLeader={isLeader} />;
}

function BingoLobby({ room, bingo, isLeader }: { room: RoomSnapshot; bingo: BingoView; isLeader: boolean }) {
  const themes = useThemes();
  const [theme, setTheme] = useState(bingo.settings.theme);
  useEffect(() => setTheme(bingo.settings.theme), [bingo.settings.theme]);

  const update = (patch: Partial<BingoSettings>) => void runAction(() => gameClient.updateBingoSettings({ ...bingo.settings, ...patch }));
  const canStart = isLeader && room.members.length >= 2 && !bingo.preparingWords && !!bingo.resolvedTheme;

  return (
    <Stack gap="lg">
      <Title order={2}>Game settings</Title>

      <Stack gap={6}>
        <Text fw={600}>Theme</Text>
        {isLeader ? (
          <form
            onSubmit={(e) => {
              e.preventDefault();
              if (theme.trim()) update({ theme: theme.trim() });
            }}
          >
            <Group align="flex-end" gap="xs" wrap="nowrap">
              <TextInput
                style={{ flex: 1 }}
                aria-label="Theme"
                placeholder="Anything: 90s cartoons, Tel Aviv, cooking…"
                value={theme}
                maxLength={40}
                onChange={(e) => setTheme(e.currentTarget.value)}
                leftSection={<IconSparkles size={16} />}
              />
              <Button type="submit" variant="light" disabled={!theme.trim() || theme.trim() === bingo.settings.theme}>
                Use theme
              </Button>
            </Group>
          </form>
        ) : (
          <Text>{bingo.settings.theme}</Text>
        )}
        {isLeader && themes.data && (
          <Group gap={6}>
            {themes.data.map((t) => (
              <Chip key={t} size="xs" checked={bingo.settings.theme === t} onChange={() => update({ theme: t })}>
                {t}
              </Chip>
            ))}
          </Group>
        )}
        {bingo.preparingWords ? (
          <Group gap="xs">
            <Loader size="xs" />
            <Text size="sm" c="dimmed">
              Preparing words…
            </Text>
          </Group>
        ) : (
          bingo.resolvedTheme && (
            <Group gap="xs">
              <Badge variant="light" color={bingo.wordSource === "Ai" ? "plum" : "gray"}>
                {bingo.wordSource ? SOURCE_LABEL[bingo.wordSource] : ""}
              </Badge>
              <Text size="sm">
                Words: <b>{bingo.resolvedTheme}</b>
              </Text>
              {bingo.aiInteractionId && (
                <AiFeedback interactionId={bingo.aiInteractionId} label="these words" words={bingo.wordPreview ?? undefined} />
              )}
            </Group>
          )
        )}
        {bingo.wordsNotice && (
          <Alert color="yellow" icon={<IconInfoCircle />} p="xs">
            {bingo.wordsNotice}
          </Alert>
        )}
        {bingo.wordPreview && (
          <Spoiler maxHeight={52} showLabel="Show all words" hideLabel="Hide">
            <Text size="sm" c="dimmed">
              {bingo.wordPreview.join(" · ")}
            </Text>
          </Spoiler>
        )}
      </Stack>

      <Group grow align="flex-start">
        <Stack gap={6}>
          <Text fw={600}>Card size</Text>
          <SegmentedControl
            disabled={!isLeader}
            value={String(bingo.settings.cardSize)}
            onChange={(v) => update({ cardSize: Number(v) })}
            data={[
              { label: "3×3", value: "3" },
              { label: "4×4", value: "4" },
              { label: "5×5", value: "5" },
            ]}
          />
        </Stack>
        <Select
          label="To win"
          disabled={!isLeader}
          value={bingo.settings.winMode}
          allowDeselect={false}
          onChange={(v) => v && update({ winMode: v as BingoSettings["winMode"] })}
          data={[
            { label: "A full line", value: "Line" },
            { label: "Full card", value: "FullCard" },
          ]}
        />
      </Group>

      <Stack gap={6}>
        <Text fw={600}>
          Seconds between words: {bingo.settings.drawIntervalSeconds}
        </Text>
        <Slider
          disabled={!isLeader}
          min={2}
          max={20}
          step={1}
          defaultValue={bingo.settings.drawIntervalSeconds}
          key={bingo.settings.drawIntervalSeconds}
          onChangeEnd={(v) => update({ drawIntervalSeconds: v })}
          label={(v) => `${v}s`}
          aria-label="Seconds between words"
        />
      </Stack>

      {isLeader ? (
        <Button size="lg" variant="filled" leftSection={<IconPlayerPlay />} disabled={!canStart} onClick={() => void runAction(() => gameClient.startGame())}>
          {room.members.length < 2 ? "Waiting for at least 2 players" : "Start game"}
        </Button>
      ) : (
        <Text c="dimmed" ta="center">
          Waiting for the leader to start the game…
        </Text>
      )}
    </Stack>
  );
}

function useCountdown(target: string | null, totalSeconds: number) {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    const id = setInterval(() => setNow(Date.now()), 200);
    return () => clearInterval(id);
  }, []);
  if (!target) return { seconds: 0, percent: 0 };
  const left = Math.max(0, new Date(target).getTime() - now) / 1000;
  return { seconds: Math.ceil(left), percent: Math.min(100, (left / totalSeconds) * 100) };
}

function BingoBoard({ bingo }: { bingo: BingoView }) {
  const game = bingo.game!;
  const size = bingo.settings.cardSize;
  const called = new Set(game.drawn.map((w) => w.toLowerCase()));
  const lastWord = game.drawn.at(-1);
  const { seconds, percent } = useCountdown(game.nextDrawAt, bingo.settings.drawIntervalSeconds);
  const done = game.yourPlacement !== null || game.spectating;
  const [claiming, setClaiming] = useState(false);

  async function claim() {
    setClaiming(true);
    const outcome = await runAction(() => gameClient.claimBingo());
    setClaiming(false);
    if (outcome === "NotABingo") {
      notifications.show({ color: "orange", title: "Not yet!", message: "Your marked cells don't make a Bingo." });
    }
  }

  return (
    <Stack gap="md">
      <Paper withBorder p="md" ta="center">
        <Text size="xs" c="dimmed" tt="uppercase" fw={700}>
          {lastWord ? `Word ${game.drawn.length} of ${game.totalWords}` : "Get ready…"}
        </Text>
        <Title key={lastWord} order={2} fz={{ base: 28, sm: 40 }} className="called-word" aria-live="assertive">
          {lastWord ?? "…"}
        </Title>
        <Progress value={percent} size="sm" mt="sm" aria-label={`Next word in ${seconds} seconds`} />
      </Paper>

      {game.winners.length > 0 && (
        <Group gap="xs" justify="center">
          {game.winners.map((w) => (
            <Badge key={w.userId} color="yellow" size="lg">
              #{w.placement} {w.name}
            </Badge>
          ))}
          <Text size="sm" c="dimmed">
            ({game.winners.length}/{game.targetWinners} podium spots)
          </Text>
        </Group>
      )}

      {game.spectating ? (
        <Alert>You are watching this game.</Alert>
      ) : (
        <div className="bingo-card" style={{ gridTemplateColumns: `repeat(${size}, 1fr)` }} role="grid" aria-label="Your Bingo card">
          {game.card.map((word, i) => {
            const isCalled = called.has(word.toLowerCase());
            const isMarked = game.marked[i] ?? false;
            return (
              <button
                key={i}
                type="button"
                className="bingo-cell"
                data-called={isCalled}
                data-marked={isMarked}
                disabled={done || (!isCalled && !isMarked)}
                aria-pressed={isMarked}
                aria-label={`${word}${isMarked ? ", marked" : isCalled ? ", called" : ""}`}
                onClick={() => void runAction(() => gameClient.markCell(i))}
              >
                {word}
              </button>
            );
          })}
        </div>
      )}

      {game.yourPlacement ? (
        <Alert color="yellow" title={`BINGO! You took place #${game.yourPlacement}`}>
          Stay to see who else makes the podium.
        </Alert>
      ) : (
        !game.spectating && (
          <Button size="xl" variant="filled" loading={claiming} onClick={() => void claim()} fullWidth maw={560} mx="auto">
            BINGO!
          </Button>
        )
      )}

      <Stack gap={4}>
        <Text size="sm" fw={600}>
          Called so far
        </Text>
        <Group gap={6}>
          {[...game.drawn].reverse().map((w, i) => (
            <Badge key={w} variant={i === 0 ? "filled" : "light"} color="gray" tt="none">
              {w}
            </Badge>
          ))}
        </Group>
      </Stack>
    </Stack>
  );
}
