import { Alert, Badge, Button, Group, Paper, SimpleGrid, Stack, Text, Title, Tooltip } from "@mantine/core";
import { IconArrowBackUp, IconBulb, IconCheck, IconClock, IconDice5, IconPlayerPlay, IconPlayerTrackNext, IconSparkles, IconX } from "@tabler/icons-react";
import { useEffect, useMemo, useState } from "react";
import { BG_BAR, BG_OFF, type BackgammonMatch, type BgColor, type BgHint, type BgMove, type RoomSnapshot } from "../api/types";
import { AddBotButton } from "../components/RoomSide";
import { gameClient } from "../realtime/gameClient";
import { AiFeedback } from "../components/AiFeedback";
import { runAction } from "../realtime/useGame";

export function BackgammonPanel({ room, meId }: { room: RoomSnapshot; meId: string }) {
  const match = room.backgammon?.match;
  const isLeader = room.leaderId === meId;

  if (match && room.status !== "Lobby") {
    return <Game match={match} meId={meId} isLeader={isLeader} matchOver={room.status === "Finished"} />;
  }

  return (
    <Stack gap="lg">
      <Title order={2}>Backgammon</Title>
      <Text c="dimmed">
        Classic rules: 15 checkers each, hits and the bar, bearing off, gammons (2 points) and backgammons (3 points), and the doubling
        cube. Every game you win adds to the match score. Each move has a time limit; if it runs out, the computer plays for you. Stuck?
        Ask the AI coach for a hint on your turn.
      </Text>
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

/** Point numbers as the viewer counts them (1 = their own bear-off end) → absolute board index. */
function toIndex(point: number, viewer: BgColor) {
  return viewer === "White" ? point - 1 : 24 - point;
}

/** Counts down from the time left in the latest snapshot; restarts whenever a new decision starts. */
function useCountdown(timeLeftMs: number | null, key: string) {
  const [left, setLeft] = useState<number | null>(timeLeftMs);
  useEffect(() => {
    if (timeLeftMs === null) {
      setLeft(null);
      return;
    }
    const endAt = Date.now() + timeLeftMs;
    const tick = () => setLeft(Math.max(0, endAt - Date.now()));
    tick();
    const id = window.setInterval(tick, 250);
    return () => window.clearInterval(id);
  }, [key]); // eslint-disable-line react-hooks/exhaustive-deps
  return left;
}

const TOP = [13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24];
const BOTTOM = [12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1];

function Game({ match, meId, isLeader, matchOver }: { match: BackgammonMatch; meId: string; isLeader: boolean; matchOver: boolean }) {
  const me = match.players.find((p) => p.userId === meId);
  const opp = match.players.find((p) => p.userId !== meId)!;
  const viewer: BgColor = me?.color ?? "White";
  const myTurn = match.currentTurn === meId && match.phase !== "GameOver" && !matchOver;
  const myDecision = match.toAct === meId && match.phase !== "GameOver" && !matchOver;
  const msLeft = useCountdown(match.timeLeftMs, `${match.gameNumber}|${match.phase}|${match.toAct}|${match.dice.join(",")}|${match.cubeValue}`);
  const legal = match.legalMoves;

  const [selected, setSelected] = useState<number | null>(null);
  const [hint, setHint] = useState<BgHint | null>(null);
  const [asking, setAsking] = useState(false);
  const positionKey = `${match.points.join(",")}|${match.remaining.join(",")}|${match.currentTurn}`;

  // New position: drop the selection and any old hint. A checker on the bar is the only one that may move.
  useEffect(() => {
    setHint(null);
    setSelected(legal.length > 0 && legal.every((m) => m.from === BG_BAR) ? BG_BAR : null);
  }, [positionKey]); // eslint-disable-line react-hooks/exhaustive-deps

  const sources = useMemo(() => new Set(legal.map((m) => m.from)), [legal]);
  const targets = useMemo(() => {
    const map = new Map<number, BgMove[]>();
    for (const m of legal.filter((m) => m.from === selected)) map.set(m.to, [...(map.get(m.to) ?? []), m]);
    return map;
  }, [legal, selected]);

  function moveTo(to: number) {
    const options = targets.get(to);
    if (!options) return false;
    const step = [...options].sort((a, b) => a.die - b.die)[0]!;
    setSelected(null);
    void runAction(() => gameClient.bgMove(step.from, step.die));
    return true;
  }

  function clickPoint(index: number) {
    if (!myTurn) return;
    if (selected !== null && moveTo(index)) return;
    if (sources.has(index)) setSelected(index === selected ? null : index);
    else setSelected(null);
  }

  async function askCoach() {
    setAsking(true);
    const result = await runAction(() => gameClient.bgHint());
    setAsking(false);
    if (result) setHint(result);
  }

  const hintFrom = hint?.moves[0]?.from;
  const winner = match.players.find((p) => p.userId === match.winnerId);
  const kind = match.forfeited
    ? " by forfeit"
    : match.declined
      ? ": the double was declined"
      : match.result === "Gammon"
        ? " with a gammon"
        : match.result === "Backgammon"
          ? " with a backgammon"
          : "";
  const points = match.gamePoints;

  let status: string;
  if (match.phase === "GameOver") status = winner?.userId === meId ? `You win${kind}! +${points}` : `${winner?.name} wins${kind} (+${points})`;
  else if (match.phase === "Doubled")
    status = myDecision ? `${opp.name} doubles: play for ${match.cubeValue * 2} or give up ${match.cubeValue}?` : `Waiting for ${opp.name} to answer your double…`;
  else if (myTurn && match.phase === "Rolling") status = "Your turn: roll the dice";
  else if (myTurn)
    status =
      legal.length > 0
        ? selected === null
          ? "Pick a checker to move"
          : "Pick where it goes"
        : match.remaining.length === 0 || match.canUndo
          ? "Done: end your turn" // all dice used, or no further move after the ones made
          : "No legal moves with this roll: end your turn";
  else status = `${opp.name} is ${match.phase === "Rolling" ? "about to roll" : "moving"}…`;

  const renderPoint = (point: number, top: boolean) => {
    const index = toIndex(point, viewer);
    const value = match.points[index] ?? 0;
    const count = Math.abs(value);
    const color: BgColor = value > 0 ? "White" : "Black";
    const isTarget = targets.has(index);
    return (
      <button
        key={point}
        type="button"
        className="bg-point"
        data-top={top}
        data-dark={point % 2 === 0}
        data-source={myTurn && sources.has(index)}
        data-selected={selected === index}
        data-target={isTarget}
        data-hint={hintFrom === index}
        disabled={!myTurn || (!sources.has(index) && !isTarget)}
        onClick={() => clickPoint(index)}
        aria-label={`Point ${point}: ${count === 0 ? "empty" : `${count} ${color.toLowerCase()}`}${isTarget ? ", move here" : ""}`}
      >
        <span className="bg-triangle" />
        <span className="bg-stack">
          <Checkers count={count} color={color} />
          {isTarget && <span className="bg-ghost" data-color={viewer} aria-hidden />}
        </span>
        <span className="bg-label">{point}</span>
      </button>
    );
  };

  const myOffTarget = targets.has(BG_OFF);

  return (
    <Stack gap="md">
      <SimpleGrid cols={2} spacing="xs">
        {[me ?? match.players[0]!, opp].map((p) => (
          <Paper
            key={p.userId}
            withBorder
            p="sm"
            style={{ borderColor: match.phase !== "GameOver" && match.currentTurn === p.userId ? "var(--mantine-color-brass-5)" : undefined, borderWidth: 2 }}
          >
            <Group justify="space-between" wrap="nowrap">
              <Group gap={8} wrap="nowrap" style={{ minWidth: 0 }}>
                <span className="bg-chip" data-color={p.color} aria-label={p.color} />
                <Text fw={700} truncate>
                  {p.name}
                  {p.userId === meId && " (you)"}
                </Text>
              </Group>
              <Text fw={900} size="xl" aria-label="Match score">
                {p.score}
              </Text>
            </Group>
            <Text size="xs" c="dimmed">
              {p.pips} pips · {p.off}/15 off
              {p.bar > 0 ? ` · ${p.bar} on the bar` : ""}
            </Text>
          </Paper>
        ))}
      </SimpleGrid>

      <Group justify="space-between" wrap="wrap" gap="xs">
        <Text fw={700} size="lg" aria-live="polite">
          {status}
        </Text>
        <Group gap={6}>
          {msLeft !== null && match.phase !== "GameOver" && (
            <Badge
              variant={myDecision ? "filled" : "light"}
              color={myDecision && msLeft < 10_000 ? "red" : "gray"}
              leftSection={<IconClock size={12} />}
              aria-label={`${myDecision ? "Your" : `${opp.name}'s`} time left: ${Math.ceil(msLeft / 1000)} seconds`}
            >
              {Math.floor(Math.ceil(msLeft / 1000) / 60)}:{String(Math.ceil(msLeft / 1000) % 60).padStart(2, "0")}
            </Badge>
          )}
          <Badge variant="light">Game {match.gameNumber}</Badge>
        </Group>
      </Group>

      <div className="bg-board" role="group" aria-label="Backgammon board">
        <div className="bg-row">
          {TOP.slice(0, 6).map((p) => renderPoint(p, true))}
          <div className="bg-bar" data-top>
            <Checkers count={viewer === "White" ? match.players.find((p) => p.color === "Black")!.bar : match.players.find((p) => p.color === "White")!.bar} color={viewer === "White" ? "Black" : "White"} />
          </div>
          {TOP.slice(6).map((p) => renderPoint(p, true))}
          <div className="bg-off" data-top aria-label={`${opp.name} has borne off ${opp.off}`}>
            <OffTray count={opp.off} color={opp.color} />
          </div>
        </div>

        <div className="bg-middle">
          <div className="bg-middle-row">
            <div
              className="bg-cube"
              data-owner={match.cubeOwner === null ? "middle" : match.cubeOwner === meId ? "me" : "them"}
              aria-label={`Doubling cube: ${match.cubeValue === 1 ? "not doubled yet" : `game worth ${match.cubeValue}`}, ${match.cubeOwner === null ? "either player can double" : match.cubeOwner === meId ? "you own it" : `${opp.name} owns it`}`}
              title={match.cubeOwner === null ? "Either player can double" : match.cubeOwner === meId ? "You own the cube" : `${opp.name} owns the cube`}
            >
              {match.cubeValue === 1 ? 64 : match.cubeValue}
            </div>
            <Dice dice={match.dice} remaining={match.remaining} />
          </div>
          {match.lastTurnBy && match.lastTurnBy !== meId && match.lastTurnNotation && (
            <Text size="xs" c="gray.4" ta="center">
              {opp.name} played {match.lastTurnNotation}
            </Text>
          )}
        </div>

        <div className="bg-row">
          {BOTTOM.slice(0, 6).map((p) => renderPoint(p, false))}
          <button
            type="button"
            className="bg-bar"
            data-source={myTurn && sources.has(BG_BAR)}
            data-selected={selected === BG_BAR}
            disabled={!myTurn || !sources.has(BG_BAR)}
            onClick={() => setSelected(BG_BAR)}
            aria-label={`Your bar: ${me?.bar ?? 0} checkers`}
          >
            <Checkers count={me?.bar ?? 0} color={viewer} />
          </button>
          {BOTTOM.slice(6).map((p) => renderPoint(p, false))}
          <button
            type="button"
            className="bg-off"
            data-target={myOffTarget}
            disabled={!myOffTarget}
            onClick={() => moveTo(BG_OFF)}
            aria-label={`Borne off: ${me?.off ?? 0}${myOffTarget ? ", bear off here" : ""}`}
          >
            <OffTray count={me?.off ?? 0} color={viewer} />
          </button>
        </div>
      </div>

      {hint && (
        <Alert
          color="plum"
          icon={hint.fromAi ? <IconSparkles size={18} /> : <IconBulb size={18} />}
          title={
            <Group gap={6}>
              <span>Coach: {hint.notation}</span>
              {hint.fromAi && (
                <Badge size="xs" variant="light">
                  AI
                </Badge>
              )}
            </Group>
          }
          withCloseButton
          onClose={() => setHint(null)}
        >
          <Group justify="space-between" align="flex-end" wrap="nowrap" gap="xs">
            <span>{hint.text}</span>
            {hint.fromAi && hint.aiInteractionId && <AiFeedback interactionId={hint.aiInteractionId} label="this hint" />}
          </Group>
        </Alert>
      )}

      <Group justify="center" gap="xs">
        {myTurn && match.phase === "Rolling" && (
          <>
            <Button size="md" variant="filled" leftSection={<IconDice5 size={20} />} onClick={() => void runAction(() => gameClient.bgRoll())}>
              Roll the dice
            </Button>
            {match.canDouble && (
              <Button size="md" variant="default" onClick={() => void runAction(() => gameClient.bgDouble())}>
                Double to {match.cubeValue * 2}
              </Button>
            )}
          </>
        )}
        {myDecision && match.phase === "Doubled" && (
          <>
            <Button size="md" color="green" leftSection={<IconCheck size={18} />} onClick={() => void runAction(() => gameClient.bgRespondDouble(true))}>
              Accept (play for {match.cubeValue * 2})
            </Button>
            <Button size="md" color="red" variant="light" leftSection={<IconX size={18} />} onClick={() => void runAction(() => gameClient.bgRespondDouble(false))}>
              Decline (lose {match.cubeValue})
            </Button>
          </>
        )}
        {myTurn && match.phase === "Moving" && (
          <>
            <Button variant="default" leftSection={<IconArrowBackUp size={18} />} disabled={!match.canUndo} onClick={() => void runAction(() => gameClient.bgUndo())}>
              Undo
            </Button>
            <Button variant="light" leftSection={<IconBulb size={18} />} loading={asking} disabled={legal.length === 0} onClick={() => void askCoach()}>
              Ask the coach
            </Button>
            <Tooltip label="Play all your dice first" disabled={legal.length === 0}>
              <Button leftSection={<IconPlayerTrackNext size={18} />} disabled={legal.length > 0} onClick={() => void runAction(() => gameClient.bgEndTurn())}>
                End turn
              </Button>
            </Tooltip>
          </>
        )}
        {match.phase === "GameOver" && me && !matchOver && (
          <Button size="md" onClick={() => void runAction(() => gameClient.bgNextGame())}>
            Next game
          </Button>
        )}
        {match.phase === "GameOver" && isLeader && (
          <Button variant="subtle" onClick={() => void runAction(() => gameClient.backToLobby())}>
            Back to the lobby
          </Button>
        )}
      </Group>
      {matchOver && <Alert color="gray">Your opponent left, so the match is over.</Alert>}
    </Stack>
  );
}

function Checkers({ count, color }: { count: number; color: BgColor }) {
  if (count === 0) return null;
  const shown = Math.min(count, 5);
  return (
    <>
      {Array.from({ length: shown }, (_, i) => (
        <span key={i} className="bg-checker" data-color={color}>
          {i === shown - 1 && count > 5 ? count : ""}
        </span>
      ))}
    </>
  );
}

/** Which of the 3×3 cells hold a pip, per face. */
const PIPS: Record<number, number[]> = { 1: [4], 2: [0, 8], 3: [0, 4, 8], 4: [0, 2, 6, 8], 5: [0, 2, 4, 6, 8], 6: [0, 2, 3, 5, 6, 8] };

function Die({ value, used }: { value: number; used: boolean }) {
  return (
    <span className="bg-die" data-used={used}>
      {Array.from({ length: 9 }, (_, i) => (
        <span key={i} className="bg-pip" data-on={PIPS[value]?.includes(i) ?? false} />
      ))}
    </span>
  );
}

function Dice({ dice, remaining }: { dice: number[]; remaining: number[] }) {
  if (dice.length === 0) return <div className="bg-dice" aria-hidden />;
  const pool = [...remaining];
  return (
    <div className="bg-dice" aria-label={`Dice: ${dice.join(", ")}. Left to play: ${remaining.join(", ") || "none"}`}>
      {dice.map((d, i) => {
        const at = pool.indexOf(d);
        const used = at < 0;
        if (!used) pool.splice(at, 1);
        return <Die key={`${dice.join("")}-${i}`} value={d} used={used} />;
      })}
    </div>
  );
}

/** Borne-off checkers, drawn edge-on as thin slabs. */
function OffTray({ count, color }: { count: number; color: BgColor }) {
  return (
    <span className="bg-tray">
      <span className="bg-slabs">
        {Array.from({ length: count }, (_, i) => (
          <span key={i} className="bg-slab" data-color={color} />
        ))}
      </span>
      <span className="bg-off-count">{count}</span>
    </span>
  );
}
