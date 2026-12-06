import { ActionIcon, Badge, Box, Button, Group, Menu, ScrollArea, Stack, Text, TextInput, Tooltip } from "@mantine/core";
import { IconChevronDown, IconCrown, IconRobot, IconSend, IconUserMinus } from "@tabler/icons-react";
import { useEffect, useRef, useState } from "react";
import { AI_GAMES, SKILL_GAMES, type BotDifficulty, type ChatMessage, type RoomSnapshot } from "../api/types";

const DIFFICULTY_COLOR: Record<BotDifficulty, string> = { Easy: "green", Medium: "yellow", Hard: "red" };

export function AddBotButton({ room, fullWidth = false }: { room: RoomSnapshot; fullWidth?: boolean }) {
  const full = room.members.length >= room.maxPlayers;
  // Bingo is pure luck, so a bot has no level there: one click adds a standard bot.
  if (!SKILL_GAMES.includes(room.gameType))
    return (
      <Button
        variant="light"
        size="xs"
        leftSection={<IconRobot size={16} />}
        disabled={full}
        fullWidth={fullWidth}
        onClick={() => void runAction(() => gameClient.addBot("Medium"))}
      >
        {full ? "Room is full" : "Add a bot"}
      </Button>
    );
  return (
    <Menu position="bottom-start" withinPortal>
      <Menu.Target>
        <Button variant="light" size="xs" leftSection={<IconRobot size={16} />} disabled={full} fullWidth={fullWidth}>
          {full ? "Room is full" : "Add a bot"}
        </Button>
      </Menu.Target>
      <Menu.Dropdown>
        <Menu.Label>Bot difficulty</Menu.Label>
        {(["Easy", "Medium", "Hard"] as const).map((d) => (
          <Menu.Item key={d} onClick={() => void runAction(() => gameClient.addBot(d))} leftSection={<Box w={8} h={8} bg={`${DIFFICULTY_COLOR[d]}.6`} style={{ borderRadius: "50%" }} />}>
            {d}
          </Menu.Item>
        ))}
      </Menu.Dropdown>
    </Menu>
  );
}
import { gameClient } from "../realtime/gameClient";
import { AiFeedback } from "./AiFeedback";
import { runAction, useGameState } from "../realtime/useGame";

export function PlayersList({ room, meId }: { room: RoomSnapshot; meId: string }) {
  const iAmLeader = room.leaderId === meId;
  return (
    <Stack gap={6}>
      <Group justify="space-between">
        <Text fw={700}>Players</Text>
        <Badge variant="light">
          {room.members.length}/{room.maxPlayers}
        </Badge>
      </Group>
      {room.members.map((m) => (
        <Group key={m.userId} justify="space-between" wrap="nowrap">
          <Group gap={8} wrap="nowrap" style={{ minWidth: 0 }}>
            {m.isBot ? (
              <IconRobot size={14} style={{ flexShrink: 0 }} color="var(--mantine-color-plum-5)" aria-label="Bot" />
            ) : (
              <Box
                w={9}
                h={9}
                style={{ borderRadius: "50%", flexShrink: 0, background: `var(--mantine-color-${m.connected ? "green" : "gray"}-6)` }}
                role="img"
                aria-label={m.connected ? "online" : "offline"}
              />
            )}
            <Text truncate fw={m.userId === meId ? 700 : 400}>
              {m.displayName}
              {m.userId === meId && " (you)"}
            </Text>
            {m.isLeader && (
              <Tooltip label="Room leader">
                <IconCrown size={16} color="var(--mantine-color-yellow-6)" aria-label="Room leader" />
              </Tooltip>
            )}
            {m.isBot && !m.botDifficulty && (
              <Badge size="xs" variant="light" color="gray">
                bot
              </Badge>
            )}
            {m.isBot &&
              m.botDifficulty &&
              (iAmLeader ? (
                <Menu position="bottom-start" withinPortal>
                  <Menu.Target>
                    <Badge
                      component="button"
                      type="button"
                      size="xs"
                      variant="light"
                      color={DIFFICULTY_COLOR[m.botDifficulty]}
                      style={{ cursor: "pointer" }}
                      aria-label={`${m.displayName}: ${m.botDifficulty.toLowerCase()} bot. Change level`}
                      rightSection={<IconChevronDown size={10} />}
                    >
                      bot · {m.botDifficulty.toLowerCase()}
                    </Badge>
                  </Menu.Target>
                  <Menu.Dropdown>
                    <Menu.Label>Bot level</Menu.Label>
                    {(["Easy", "Medium", "Hard"] as const).map((d) => (
                      <Menu.Item
                        key={d}
                        disabled={d === m.botDifficulty}
                        onClick={() => void runAction(() => gameClient.setBotDifficulty(m.userId, d))}
                        leftSection={<Box w={8} h={8} bg={`${DIFFICULTY_COLOR[d]}.6`} style={{ borderRadius: "50%" }} />}
                      >
                        {d}
                      </Menu.Item>
                    ))}
                  </Menu.Dropdown>
                </Menu>
              ) : (
                <Badge size="xs" variant="light" color={DIFFICULTY_COLOR[m.botDifficulty]}>
                  bot · {m.botDifficulty.toLowerCase()}
                </Badge>
              ))}
            {!m.connected && (
              <Text size="xs" c="dimmed">
                reconnecting…
              </Text>
            )}
          </Group>
          {iAmLeader && m.userId !== meId && (
            <Tooltip label={`Remove ${m.displayName}`}>
              <ActionIcon variant="subtle" color="red" aria-label={`Remove ${m.displayName}`} onClick={() => void runAction(() => gameClient.kick(m.userId))}>
                <IconUserMinus size={16} />
              </ActionIcon>
            </Tooltip>
          )}
        </Group>
      ))}
      {iAmLeader && room.status !== "Playing" && !AI_GAMES.includes(room.gameType) && (
        <Box pt={4}>
          <AddBotButton room={room} />
        </Box>
      )}
    </Stack>
  );
}

export function ChatPanel({ chat, meId, height = 320 }: { chat: ChatMessage[]; meId: string; height?: number | string }) {
  const [text, setText] = useState("");
  const viewport = useRef<HTMLDivElement>(null);
  const { typing } = useGameState();

  useEffect(() => {
    viewport.current?.scrollTo({ top: viewport.current.scrollHeight, behavior: "smooth" });
  }, [chat.length, typing.length]);

  async function send() {
    const value = text.trim();
    if (!value) return;
    setText("");
    const name = gameClient.getState().room?.members.find((m) => m.userId === meId)?.displayName ?? "You";
    const sent = await runAction(async () => {
      await gameClient.sendChatFrom({ id: meId, name }, value);
      return true;
    });
    if (!sent) setText((current) => current || value); // give the text back so nothing is lost
  }

  return (
    <Stack gap="xs">
      <Text fw={700}>Chat</Text>
      <ScrollArea h={height} viewportRef={viewport} type="auto" offsetScrollbars>
        <Stack gap={6} role="log" aria-live="polite" aria-label="Room chat">
          {chat.map((m) =>
            m.system ? (
              <Text key={m.id} size="xs" c="dimmed" ta="center">
                {m.text}
              </Text>
            ) : (
              <Box key={m.id} className="chat-line" data-pending={m.pending || undefined}>
                <Text size="xs" c={m.userId === meId ? "brass.7" : "dimmed"} fw={700}>
                  {m.name} · {new Date(m.sentAt).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })}
                </Text>
                <Group gap={4} wrap="nowrap" align="flex-start" justify="space-between">
                  <Text size="sm" style={{ overflowWrap: "anywhere" }}>
                    {m.text}
                  </Text>
                  {m.aiInteractionId && <AiFeedback interactionId={m.aiInteractionId} label={`${m.name}'s message`} />}
                </Group>
              </Box>
            ),
          )}
          {typing.length > 0 && (
            <Text size="xs" c="dimmed" fs="italic" aria-live="polite">
              {typing.map((t) => t.name).join(", ")} {typing.length === 1 ? "is" : "are"} typing…
            </Text>
          )}
        </Stack>
      </ScrollArea>
      <form
        onSubmit={(e) => {
          e.preventDefault();
          void send();
        }}
      >
        <TextInput
          aria-label="Chat message"
          placeholder="Say something…"
          value={text}
          maxLength={300}
          onChange={(e) => setText(e.currentTarget.value)}
          rightSection={
            <ActionIcon type="submit" variant="subtle" aria-label="Send message">
              <IconSend size={16} />
            </ActionIcon>
          }
        />
      </form>
    </Stack>
  );
}
