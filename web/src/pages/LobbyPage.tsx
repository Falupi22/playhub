import {
  Badge,
  Button,
  Card,
  Group,
  Loader,
  Modal,
  PasswordInput,
  SimpleGrid,
  Stack,
  Text,
  TextInput,
  Title,
} from "@mantine/core";
import { IconDoorEnter, IconLock, IconPlus, IconRobot, IconUsers } from "@tabler/icons-react";
import { useState } from "react";
import { Navigate, useNavigate, useParams } from "react-router";
import { useRooms } from "../api/queries";
import { AI_GAMES, GAME_TYPES, type GameType, type RoomSummary } from "../api/types";
import { GAME_META, gameVars } from "../games/meta";
import { gameClient } from "../realtime/gameClient";
import { confirmLeavingCurrentGame, runAction, useGameState } from "../realtime/useGame";

export function LobbyPage() {
  const { gameType } = useParams();
  if (!GAME_TYPES.includes(gameType as GameType)) return <Navigate to="/play/bingo" replace />;
  return <Lobby gameType={gameType as GameType} key={gameType} />;
}

function Lobby({ gameType }: { gameType: GameType }) {
  const navigate = useNavigate();
  const { status, room } = useGameState();
  const rooms = useRooms(gameType);
  const [name, setName] = useState("");
  const [password, setPassword] = useState("");
  const [joinCode, setJoinCode] = useState("");
  const [pending, setPending] = useState(false);
  const [passwordFor, setPasswordFor] = useState<string | null>(null);
  const [joinPassword, setJoinPassword] = useState("");
  const connected = status === "connected";

  async function create() {
    if (!confirmLeavingCurrentGame()) return;
    setPending(true);
    const created = await runAction(() => gameClient.createRoom(gameType, name.trim(), password));
    setPending(false);
    if (created) navigate(`/room/${created.code}`);
  }

  const isAi = AI_GAMES.includes(gameType);
  const meta = GAME_META[gameType];

  /**
   * One click: a private room against a medium bot (Bingo gets three bots and waits for the leader to start).
   * AI-hosted games have no bots: the room starts straight away with the AI as host.
   */
  async function playBots() {
    if (!confirmLeavingCurrentGame()) return;
    setPending(true);
    const created = await runAction(async () => {
      const r = await gameClient.createRoom(gameType, "", "");
      if (isAi) {
        await gameClient.startGame();
        return r;
      }
      const bots = gameType === "bingo" ? 3 : 1;
      for (let i = 0; i < bots; i++) await gameClient.addBot("Medium");
      if (gameType !== "bingo") await gameClient.startGame();
      return r;
    });
    setPending(false);
    if (created) navigate(`/room/${created.code}`);
  }

  async function join(code: string, pw: string | null) {
    if (gameClient.getState().room?.code !== code.toUpperCase() && !confirmLeavingCurrentGame()) return;
    setPending(true);
    const joined = await runAction(() => gameClient.joinRoom(code, pw));
    setPending(false);
    if (joined) {
      setPasswordFor(null);
      navigate(`/room/${joined.code}`);
    }
  }

  function onRoomClick(r: RoomSummary) {
    if (r.hasPassword && room?.code !== r.code) {
      setJoinPassword("");
      setPasswordFor(r.code);
    } else {
      void join(r.code, null);
    }
  }

  return (
    <Stack gap="lg">
      <div className="game-banner" style={gameVars(meta.color)}>
        <meta.Glyph size={150} className="glyph-big" />
        <Stack gap={6} maw={560} pos="relative">
          <Group gap="xs">
            <Badge color={meta.color} variant="light">
              {meta.players}
            </Badge>
            {meta.ai && (
              <Badge color="plum" variant="light">
                AI host
              </Badge>
            )}
          </Group>
          <Title order={1} fz={{ base: 34, sm: 48 }}>
            {meta.label}
          </Title>
          <Text c="dimmed">{meta.blurb}</Text>
          <Group mt="sm">
            <Button
              color={meta.color}
              leftSection={<IconRobot size={18} />}
              loading={pending}
              disabled={!connected}
              onClick={() => void playBots()}
            >
              {isAi ? "Play solo with the AI" : gameType === "bingo" ? "Play with bots" : "Play vs bot"}
            </Button>
          </Group>
          <Text size="xs" c="dimmed">
            {isAi
              ? "Opens a private room and starts right away. Friends can still join with the code."
              : gameType === "bingo"
                ? "Creates a room with three bots. Add more or invite friends in the room."
                : "Starts a match against a medium bot right away. Click its level in the room to change it."}
          </Text>
        </Stack>
      </div>

      {room && (
        <Card bg="var(--mantine-color-brass-light)">
          <Group justify="space-between">
            <Text>
              You are in room <b>{room.code}</b>.
            </Text>
            <Button onClick={() => navigate(`/room/${room.code}`)}>Back to room</Button>
          </Group>
        </Card>
      )}

      <SimpleGrid cols={{ base: 1, md: 2 }} spacing="lg">
        <Card padding="lg">
          <form
            onSubmit={(e) => {
              e.preventDefault();
              void create();
            }}
          >
            <Stack>
              <Title order={3}>Create a room</Title>
              <TextInput label="Room name" description="Optional" value={name} onChange={(e) => setName(e.currentTarget.value)} maxLength={32} />
              <PasswordInput
                label="Password"
                description="Optional. Players will need it to join."
                value={password}
                onChange={(e) => setPassword(e.currentTarget.value)}
                maxLength={64}
              />
              <Button type="submit" leftSection={<IconPlus size={18} />} loading={pending} disabled={!connected}>
                Create room
              </Button>
            </Stack>
          </form>
        </Card>

        <Card padding="lg">
          <form
            onSubmit={(e) => {
              e.preventDefault();
              void join(joinCode, joinPassword || null);
            }}
          >
            <Stack>
              <Title order={3}>Join with a code</Title>
              <TextInput
                label="Room code"
                placeholder="e.g. K7QP2M"
                value={joinCode}
                onChange={(e) => setJoinCode(e.currentTarget.value.toUpperCase())}
                maxLength={6}
                required
                styles={{ input: { letterSpacing: 4, fontWeight: 700, textTransform: "uppercase" } }}
              />
              <PasswordInput label="Password" description="Only if the room has one" value={joinPassword} onChange={(e) => setJoinPassword(e.currentTarget.value)} />
              <Button type="submit" variant="light" leftSection={<IconDoorEnter size={18} />} loading={pending} disabled={!connected || joinCode.length < 6}>
                Join room
              </Button>
            </Stack>
          </form>
        </Card>
      </SimpleGrid>

      <Group justify="space-between">
        <Title order={3}>Open rooms</Title>
        {rooms.isFetching && <Loader size="xs" />}
      </Group>

      {rooms.data?.length === 0 && <Text c="dimmed">No rooms yet. Create the first one!</Text>}

      <SimpleGrid cols={{ base: 1, sm: 2, lg: 3 }} spacing="md">
        {rooms.data?.map((r) => {
          const joinable = r.status !== "Playing" && r.players < r.maxPlayers;
          return (
            <Card key={r.code} padding="md">
              <Stack gap="xs">
                <Group justify="space-between" wrap="nowrap">
                  <Text fw={700} truncate>
                    {r.name ?? `${r.leaderName}'s room`}
                  </Text>
                  {r.hasPassword && <IconLock size={16} aria-label="Password protected" />}
                </Group>
                <Group gap="xs">
                  <Badge variant="outline">{r.code}</Badge>
                  <Badge color={r.status === "Lobby" ? "green" : r.status === "Playing" ? "orange" : "gray"} variant="light">
                    {r.status === "Lobby" ? "Waiting" : r.status}
                  </Badge>
                  <Badge variant="light" color="gray" leftSection={<IconUsers size={12} />}>
                    {r.players}/{r.maxPlayers}
                  </Badge>
                </Group>
                <Button size="xs" variant="light" disabled={!connected || (!joinable && room?.code !== r.code)} onClick={() => onRoomClick(r)}>
                  {room?.code === r.code ? "Open" : joinable ? "Join" : r.status === "Playing" ? "In progress" : "Full"}
                </Button>
              </Stack>
            </Card>
          );
        })}
      </SimpleGrid>

      <Modal opened={passwordFor !== null} onClose={() => setPasswordFor(null)} title={`Join room ${passwordFor ?? ""}`} centered>
        <form
          onSubmit={(e) => {
            e.preventDefault();
            if (passwordFor) void join(passwordFor, joinPassword);
          }}
        >
          <Stack>
            <PasswordInput label="Room password" value={joinPassword} onChange={(e) => setJoinPassword(e.currentTarget.value)} data-autofocus required />
            <Button type="submit" loading={pending}>
              Join
            </Button>
          </Stack>
        </form>
      </Modal>
    </Stack>
  );
}
