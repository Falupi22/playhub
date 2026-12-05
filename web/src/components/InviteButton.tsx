import { Badge, Button, Checkbox, Group, Menu, Modal, ScrollArea, Stack, Text } from "@mantine/core";
import { useDisclosure } from "@mantine/hooks";
import { notifications } from "@mantine/notifications";
import { IconDeviceGamepad2, IconUserPlus, IconUsersGroup } from "@tabler/icons-react";
import { useState } from "react";
import { Link, useNavigate } from "react-router";
import { useFriends, useInvite, useParties } from "../api/social";
import { GAME_LABELS, GAME_TYPES, type GameType, type RoomSnapshot } from "../api/types";
import { gameClient } from "../realtime/gameClient";
import { confirmLeavingCurrentGame, runAction } from "../realtime/useGame";

/** Invite online friends, or a whole party, into the room you are in. They get a toast with a Join button. */
export function InviteButton({ room }: { room: RoomSnapshot }) {
  const [opened, { open, close }] = useDisclosure();
  const friends = useFriends(opened);
  const parties = useParties(opened);
  const invite = useInvite();
  const [picked, setPicked] = useState<string[]>([]);
  const inRoom = new Set(room.members.map((m) => m.userId));
  const online = (friends.data?.friends ?? []).filter((f) => f.online && !inRoom.has(f.id));
  const offline = (friends.data?.friends ?? []).filter((f) => !f.online && !inRoom.has(f.id));

  function done(delivered: number) {
    notifications.show({
      color: delivered > 0 ? "mint" : "gray",
      message: delivered > 0 ? `Invite sent to ${delivered} ${delivered === 1 ? "player" : "players"}.` : "Nobody you invited is online right now.",
    });
    setPicked([]);
    close();
  }

  return (
    <>
      <Button variant="light" leftSection={<IconUserPlus size={18} />} onClick={open}>
        Invite
      </Button>
      <Modal opened={opened} onClose={close} title="Invite to this room" centered>
        <Stack>
          {parties.data && parties.data.length > 0 && (
            <Stack gap={6}>
              <Text size="xs" fw={800} tt="uppercase" c="dimmed">
                Parties
              </Text>
              {parties.data.map((p) => (
                <Group key={p.id} justify="space-between" wrap="nowrap">
                  <Group gap="xs" wrap="nowrap">
                    <IconUsersGroup size={18} />
                    <Text fw={600} truncate>
                      {p.name}
                    </Text>
                    <Badge size="xs" variant="light" color="mint">
                      {p.members.filter((m) => m.online).length} online
                    </Badge>
                  </Group>
                  <Button size="xs" variant="light" loading={invite.isPending} onClick={() => invite.mutate({ partyId: p.id }, { onSuccess: (r) => done(r.delivered) })}>
                    Invite all
                  </Button>
                </Group>
              ))}
            </Stack>
          )}
          <Stack gap={6}>
            <Text size="xs" fw={800} tt="uppercase" c="dimmed">
              Friends online
            </Text>
            {friends.data && online.length === 0 && (
              <Text size="sm" c="dimmed">
                No friends online right now.{" "}
                {friends.data.friends.length === 0 && (
                  <Link to="/friends" onClick={close}>
                    Add some friends
                  </Link>
                )}
              </Text>
            )}
            <ScrollArea.Autosize mah={260}>
              <Checkbox.Group value={picked} onChange={setPicked}>
                <Stack gap={8}>
                  {online.map((f) => (
                    <Checkbox key={f.id} value={f.id} label={f.inRoomGame ? `${f.name} (in a game)` : f.name} />
                  ))}
                </Stack>
              </Checkbox.Group>
            </ScrollArea.Autosize>
            {offline.length > 0 && (
              <Text size="xs" c="dimmed">
                {offline.length} {offline.length === 1 ? "friend is" : "friends are"} offline. Share the room code with them instead.
              </Text>
            )}
          </Stack>
          <Button disabled={picked.length === 0} loading={invite.isPending} onClick={() => invite.mutate({ userIds: picked }, { onSuccess: (r) => done(r.delivered) })}>
            Send invite{picked.length > 1 ? "s" : ""}
          </Button>
        </Stack>
      </Modal>
    </>
  );
}

/**
 * "Play together" from a friend or party chat: opens a room for the picked game, invites them, and takes you there,
 * instead of making players find the room page and its Invite button themselves.
 */
export function PlayTogetherButton({ userIds, partyId, label = "Play together" }: { userIds?: string[]; partyId?: string; label?: string }) {
  const invite = useInvite();
  const navigate = useNavigate();
  const [busy, setBusy] = useState(false);

  async function start(gameType: GameType) {
    if (!confirmLeavingCurrentGame()) return;
    setBusy(true);
    const room = await runAction(() => gameClient.createRoom(gameType, "", ""));
    if (room) {
      try {
        const { delivered } = await invite.mutateAsync({ userIds, partyId });
        notifications.show({
          color: delivered > 0 ? "mint" : "gray",
          message: delivered > 0 ? "Invite sent. They'll get a Join button." : "Room ready. Nobody is online right now: share the room code with them.",
        });
      } catch {
        notifications.show({ color: "gray", message: "Room ready, but the invite didn't go through. Use the Invite button in the room." });
      }
      navigate(`/room/${room.code}`);
    }
    setBusy(false);
  }

  return (
    <Menu position="bottom-end" withinPortal>
      <Menu.Target>
        <Button size="xs" variant="light" leftSection={<IconDeviceGamepad2 size={16} />} loading={busy}>
          {label}
        </Button>
      </Menu.Target>
      <Menu.Dropdown>
        <Menu.Label>Open a room and invite</Menu.Label>
        {GAME_TYPES.map((g) => (
          <Menu.Item key={g} onClick={() => void start(g)}>
            {GAME_LABELS[g]}
          </Menu.Item>
        ))}
      </Menu.Dropdown>
    </Menu>
  );
}
