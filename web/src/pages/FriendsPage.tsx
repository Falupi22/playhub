import {
  ActionIcon,
  Avatar,
  Badge,
  Button,
  Card,
  Center,
  Checkbox,
  Grid,
  Group,
  Indicator,
  Loader,
  Menu,
  Modal,
  ScrollArea,
  Stack,
  Tabs,
  Text,
  TextInput,
  Title,
  Tooltip,
  UnstyledButton,
} from "@mantine/core";
import { useDebouncedValue, useDisclosure, useMediaQuery } from "@mantine/hooks";
import { notifications } from "@mantine/notifications";
import {
  IconArrowLeft,
  IconCheck,
  IconCrown,
  IconDots,
  IconLogout,
  IconPencil,
  IconPlus,
  IconSearch,
  IconSend,
  IconUserMinus,
  IconUserPlus,
  IconUsersGroup,
  IconX,
} from "@tabler/icons-react";
import { useQueryClient } from "@tanstack/react-query";
import { useEffect, useRef, useState } from "react";
import { useSearchParams } from "react-router";
import { ApiError } from "../api/http";
import { PlayTogetherButton } from "../components/InviteButton";
import { useMe } from "../api/queries";
import {
  markDirectRead,
  markPartyRead,
  socialKeys,
  useAcceptFriend,
  useAddPartyMember,
  useConversation,
  useCreateParty,
  useFriends,
  useParties,
  usePartyMessages,
  usePlayerSearch,
  useRemoveFriend,
  useRemovePartyMember,
  useRenameParty,
  useSendDirect,
  useSendFriendRequest,
  useSendPartyMessage,
} from "../api/social";
import { GAME_LABELS, type Friend, type GameType, type Party, type SearchResult } from "../api/types";

function errorText(e: unknown) {
  return e instanceof ApiError ? e.message : "Something went wrong. Try again.";
}

function fail(e: unknown) {
  notifications.show({ color: "red", title: "Couldn't do that", message: errorText(e) });
}

function PlayerAvatar({ name, url, online, size = 38 }: { name: string; url: string | null; online?: boolean; size?: number }) {
  const avatar = (
    <Avatar src={url} alt={name} radius="xl" size={size} color="brass">
      {name.slice(0, 2).toUpperCase()}
    </Avatar>
  );
  if (online === undefined) return avatar;
  return (
    <Indicator color={online ? "mint" : "gray"} position="bottom-end" offset={5} size={11} withBorder>
      {avatar}
    </Indicator>
  );
}

function NameAndHandle({ name, username }: { name: string; username: string | null }) {
  return (
    <div style={{ minWidth: 0 }}>
      <Text fw={600} truncate lh={1.2}>
        {name}
      </Text>
      {username && (
        <Text size="xs" c="dimmed" truncate>
          @{username}
        </Text>
      )}
    </div>
  );
}

// ------------------------------------------------------------------ find & requests

function FindPlayers() {
  const [q, setQ] = useState("");
  const [term] = useDebouncedValue(q, 300);
  const search = usePlayerSearch(term);
  const send = useSendFriendRequest();
  const accept = useAcceptFriend();
  const isEmail = term.includes("@") && !term.trim().startsWith("@");

  function action(r: SearchResult) {
    switch (r.relation) {
      case "Friend":
        return <Badge color="mint" variant="light">Friends</Badge>;
      case "Outgoing":
        return <Badge color="gray" variant="light">Requested</Badge>;
      case "Incoming":
        return (
          <Button size="xs" color="mint" leftSection={<IconCheck size={14} />} onClick={() => accept.mutate(r.id, { onError: fail })}>
            Accept
          </Button>
        );
      default:
        return (
          <Button
            size="xs"
            variant="light"
            leftSection={<IconUserPlus size={14} />}
            loading={send.isPending && send.variables === r.id}
            onClick={() =>
              send.mutate(r.id, {
                onError: fail,
                onSuccess: (res) =>
                  notifications.show({ color: "mint", message: res.relation === "Friend" ? `You and ${r.name} are now friends.` : `Request sent to ${r.name}.` }),
              })
            }
          >
            Add
          </Button>
        );
    }
  }

  return (
    <Stack gap="xs">
      <TextInput
        leftSection={<IconSearch size={16} />}
        placeholder="Find by @username, name or exact email"
        value={q}
        onChange={(e) => setQ(e.currentTarget.value)}
        aria-label="Find players"
        rightSection={search.isFetching ? <Loader size="xs" /> : null}
      />
      {term.trim().length >= 2 && search.data && (
        <Stack gap={6}>
          {search.data.length === 0 && (
            <Text size="sm" c="dimmed">
              {isEmail && !term.trim().startsWith("@") ? "No player with that email. Emails must match exactly." : "No players found."}
            </Text>
          )}
          {search.data.map((r) => (
            <Group key={r.id} justify="space-between" wrap="nowrap">
              <Group gap="sm" wrap="nowrap" style={{ minWidth: 0 }}>
                <PlayerAvatar name={r.name} url={r.avatarUrl} size={32} />
                <NameAndHandle name={r.name} username={r.username} />
              </Group>
              {action(r)}
            </Group>
          ))}
        </Stack>
      )}
    </Stack>
  );
}

function Requests() {
  const { data } = useFriends();
  const accept = useAcceptFriend();
  const remove = useRemoveFriend();
  if (!data || (data.incoming.length === 0 && data.outgoing.length === 0)) return null;
  return (
    <Stack gap={6}>
      {data.incoming.length > 0 && (
        <Text size="xs" fw={800} tt="uppercase" c="dimmed">
          Waiting for you ({data.incoming.length})
        </Text>
      )}
      {data.incoming.map((r) => (
        <Group key={r.userId} justify="space-between" wrap="nowrap">
          <Group gap="sm" wrap="nowrap" style={{ minWidth: 0 }}>
            <PlayerAvatar name={r.name} url={r.avatarUrl} size={32} />
            <NameAndHandle name={r.name} username={r.username} />
          </Group>
          <Group gap={4} wrap="nowrap">
            <Button size="xs" color="mint" onClick={() => accept.mutate(r.userId, { onError: fail })}>
              Accept
            </Button>
            <Tooltip label="Decline">
              <ActionIcon variant="subtle" color="gray" aria-label={`Decline ${r.name}`} onClick={() => remove.mutate(r.userId, { onError: fail })}>
                <IconX size={16} />
              </ActionIcon>
            </Tooltip>
          </Group>
        </Group>
      ))}
      {data.outgoing.length > 0 && (
        <Text size="xs" fw={800} tt="uppercase" c="dimmed" mt={4}>
          Sent ({data.outgoing.length})
        </Text>
      )}
      {data.outgoing.map((r) => (
        <Group key={r.userId} justify="space-between" wrap="nowrap">
          <Text size="sm" truncate>
            {r.name}
          </Text>
          <Button size="xs" variant="subtle" color="gray" onClick={() => remove.mutate(r.userId, { onError: fail })}>
            Cancel
          </Button>
        </Group>
      ))}
    </Stack>
  );
}

// ------------------------------------------------------------------ lists

function FriendRow({ f, active, onOpen }: { f: Friend; active: boolean; onOpen: () => void }) {
  return (
    <UnstyledButton
      onClick={onOpen}
      p={8}
      style={{ borderRadius: 12, background: active ? "var(--mantine-color-brass-light)" : undefined }}
      aria-current={active || undefined}
    >
      <Group justify="space-between" wrap="nowrap">
        <Group gap="sm" wrap="nowrap" style={{ minWidth: 0 }}>
          <PlayerAvatar name={f.name} url={f.avatarUrl} online={f.online} />
          <div style={{ minWidth: 0 }}>
            <Text fw={700} truncate>
              {f.name}
            </Text>
            <Text size="xs" c="dimmed" truncate>
              {f.username ? `@${f.username} · ` : ""}
              {f.inRoomGame ? `Playing ${GAME_LABELS[f.inRoomGame as GameType] ?? f.inRoomGame}` : f.online ? "Online" : "Offline"}
            </Text>
          </div>
        </Group>
        {f.unread > 0 && (
          <Badge color="coral" circle>
            {f.unread}
          </Badge>
        )}
      </Group>
    </UnstyledButton>
  );
}

function PartyRow({ p, active, onOpen }: { p: Party; active: boolean; onOpen: () => void }) {
  const online = p.members.filter((m) => m.online).length;
  return (
    <UnstyledButton onClick={onOpen} p={8} style={{ borderRadius: 12, background: active ? "var(--mantine-color-brass-light)" : undefined }} aria-current={active || undefined}>
      <Group justify="space-between" wrap="nowrap">
        <Group gap="sm" wrap="nowrap" style={{ minWidth: 0 }}>
          <Avatar.Group spacing="sm">
            {p.members.slice(0, 3).map((m) => (
              <Avatar key={m.id} src={m.avatarUrl} radius="xl" size={30} color="brass">
                {m.name.slice(0, 2).toUpperCase()}
              </Avatar>
            ))}
          </Avatar.Group>
          <div style={{ minWidth: 0 }}>
            <Text fw={700} truncate>
              {p.name}
            </Text>
            <Text size="xs" c="dimmed">
              {p.members.length} members · {online} online
            </Text>
          </div>
        </Group>
        {p.unread > 0 && (
          <Badge color="coral" circle>
            {p.unread}
          </Badge>
        )}
      </Group>
    </UnstyledButton>
  );
}

function NewPartyButton({ onCreated }: { onCreated: (id: string) => void }) {
  const [opened, { open, close }] = useDisclosure();
  const [name, setName] = useState("");
  const [members, setMembers] = useState<string[]>([]);
  const friends = useFriends();
  const create = useCreateParty();
  return (
    <>
      <Button size="xs" variant="light" leftSection={<IconPlus size={14} />} onClick={open}>
        New party
      </Button>
      <Modal opened={opened} onClose={close} title="New party" centered>
        <form
          onSubmit={(e) => {
            e.preventDefault();
            create.mutate(
              { name: name.trim(), memberIds: members },
              {
                onError: fail,
                onSuccess: (r) => {
                  close();
                  setName("");
                  setMembers([]);
                  onCreated(r.id);
                },
              },
            );
          }}
        >
          <Stack>
            <TextInput label="Party name" placeholder="Friday crew" value={name} onChange={(e) => setName(e.currentTarget.value)} maxLength={40} required data-autofocus />
            <Text size="sm" fw={600}>
              Add friends
            </Text>
            {friends.data?.friends.length === 0 && (
              <Text size="sm" c="dimmed">
                You can only add friends. Find players first, then come back.
              </Text>
            )}
            <ScrollArea.Autosize mah={240}>
              <Checkbox.Group value={members} onChange={setMembers}>
                <Stack gap={8}>
                  {friends.data?.friends.map((f) => <Checkbox key={f.id} value={f.id} label={f.name} />)}
                </Stack>
              </Checkbox.Group>
            </ScrollArea.Autosize>
            <Button type="submit" loading={create.isPending} disabled={!name.trim()}>
              Create party
            </Button>
          </Stack>
        </form>
      </Modal>
    </>
  );
}

// ------------------------------------------------------------------ conversations

function Composer({ onSend, placeholder }: { onSend: (text: string) => Promise<unknown>; placeholder: string }) {
  const [text, setText] = useState("");
  return (
    <form
      onSubmit={async (e) => {
        e.preventDefault();
        const value = text.trim();
        if (!value) return;
        // Clear right away and keep typing: the message is already shown while it's on its way.
        setText("");
        try {
          await onSend(value);
        } catch (err) {
          setText((current) => current || value); // give the text back so nothing is lost
          fail(err);
        }
      }}
    >
      <Group gap="xs" wrap="nowrap">
        <TextInput style={{ flex: 1 }} value={text} onChange={(e) => setText(e.currentTarget.value)} placeholder={placeholder} maxLength={500} aria-label="Message" />
        <ActionIcon type="submit" size="lg" variant="filled" disabled={!text.trim()} aria-label="Send">
          <IconSend size={18} />
        </ActionIcon>
      </Group>
    </form>
  );
}

function useStickToBottom(dep: unknown) {
  const ref = useRef<HTMLDivElement>(null);
  useEffect(() => {
    ref.current?.scrollTo({ top: ref.current.scrollHeight });
  }, [dep]);
  return ref;
}

function time(iso: string) {
  const d = new Date(iso);
  const today = new Date().toDateString() === d.toDateString();
  return today ? d.toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" }) : d.toLocaleDateString([], { day: "numeric", month: "short" });
}

function DirectChat({ friend, meId, onBack }: { friend: Friend; meId: string; onBack?: () => void }) {
  const qc = useQueryClient();
  const conversation = useConversation(friend.id);
  const send = useSendDirect(friend.id, meId);
  const remove = useRemoveFriend();
  const viewport = useStickToBottom(conversation.data?.length);
  const [confirm, setConfirm] = useState(false);

  // Opening the chat (and every new message while it is open) marks it read.
  useEffect(() => {
    if (friend.unread > 0) void markDirectRead(friend.id).then(() => qc.invalidateQueries({ queryKey: socialKeys.friends }));
  }, [friend.id, friend.unread, conversation.data?.length, qc]);

  return (
    <Stack gap="sm" h="100%">
      <Group justify="space-between" wrap="nowrap">
        <Group gap="sm" wrap="nowrap">
          {onBack && (
            <ActionIcon variant="subtle" onClick={onBack} aria-label="Back to list">
              <IconArrowLeft size={18} />
            </ActionIcon>
          )}
          <PlayerAvatar name={friend.name} url={friend.avatarUrl} online={friend.online} />
          <div>
            <Text fw={800}>{friend.name}</Text>
            <Text size="xs" c="dimmed">
              {friend.username ? `@${friend.username} · ` : ""}Friends since {new Date(friend.since).toLocaleDateString()}
            </Text>
          </div>
        </Group>
        <Group gap="xs" wrap="nowrap">
          <PlayTogetherButton userIds={[friend.id]} />
          <Menu position="bottom-end">
            <Menu.Target>
              <ActionIcon variant="subtle" color="gray" aria-label="Friend options">
                <IconDots size={18} />
              </ActionIcon>
            </Menu.Target>
            <Menu.Dropdown>
              <Menu.Item color="red" leftSection={<IconUserMinus size={16} />} onClick={() => setConfirm(true)}>
                Remove friend
              </Menu.Item>
            </Menu.Dropdown>
          </Menu>
        </Group>
      </Group>
      <ScrollArea h={420} viewportRef={viewport} type="auto" offsetScrollbars>
        <Stack gap={6} py="xs">
          {conversation.isLoading && <Loader size="sm" mx="auto" />}
          {conversation.data?.length === 0 && (
            <Text c="dimmed" ta="center" size="sm" py="xl">
              Say hi to {friend.name}.
            </Text>
          )}
          {conversation.data?.map((m) => (
            <div key={m.id} className="bubble" data-mine={m.fromId === meId || undefined} data-pending={m.id < 0 || undefined}>
              <Text size="sm">{m.text}</Text>
              <Text size="10px" c="dimmed" ta="right">
                {time(m.sentAt)}
              </Text>
            </div>
          ))}
        </Stack>
      </ScrollArea>
      <Composer placeholder={`Message ${friend.name}`} onSend={(t) => send.mutateAsync(t)} />
      <Modal opened={confirm} onClose={() => setConfirm(false)} title={`Remove ${friend.name}?`} centered>
        <Stack>
          <Text size="sm">
            You'll stop being friends and neither of you can open this chat. If you become friends again, the old messages come back. Shared
            parties aren't changed.
          </Text>
          <Group justify="end">
            <Button variant="default" onClick={() => setConfirm(false)}>
              Keep
            </Button>
            <Button color="red" loading={remove.isPending} onClick={() => remove.mutate(friend.id, { onError: fail, onSuccess: () => onBack?.() })}>
              Remove friend
            </Button>
          </Group>
        </Stack>
      </Modal>
    </Stack>
  );
}

function PartyChat({ party, meId, onBack, onLeft }: { party: Party; meId: string; onBack?: () => void; onLeft: () => void }) {
  const qc = useQueryClient();
  const messages = usePartyMessages(party.id);
  const send = useSendPartyMessage(party.id, meId);
  const friends = useFriends();
  const rename = useRenameParty();
  const add = useAddPartyMember();
  const removeMember = useRemovePartyMember();
  const viewport = useStickToBottom(messages.data?.length);
  const [renaming, setRenaming] = useState(false);
  const [newName, setNewName] = useState(party.name);
  const isOwner = party.ownerId === meId;
  const memberIds = new Set(party.members.map((m) => m.id));
  const addable = (friends.data?.friends ?? []).filter((f) => !memberIds.has(f.id));

  useEffect(() => {
    if (party.unread > 0) void markPartyRead(party.id).then(() => qc.invalidateQueries({ queryKey: socialKeys.parties }));
  }, [party.id, party.unread, messages.data?.length, qc]);

  return (
    <Stack gap="sm">
      <Group justify="space-between" wrap="nowrap">
        <Group gap="sm" wrap="nowrap" style={{ minWidth: 0 }}>
          {onBack && (
            <ActionIcon variant="subtle" onClick={onBack} aria-label="Back to list">
              <IconArrowLeft size={18} />
            </ActionIcon>
          )}
          <IconUsersGroup size={26} color="var(--mantine-color-brass-6)" />
          <div style={{ minWidth: 0 }}>
            <Text fw={800} truncate>
              {party.name}
            </Text>
            <Text size="xs" c="dimmed">
              {party.members.length} members
            </Text>
          </div>
        </Group>
        <Group gap="xs" wrap="nowrap">
          <PlayTogetherButton partyId={party.id} label="Play as a party" />
          <Menu position="bottom-end">
            <Menu.Target>
              <ActionIcon variant="subtle" color="gray" aria-label="Party options">
                <IconDots size={18} />
              </ActionIcon>
            </Menu.Target>
            <Menu.Dropdown>
              {isOwner && (
                <Menu.Item leftSection={<IconPencil size={16} />} onClick={() => setRenaming(true)}>
                  Rename
                </Menu.Item>
              )}
              {addable.length > 0 && <Menu.Label>Add a friend</Menu.Label>}
              {addable.slice(0, 8).map((f) => (
                <Menu.Item key={f.id} leftSection={<IconUserPlus size={16} />} onClick={() => add.mutate({ id: party.id, userId: f.id }, { onError: fail })}>
                  {f.name}
                </Menu.Item>
              ))}
              <Menu.Divider />
              <Menu.Item
                color="red"
                leftSection={<IconLogout size={16} />}
                onClick={() => removeMember.mutate({ id: party.id, userId: meId }, { onError: fail, onSuccess: onLeft })}
              >
                Leave party
              </Menu.Item>
            </Menu.Dropdown>
          </Menu>
        </Group>
      </Group>

      <Group gap={6}>
        {party.members.map((m) => (
          <Badge
            key={m.id}
            variant="light"
            color={m.online ? "mint" : "gray"}
            leftSection={m.id === party.ownerId ? <IconCrown size={11} /> : null}
            rightSection={
              isOwner && m.id !== meId ? (
                <ActionIcon
                  size="xs"
                  variant="transparent"
                  color="gray"
                  aria-label={`Remove ${m.name} from the party`}
                  onClick={() => removeMember.mutate({ id: party.id, userId: m.id }, { onError: fail })}
                >
                  <IconX size={10} />
                </ActionIcon>
              ) : null
            }
          >
            {m.id === meId ? "You" : m.name}
          </Badge>
        ))}
      </Group>

      <ScrollArea h={380} viewportRef={viewport} type="auto" offsetScrollbars>
        <Stack gap={6} py="xs">
          {messages.isLoading && <Loader size="sm" mx="auto" />}
          {messages.data?.map((m) =>
            m.userId === null ? (
              <Text key={m.id} size="xs" c="dimmed" ta="center" fs="italic">
                {m.text}
              </Text>
            ) : (
              <div key={m.id} className="bubble" data-mine={m.userId === meId || undefined} data-pending={m.id < 0 || undefined}>
                {m.userId !== meId && (
                  <Text size="xs" fw={700} c="brass.7">
                    {m.name}
                  </Text>
                )}
                <Text size="sm">{m.text}</Text>
                <Text size="10px" c="dimmed" ta="right">
                  {time(m.sentAt)}
                </Text>
              </div>
            ),
          )}
        </Stack>
      </ScrollArea>
      <Composer placeholder={`Message ${party.name}`} onSend={(t) => send.mutateAsync(t)} />

      <Modal opened={renaming} onClose={() => setRenaming(false)} title="Rename party" centered>
        <form
          onSubmit={(e) => {
            e.preventDefault();
            rename.mutate({ id: party.id, name: newName.trim() }, { onError: fail, onSuccess: () => setRenaming(false) });
          }}
        >
          <Stack>
            <TextInput value={newName} onChange={(e) => setNewName(e.currentTarget.value)} maxLength={40} required data-autofocus aria-label="Party name" />
            <Button type="submit" loading={rename.isPending}>
              Save
            </Button>
          </Stack>
        </form>
      </Modal>
    </Stack>
  );
}

// ------------------------------------------------------------------ page

export function FriendsPage() {
  const { data: me } = useMe();
  const friends = useFriends();
  const parties = useParties();
  const [params, setParams] = useSearchParams();
  const isMobile = useMediaQuery("(max-width: 48em)");
  const chatId = params.get("chat");
  const partyId = params.get("party");
  const tab = partyId || params.get("tab") === "parties" ? "parties" : "friends";

  const openFriend = (id: string) => setParams({ chat: id }, { replace: true });
  const openParty = (id: string) => setParams({ party: id }, { replace: true });
  const back = () => setParams(tab === "parties" ? { tab: "parties" } : {}, { replace: true });

  const friend = friends.data?.friends.find((f) => f.id === chatId) ?? null;
  const party = parties.data?.find((p) => p.id === partyId) ?? null;
  const hasConversation = !!(friend || party);

  if (!me) return null;

  const list = (
    <Card padding="md">
      <Tabs value={tab} onChange={(v) => setParams(v === "parties" ? { tab: "parties" } : {}, { replace: true })}>
        <Tabs.List grow mb="md">
          <Tabs.Tab value="friends">
            Friends {friends.data && friends.data.incoming.length > 0 && <Badge size="xs" color="coral" ml={4}>{friends.data.incoming.length}</Badge>}
          </Tabs.Tab>
          <Tabs.Tab value="parties">Parties</Tabs.Tab>
        </Tabs.List>

        <Tabs.Panel value="friends">
          <Stack gap="md">
            <FindPlayers />
            <Requests />
            <Stack gap={2}>
              {friends.isLoading && <Loader size="sm" mx="auto" />}
              {friends.data?.friends.length === 0 && (
                <Text size="sm" c="dimmed" ta="center" py="md">
                  No friends yet. Search above by name or email. They'll need to accept.
                </Text>
              )}
              {friends.data?.friends.map((f) => <FriendRow key={f.id} f={f} active={f.id === chatId} onOpen={() => openFriend(f.id)} />)}
            </Stack>
          </Stack>
        </Tabs.Panel>

        <Tabs.Panel value="parties">
          <Stack gap="md">
            <Group justify="space-between">
              <Text size="sm" c="dimmed">
                Parties stay together between games.
              </Text>
              <NewPartyButton onCreated={openParty} />
            </Group>
            <Stack gap={2}>
              {parties.data?.length === 0 && (
                <Text size="sm" c="dimmed" ta="center" py="md">
                  No parties yet. Make one with your regular crew.
                </Text>
              )}
              {parties.data?.map((p) => <PartyRow key={p.id} p={p} active={p.id === partyId} onOpen={() => openParty(p.id)} />)}
            </Stack>
          </Stack>
        </Tabs.Panel>
      </Tabs>
    </Card>
  );

  const conversation = (
    <Card padding="md" mih={isMobile ? undefined : 560}>
      {friend ? (
        <DirectChat key={friend.id} friend={friend} meId={me.id} onBack={isMobile ? back : undefined} />
      ) : party ? (
        <PartyChat key={party.id} party={party} meId={me.id} onBack={isMobile ? back : undefined} onLeft={back} />
      ) : (
        <Center h={500}>
          <Stack align="center" gap={6}>
            <IconUsersGroup size={44} stroke={1.3} color="var(--mantine-color-dimmed)" />
            <Text c="dimmed">Pick a friend or a party to chat.</Text>
          </Stack>
        </Center>
      )}
    </Card>
  );

  return (
    <Stack gap="lg">
      <div>
        <Title order={1}>Friends & parties</Title>
        <Text c="dimmed">Find players, chat, and keep your crew together for the next game.</Text>
      </div>
      {isMobile ? (
        hasConversation ? conversation : list
      ) : (
        <Grid gutter="lg">
          <Grid.Col span={{ base: 12, sm: 5, lg: 4 }}>{list}</Grid.Col>
          <Grid.Col span={{ base: 12, sm: 7, lg: 8 }}>{conversation}</Grid.Col>
        </Grid>
      )}
    </Stack>
  );
}
