import { Badge, Box, Button, Group, SimpleGrid, Stack, Text, Title } from "@mantine/core";
import { IconArrowRight, IconMessages, IconRobot, IconTrophy, IconUsersGroup } from "@tabler/icons-react";
import { useEffect, useRef } from "react";
import { Link } from "react-router";
import { useMe } from "../api/queries";
import { useLive } from "../api/social";
import { BackgammonGlyph, BingoGlyph, GAMES, StoryGlyph, TicTacToeGlyph, TwentyQGlyph, gameVars } from "../games/meta";

// Pieces drifting around the hero. depth = how much they follow the pointer.
const PIECES = [
  { G: BingoGlyph, x: "72%", y: "12%", s: "92px", r: "-12deg", depth: 18, t: "7s", d: "0s" },
  { G: BackgammonGlyph, x: "86%", y: "52%", s: "110px", r: "10deg", depth: 28, t: "8s", d: "-2s" },
  { G: TicTacToeGlyph, x: "62%", y: "62%", s: "78px", r: "6deg", depth: 12, t: "6s", d: "-1s", desktop: true },
  { G: TwentyQGlyph, x: "90%", y: "6%", s: "64px", r: "14deg", depth: 8, t: "9s", d: "-3s", desktop: true },
  { G: StoryGlyph, x: "56%", y: "18%", s: "60px", r: "-8deg", depth: 10, t: "7.5s", d: "-4s", desktop: true },
];

function useParallax() {
  const ref = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const el = ref.current;
    if (!el || window.matchMedia("(prefers-reduced-motion: reduce)").matches || window.matchMedia("(pointer: coarse)").matches) return;
    let frame = 0;
    const move = (e: PointerEvent) => {
      cancelAnimationFrame(frame);
      frame = requestAnimationFrame(() => {
        const r = el.getBoundingClientRect();
        el.style.setProperty("--px", String(((e.clientX - r.left) / r.width - 0.5) * 2));
        el.style.setProperty("--py", String(((e.clientY - r.top) / r.height - 0.5) * 2));
      });
    };
    el.addEventListener("pointermove", move);
    return () => {
      el.removeEventListener("pointermove", move);
      cancelAnimationFrame(frame);
    };
  }, []);
  return ref;
}

function LiveLine() {
  const { data } = useLive();
  if (!data) return null;
  const playing = Object.values(data.playing).reduce((a, b) => a + b, 0);
  return (
    <Group gap={8} wrap="nowrap">
      <span className="live-dot" data-off={data.online === 0 || undefined} />
      <Text size="sm" c="dimmed">
        {data.online === 0
          ? "Quiet right now. Start a room and invite someone."
          : `${data.online} ${data.online === 1 ? "player" : "players"} online · ${playing} ${playing === 1 ? "game" : "games"} running`}
      </Text>
    </Group>
  );
}

const PERKS = [
  { icon: IconUsersGroup, title: "Parties that stick around", text: "Make a crew once, chat any time, and pull everyone into a room with one invite." },
  { icon: IconRobot, title: "Bots and an AI host", text: "Fill empty seats with bots, or play games the AI runs: it keeps secrets, writes and judges." },
  { icon: IconMessages, title: "Talk while you play", text: "Room chat, private messages and party chat, all live." },
  { icon: IconTrophy, title: "Every game counts", text: "Leaderboards, a games log and your own stats. Bot games stay off the board." },
];

export function HomePage() {
  const { data: me } = useMe();
  const stage = useParallax();
  const live = useLive();
  const firstGame = me ? "/play/bingo" : "/login";

  return (
    <Stack gap={56}>
      <Box ref={stage} className="hero" px={{ base: "lg", sm: 56 }} py={{ base: 48, sm: 88 }}>
        <div className="hero-stage">
          {PIECES.map(({ G, ...p }, i) => (
            <div
              key={i}
              className="piece"
              data-desktop={p.desktop || undefined}
              style={{ "--x": p.x, "--y": p.y, "--s": p.s, "--r": p.r, "--depth": p.depth, "--t": p.t, "--d": p.d } as React.CSSProperties}
            >
              <G />
            </div>
          ))}
        </div>
        <Stack gap="lg" maw={600}>
          <LiveLine />
          <Title order={1} fz={{ base: 44, sm: 72 }} lh={0.98}>
            Pull up a chair.
            <br />
            It's <span className="scribble">game night</span>.
          </Title>
          <Text size="lg" c="dimmed" maw={500}>
            Five games, live in your browser. Play your friends, fill the table with bots, or let the AI host a round.
          </Text>
          <Group>
            <Button size="lg" component={Link} to={firstGame} rightSection={<IconArrowRight size={18} />}>
              {me ? "Find a table" : "Sign in to play"}
            </Button>
            {me ? (
              <Button size="lg" variant="default" component={Link} to="/friends">
                Friends & parties
              </Button>
            ) : (
              <Button size="lg" variant="default" component={Link} to="/about">
                How it works
              </Button>
            )}
          </Group>
        </Stack>
      </Box>

      <Stack gap="md">
        <Group justify="space-between" align="end">
          <Title order={2} fz={{ base: 28, sm: 36 }}>
            Pick your table
          </Title>
          <Text size="sm" c="dimmed">
            All free. All live.
          </Text>
        </Group>
        <SimpleGrid cols={{ base: 1, sm: 2, lg: 3 }} spacing="lg">
          {GAMES.map((g) => {
            const playing = live.data?.playing[g.type] ?? 0;
            return (
              <Link
                key={g.type}
                to={`/play/${g.type}`}
                className="game-tile"
                style={gameVars(g.color)}
                aria-label={`${g.label}: ${g.tagline}`}
              >
                <Group justify="space-between" align="start" wrap="nowrap">
                  <g.Glyph size={60} className="glyph" />
                  <Group gap={6}>
                    {g.ai && (
                      <Badge color="plum" variant="light">
                        AI host
                      </Badge>
                    )}
                    {playing > 0 && (
                      <Badge color={g.color} variant="light" leftSection={<span className="live-dot" />}>
                        {playing} live
                      </Badge>
                    )}
                  </Group>
                </Group>
                <div>
                  <Text className="brand-word" fz={26} lh={1.1}>
                    {g.label}
                  </Text>
                  <Text size="sm" fw={700} className="game-accent">
                    {g.tagline}
                  </Text>
                </div>
                <Text size="sm" c="dimmed" style={{ flex: 1 }}>
                  {g.blurb}
                </Text>
                <Group justify="space-between">
                  <Text size="xs" c="dimmed" fw={600}>
                    {g.players}
                  </Text>
                  <IconArrowRight size={18} className="game-accent" />
                </Group>
              </Link>
            );
          })}
        </SimpleGrid>
      </Stack>

      <SimpleGrid cols={{ base: 1, xs: 2, md: 4 }} spacing="xl">
        {PERKS.map((f) => (
          <Stack key={f.title} gap={6}>
            <f.icon size={28} stroke={1.6} color="var(--mantine-color-brass-6)" />
            <Text fw={800}>{f.title}</Text>
            <Text size="sm" c="dimmed">
              {f.text}
            </Text>
          </Stack>
        ))}
      </SimpleGrid>
    </Stack>
  );
}
