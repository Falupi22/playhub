import { Alert, Badge, Button, Group, Paper, ScrollArea, SegmentedControl, Stack, Text, TextInput, Textarea, Title } from "@mantine/core";
import { IconCrown, IconFlag, IconPlayerPlay, IconRefresh, IconSend, IconSparkles } from "@tabler/icons-react";
import { useEffect, useRef, useState } from "react";
import type { HostAnswer, RoomSnapshot, StoryGame, TwentyQGame } from "../api/types";
import { AiFeedback } from "../components/AiFeedback";
import { gameClient } from "../realtime/gameClient";
import { runAction } from "../realtime/useGame";
import { GAME_META, gameVars } from "./meta";

function ThinkingDots({ label }: { label: string }) {
  return (
    <Group gap={8} c="dimmed" aria-live="polite">
      <span className="thinking-dots" aria-hidden="true">
        <span />
        <span />
        <span />
      </span>
      <Text size="sm">{label}</Text>
    </Group>
  );
}

function StartBlock({ room, meId, what, children }: { room: RoomSnapshot; meId: string; what: string; children?: React.ReactNode }) {
  const isLeader = room.leaderId === meId;
  return (
    <Stack gap="md">
      {children}
      {isLeader ? (
        <Button size="lg" leftSection={<IconPlayerPlay />} onClick={() => void runAction(() => gameClient.startGame())}>
          Start {what}
        </Button>
      ) : (
        <Text c="dimmed" ta="center">
          Waiting for the leader to start…
        </Text>
      )}
      <Text size="xs" c="dimmed" ta="center">
        Playable alone or with up to 8 people. The AI is the host, so there are no bots here.
      </Text>
    </Stack>
  );
}

function BackToLobby({ room, meId }: { room: RoomSnapshot; meId: string }) {
  if (room.leaderId !== meId || room.status !== "Finished") return null;
  return (
    <Button leftSection={<IconRefresh size={18} />} onClick={() => void runAction(() => gameClient.backToLobby())}>
      Play again
    </Button>
  );
}

// ======================================================================= 20 Questions

const ANSWER_STYLE: Record<HostAnswer, { color: string; label: string }> = {
  Yes: { color: "mint", label: "YES" },
  No: { color: "coral", label: "NO" },
  Sometimes: { color: "brass", label: "SOMETIMES" },
  Unknown: { color: "gray", label: "CAN'T SAY" },
};

export function TwentyQPanel({ room, meId }: { room: RoomSnapshot; meId: string }) {
  const game = room.twentyQ?.game;
  const meta = GAME_META.twentyq;

  if (!game || room.status === "Lobby") {
    return (
      <div style={gameVars(meta.color)}>
        <StartBlock room={room} meId={meId} what="20 Questions">
          <Title order={2}>How it works</Title>
          <Text c="dimmed">
            The AI secretly picks something and tells you its category. Take turns asking yes/no questions (all players share 20).
            Think you know? Make a guess. A wrong guess costs a question.
          </Text>
        </StartBlock>
      </div>
    );
  }
  return <TwentyQBoard game={game} room={room} meId={meId} />;
}

/** A first question that fits the category, so the hint never asks "Is it alive?" about a pizza. */
const STARTER_QUESTION: Record<string, string> = {
  animal: "Does it live in water?",
  food: "Is it sweet?",
  job: "Do they work outdoors?",
  object: "Can you hold it in one hand?",
  "place or nature": "Is it man-made?",
};
const starterFor = (category: string) => STARTER_QUESTION[category] ?? "Is it bigger than a shoebox?";

function TwentyQBoard({ game, room, meId }: { game: TwentyQGame; room: RoomSnapshot; meId: string }) {
  const [text, setText] = useState("");
  const [mode, setMode] = useState<"ask" | "guess">("ask");
  const viewport = useRef<HTMLDivElement>(null);
  const used = game.questions - game.questionsLeft;
  const winner = game.log.find((e) => e.correct);

  useEffect(() => {
    viewport.current?.scrollTo({ top: viewport.current.scrollHeight, behavior: "smooth" });
  }, [game.log.length, game.thinking]);

  async function send() {
    const value = text.trim();
    if (!value) return;
    const ok = await runAction(async () => {
      await (mode === "ask" ? gameClient.twentyQAsk(value) : gameClient.twentyQGuess(value));
      return true;
    });
    if (ok) setText("");
  }

  return (
    <Stack gap="md" style={gameVars("sky")}>
      <Paper p="md" withBorder>
        <Group justify="space-between" wrap="nowrap" mb={8}>
          <div>
            <Text size="xs" c="dimmed" tt="uppercase" fw={700}>
              Category
            </Text>
            <Text className="brand-word" fz={24} lh={1.1}>
              {game.category}
            </Text>
          </div>
          <Stack gap={0} align="end">
            <Text className="brand-word" fz={28} lh={1} c="sky.6">
              {game.questionsLeft}
            </Text>
            <Text size="xs" c="dimmed">
              questions left
            </Text>
          </Stack>
        </Group>
        <div className="slot-q" aria-hidden="true">
          {Array.from({ length: game.questions }, (_, i) => (
            <span key={i} data-used={i < used || undefined} />
          ))}
        </div>
      </Paper>

      {game.isOver && (
        <Alert color={winner ? "mint" : "coral"} icon={<IconCrown />} title={winner ? `${winner.playerName} got it!` : "The AI wins this one"}>
          <Group justify="space-between" align="center">
            <Text>
              It was <b>{game.secret}</b>.
            </Text>
            <BackToLobby room={room} meId={meId} />
          </Group>
        </Alert>
      )}

      <ScrollArea.Autosize mah={420} viewportRef={viewport}>
        <Stack gap={8} pr="xs">
          {game.log.length === 0 && (
            <Text c="dimmed" ta="center" py="lg">
              Ask the first question. Try “{starterFor(game.category)}”
            </Text>
          )}
          {game.log.map((e) => {
            const mine = e.playerId === meId;
            const answer = e.answer ? ANSWER_STYLE[e.answer] : null;
            return (
              <Group key={e.id} justify="space-between" wrap="nowrap" align="center" gap="sm">
                <Stack gap={2} style={{ minWidth: 0 }}>
                  <Text size="xs" c="dimmed" fw={600}>
                    {mine ? "You" : e.playerName} {e.kind === "Guess" ? "guessed" : "asked"}
                  </Text>
                  <Text style={{ overflowWrap: "anywhere" }}>{e.text}</Text>
                </Stack>
                <Group gap={4} wrap="nowrap">
                  {e.kind === "Guess" ? (
                    <Badge className="answer-chip" color={e.correct ? "mint" : "coral"} size="lg">
                      {e.correct ? "RIGHT!" : "WRONG"}
                    </Badge>
                  ) : answer ? (
                    <Badge className="answer-chip" color={answer.color} size="lg">
                      {answer.label}
                    </Badge>
                  ) : (
                    <ThinkingDots label="" />
                  )}
                  {e.aiInteractionId && <AiFeedback interactionId={e.aiInteractionId} label="this answer" />}
                </Group>
              </Group>
            );
          })}
          {game.thinking && <ThinkingDots label="The AI is thinking…" />}
        </Stack>
      </ScrollArea.Autosize>

      {!game.isOver && (
        <form
          onSubmit={(e) => {
            e.preventDefault();
            void send();
          }}
        >
          <Stack gap="xs">
            <SegmentedControl
              value={mode}
              onChange={(v) => setMode(v as "ask" | "guess")}
              data={[
                { value: "ask", label: "Ask a question" },
                { value: "guess", label: "Make a guess" },
              ]}
              color="sky"
              fullWidth
            />
            <Group gap="xs" wrap="nowrap">
              <TextInput
                style={{ flex: 1 }}
                value={text}
                onChange={(e) => setText(e.currentTarget.value)}
                placeholder={mode === "ask" ? starterFor(game.category) : "Your guess, in a word or two"}
                maxLength={mode === "ask" ? 140 : 60}
                aria-label={mode === "ask" ? "Your question" : "Your guess"}
              />
              <Button type="submit" color="sky" rightSection={<IconSend size={16} />} disabled={!text.trim() || (game.thinking && mode === "ask")}>
                {mode === "ask" ? "Ask" : "Guess"}
              </Button>
            </Group>
            <Group justify="space-between" gap="xs">
              <Text size="xs" c="dimmed">
                {mode === "guess" ? "A wrong guess costs one question." : game.thinking ? "You can type your next question while the AI answers." : ""}
              </Text>
              {room.leaderId === meId && (
                <Button
                  variant="subtle"
                  color="gray"
                  size="compact-xs"
                  leftSection={<IconFlag size={14} />}
                  onClick={() => {
                    if (window.confirm("Give up and see the answer? This round counts as not solved.")) void runAction(() => gameClient.twentyQGiveUp());
                  }}
                >
                  Give up
                </Button>
              )}
            </Group>
          </Stack>
        </form>
      )}
    </Stack>
  );
}

// ======================================================================= Story Duel

export function StoryDuelPanel({ room, meId }: { room: RoomSnapshot; meId: string }) {
  const story = room.story!;
  const game = story.game;
  const isLeader = room.leaderId === meId;

  if (!game || room.status === "Lobby") {
    const s = story.settings;
    const update = (next: Partial<typeof s>) => void runAction(() => gameClient.updateStorySettings({ ...s, ...next }));
    return (
      <div style={gameVars("plum")}>
        <StartBlock room={room} meId={meId} what="Story Duel">
          <Title order={2}>How it works</Title>
          <Text c="dimmed">
            Every round, everyone (the AI too) secretly writes the next sentence of a shared story. The AI judge reads them without names and
            picks the best. The winning line joins the story and scores a point.
          </Text>
          <Stack gap={4}>
            <Text fw={600} size="sm">
              Rounds
            </Text>
            <SegmentedControl
              disabled={!isLeader}
              value={String(s.rounds)}
              onChange={(v) => update({ rounds: Number(v) })}
              data={["3", "5", "7"]}
              color="plum"
            />
          </Stack>
          <Stack gap={4}>
            <Text fw={600} size="sm">
              Seconds to write
            </Text>
            <SegmentedControl
              disabled={!isLeader}
              value={String(s.writeSeconds)}
              onChange={(v) => update({ writeSeconds: Number(v) })}
              data={["30", "45", "60", "90"]}
              color="plum"
            />
          </Stack>
        </StartBlock>
      </div>
    );
  }
  return <StoryBoard game={game} room={room} meId={meId} />;
}

function useCountdown(ms: number | null, key: string) {
  const [left, setLeft] = useState(ms);
  useEffect(() => {
    if (ms === null) {
      setLeft(null);
      return;
    }
    const end = Date.now() + ms;
    setLeft(ms);
    const t = setInterval(() => setLeft(Math.max(0, end - Date.now())), 250);
    return () => clearInterval(t);
    // Restart only when a new round starts, not on every snapshot.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key]);
  return left;
}

function StoryBoard({ game, room, meId }: { game: StoryGame; room: RoomSnapshot; meId: string }) {
  const [draft, setDraft] = useState("");
  const left = useCountdown(game.timeLeftMs, `${game.round}-${game.phase}`);
  const seconds = left === null ? null : Math.ceil(left / 1000);
  const me = game.players.find((p) => p.userId === meId);
  const winnerLine = game.lastRound?.entries.find((e) => e.winner);
  const pageRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    pageRef.current?.scrollTo({ top: pageRef.current.scrollHeight, behavior: "smooth" });
  }, [game.story.length]);

  useEffect(() => {
    if (game.phase === "Writing" && !game.yourEntry) setDraft("");
  }, [game.round, game.phase, game.yourEntry]);

  async function submit() {
    const text = draft.trim();
    if (!text) return;
    await runAction(() => gameClient.storySubmit(text));
  }

  const scoreboard = [
    ...game.players.filter((p) => !p.left).map((p) => ({ key: p.userId, name: p.userId === meId ? "You" : p.name, score: p.score, ai: false, submitted: p.submitted })),
    { key: "ai", name: "PlayHub AI", score: game.aiScore, ai: true, submitted: true },
  ].sort((a, b) => b.score - a.score);

  return (
    <Stack gap="md" style={gameVars("plum")}>
      <Group justify="space-between">
        <Badge color="plum" size="lg" variant="light">
          Round {Math.min(game.round, game.rounds)} of {game.rounds}
        </Badge>
        {game.phase === "Writing" && seconds !== null && (
          <Badge color={seconds <= 10 ? "coral" : "gray"} size="lg" variant={seconds <= 10 ? "filled" : "light"}>
            {seconds}s
          </Badge>
        )}
      </Group>

      <div ref={pageRef} className="story-page" style={{ maxHeight: 340, overflowY: "auto" }}>
        {game.story.map((line, i) => (
          <span key={i} title={line.byAi ? "Written by the AI" : `By ${line.author}`}>
            {i === game.story.length - 1 && i > 0 ? <mark>{line.text}</mark> : line.text}{" "}
          </span>
        ))}
      </div>

      <Group gap="xs">
        {scoreboard.map((p) => (
          <Badge
            key={p.key}
            size="lg"
            variant={p.key === meId ? "filled" : "light"}
            color={p.ai ? "plum" : "gray"}
            leftSection={p.ai ? <IconSparkles size={12} /> : null}
          >
            {p.name} · {p.score}
            {game.phase === "Writing" && !p.ai && (p.submitted ? " ✓" : " …")}
          </Badge>
        ))}
      </Group>

      {game.phase === "Writing" && me && (
        <Paper p="md" withBorder>
          {game.yourEntry ? (
            <Stack gap={4}>
              <Text size="sm" fw={700}>
                Your line is in:
              </Text>
              <Text fs="italic">“{game.yourEntry}”</Text>
              <Text size="xs" c="dimmed">
                Waiting for the others and the AI…
              </Text>
            </Stack>
          ) : (
            <form
              onSubmit={(e) => {
                e.preventDefault();
                void submit();
              }}
            >
              <Stack gap="xs">
                <Textarea
                  value={draft}
                  onChange={(e) => setDraft(e.currentTarget.value)}
                  placeholder="Write the next sentence…"
                  maxLength={200}
                  autosize
                  minRows={2}
                  aria-label="Your next sentence"
                  onKeyDown={(e) => {
                    if (e.key === "Enter" && !e.shiftKey) {
                      e.preventDefault();
                      void submit();
                    }
                  }}
                />
                <Group justify="space-between">
                  <Text size="xs" c="dimmed">
                    {draft.length}/200 · one sentence works best
                  </Text>
                  <Button type="submit" color="plum" disabled={!draft.trim()} rightSection={<IconSend size={16} />}>
                    Submit line
                  </Button>
                </Group>
              </Stack>
            </form>
          )}
        </Paper>
      )}

      {game.phase === "Judging" && <ThinkingDots label="The AI judge is reading every line…" />}

      {/* Stays visible while the next round is written: the results phase alone is only a few seconds. */}
      {game.lastRound && game.phase !== "Judging" && (
        <Paper p="md" withBorder>
          <Group justify="space-between" mb="xs">
            <Text fw={800}>
              {game.phase === "Writing" ? "Last round" : `Round ${game.lastRound.round}`}:{" "}
              {winnerLine ? `${winnerLine.byAi ? "the AI" : winnerLine.author} wins` : "results"}
            </Text>
            {game.lastRound.aiInteractionId && <AiFeedback interactionId={game.lastRound.aiInteractionId} label="the judge's pick" />}
          </Group>
          <Stack gap={6}>
            {game.lastRound.entries.map((e, i) => (
              <Group key={i} gap="xs" wrap="nowrap" align="start">
                {e.winner ? <IconCrown size={18} color="var(--mantine-color-brass-6)" style={{ flexShrink: 0, marginTop: 3 }} /> : <span style={{ width: 18, flexShrink: 0 }} />}
                <Text size="sm" fw={e.winner ? 700 : 400} style={{ overflowWrap: "anywhere" }}>
                  <Text span c="dimmed" size="xs" fw={700}>
                    {e.byAi ? "AI" : e.author}:{" "}
                  </Text>
                  {e.text}
                </Text>
              </Group>
            ))}
          </Stack>
          <Text size="sm" c="dimmed" mt="xs" fs="italic">
            {game.lastRound.judgedByAi
              ? `Judge (sees the lines without names): ${game.lastRound.reason}`
              : "The judge was unavailable, so a winner was drawn at random."}
          </Text>
        </Paper>
      )}

      {game.phase === "Over" && game.standings && (
        <Alert color="plum" icon={<IconCrown />} title={`${game.standings[0]?.userId === meId ? "You win" : `${game.standings[0]?.name} wins`} the story!`}>
          <Group justify="space-between">
            <Text size="sm">
              {game.standings.map((s) => `${s.placement}. ${s.userId === meId ? "You" : s.name} (${s.score})`).join(" · ")}
            </Text>
            <BackToLobby room={room} meId={meId} />
          </Group>
        </Alert>
      )}
    </Stack>
  );
}
