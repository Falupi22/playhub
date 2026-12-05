import {
  ActionIcon,
  Alert,
  Badge,
  Button,
  Card,
  Center,
  CopyButton,
  Grid,
  Group,
  Loader,
  Modal,
  PasswordInput,
  Stack,
  Tabs,
  Text,
  Title,
  Tooltip,
} from "@mantine/core";
import { useMediaQuery } from "@mantine/hooks";
import { IconCheck, IconCopy, IconDoorExit, IconLock } from "@tabler/icons-react";
import { useEffect, useRef, useState } from "react";
import { Link, useNavigate, useParams } from "react-router";
import { useMe } from "../api/queries";
import { GAME_LABELS } from "../api/types";
import { ChatPanel, PlayersList } from "../components/RoomSide";
import { BackgammonPanel } from "../games/BackgammonPanel";
import { BingoPanel } from "../games/BingoPanel";
import { TicTacToePanel } from "../games/TicTacToePanel";
import { StoryDuelPanel, TwentyQPanel } from "../games/AiGamePanels";
import { InviteButton } from "../components/InviteButton";
import { gameClient, hubErrorMessage } from "../realtime/gameClient";
import { runAction, useGameState } from "../realtime/useGame";

export function RoomPage() {
  const { code = "" } = useParams();
  const upper = code.toUpperCase();
  const navigate = useNavigate();
  const { data: me } = useMe();
  const { status, room, chat, left } = useGameState();
  const isMobile = useMediaQuery("(max-width: 62em)");
  const [joinError, setJoinError] = useState<string | null>(null);
  const [needsPassword, setNeedsPassword] = useState(false);
  const [confirmLeave, setConfirmLeave] = useState(false);
  const [password, setPassword] = useState("");
  const attempted = useRef<string | null>(null);

  const inThisRoom = room?.code === upper;

  // Opening a room link directly: join it once the connection is up.
  useEffect(() => {
    if (status !== "connected" || inThisRoom || attempted.current === upper || left?.code === upper) return;
    attempted.current = upper;
    gameClient.joinRoom(upper, null).catch((e) => {
      const message = hubErrorMessage(e);
      if (message.includes("password")) setNeedsPassword(true);
      else setJoinError(message);
    });
  }, [status, inThisRoom, upper, left]);

  if (left?.code === upper) {
    return (
      <Center py="xl">
        <Stack align="center">
          <Alert color="orange" title="You left the room">
            {left.reason ?? "You are no longer in this room."}
          </Alert>
          <Button component={Link} to="/play/bingo" onClick={() => gameClient.clearLeft()}>
            Back to the lobby
          </Button>
        </Stack>
      </Center>
    );
  }

  if (joinError) {
    return (
      <Center py="xl">
        <Stack align="center">
          <Alert color="red" title={`Can't join room ${upper}`}>
            {joinError}
          </Alert>
          <Button component={Link} to="/play/bingo">
            Back to the lobby
          </Button>
        </Stack>
      </Center>
    );
  }

  if (!inThisRoom || !room || !me) {
    return (
      <>
        <Center py="xl">
          <Loader aria-label="Joining room" />
        </Center>
        <Modal opened={needsPassword} onClose={() => navigate("/play/bingo")} title={`Room ${upper} is password protected`} centered>
          <form
            onSubmit={async (e) => {
              e.preventDefault();
              const joined = await runAction(() => gameClient.joinRoom(upper, password));
              if (joined) setNeedsPassword(false);
            }}
          >
            <Stack>
              <PasswordInput label="Password" value={password} onChange={(e) => setPassword(e.currentTarget.value)} data-autofocus required />
              <Button type="submit">Join</Button>
            </Stack>
          </form>
        </Modal>
      </>
    );
  }

  async function leave() {
    setConfirmLeave(false);
    const gameType = room!.gameType;
    await runAction(() => gameClient.leaveRoom());
    navigate(`/play/${gameType}`);
  }

  const game =
    room.gameType === "bingo" ? (
      <BingoPanel room={room} meId={me.id} />
    ) : room.gameType === "tictactoe" ? (
      <TicTacToePanel room={room} meId={me.id} />
    ) : room.gameType === "twentyq" ? (
      <TwentyQPanel room={room} meId={me.id} />
    ) : room.gameType === "storyduel" ? (
      <StoryDuelPanel room={room} meId={me.id} />
    ) : (
      <BackgammonPanel room={room} meId={me.id} />
    );
  const players = <PlayersList room={room} meId={me.id} />;

  return (
    <Stack gap="md">
      <Group justify="space-between" wrap="wrap" gap="xs">
        <Stack gap={0}>
          <Group gap="xs">
            <Title order={1} fz={{ base: 24, sm: 32 }}>
              {room.name ?? `${GAME_LABELS[room.gameType]} room`}
            </Title>
            {room.hasPassword && <IconLock size={18} aria-label="Password protected" />}
          </Group>
          <Group gap={6}>
            <Text c="dimmed" size="sm">
              {GAME_LABELS[room.gameType]} · Code
            </Text>
            <Badge variant="outline" size="lg" style={{ letterSpacing: 2 }}>
              {room.code}
            </Badge>
            <CopyButton value={`${window.location.origin}/room/${room.code}`}>
              {({ copied, copy }) => (
                <Tooltip label={copied ? "Link copied" : "Copy invite link"}>
                  <ActionIcon variant="subtle" onClick={copy} aria-label="Copy invite link">
                    {copied ? <IconCheck size={16} /> : <IconCopy size={16} />}
                  </ActionIcon>
                </Tooltip>
              )}
            </CopyButton>
            {status !== "connected" && (
              <Badge color="yellow" variant="light">
                Reconnecting…
              </Badge>
            )}
          </Group>
        </Stack>
        <Group gap="xs">
          <InviteButton room={room} />
          <Button variant="default" leftSection={<IconDoorExit size={18} />} onClick={() => (room.status === "Playing" ? setConfirmLeave(true) : void leave())}>
            Leave room
          </Button>
        </Group>
        <Modal opened={confirmLeave} onClose={() => setConfirmLeave(false)} title="Leave the game?" centered>
          <Stack>
            <Text size="sm">The game is still going. If you leave now, it counts as a loss (a forfeit) in your stats.</Text>
            <Group justify="flex-end">
              <Button variant="default" onClick={() => setConfirmLeave(false)}>
                Keep playing
              </Button>
              <Button color="red" onClick={() => void leave()}>
                Leave anyway
              </Button>
            </Group>
          </Stack>
        </Modal>
      </Group>

      {isMobile ? (
        <Tabs defaultValue="game" keepMounted={false}>
          <Tabs.List grow>
            <Tabs.Tab value="game">Game</Tabs.Tab>
            <Tabs.Tab value="chat">Chat</Tabs.Tab>
            <Tabs.Tab value="players">Players ({room.members.length})</Tabs.Tab>
          </Tabs.List>
          <Tabs.Panel value="game" pt="md">
            {game}
          </Tabs.Panel>
          <Tabs.Panel value="chat" pt="md">
            <ChatPanel chat={chat} meId={me.id} height="55vh" />
          </Tabs.Panel>
          <Tabs.Panel value="players" pt="md">
            {players}
          </Tabs.Panel>
        </Tabs>
      ) : (
        <Grid gutter="lg">
          <Grid.Col span={8}>
            <Card padding="lg">{game}</Card>
          </Grid.Col>
          <Grid.Col span={4}>
            <Stack>
              <Card padding="md">{players}</Card>
              <Card padding="md">
                <ChatPanel chat={chat} meId={me.id} height={380} />
              </Card>
            </Stack>
          </Grid.Col>
        </Grid>
      )}
    </Stack>
  );
}
