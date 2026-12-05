import { Button, Group, Stack, Text } from "@mantine/core";
import { notifications } from "@mantine/notifications";
import { useQueryClient } from "@tanstack/react-query";
import { useEffect, useRef } from "react";
import { useLocation, useNavigate } from "react-router";
import { socialKeys } from "../api/social";
import { GAME_LABELS, type DirectMessage, type GameInvite, type PartyMessage } from "../api/types";
import { GAME_META, gameVars } from "../games/meta";
import { gameClient } from "../realtime/gameClient";
import { confirmLeavingCurrentGame } from "../realtime/useGame";

/**
 * Turns the server's social pushes into cache updates and toasts: new private and party messages appear instantly,
 * friend and party lists refresh, and game invites pop up with a Join button. Mounted once, for signed-in players.
 */
export function SocialBridge({ meId }: { meId: string }) {
  const qc = useQueryClient();
  const navigate = useNavigate();
  const location = useLocation();
  // Read the current path inside handlers without re-subscribing on every navigation.
  const path = useRef(location.pathname + location.search);
  path.current = location.pathname + location.search;

  useEffect(() => {
    const offs = [
      gameClient.on("FriendsChanged", () => {
        void qc.invalidateQueries({ queryKey: socialKeys.friends });
        // Search results show "Requested" / "Friends": refresh them too when a request is accepted or cancelled.
        void qc.invalidateQueries({ queryKey: ["player-search"] });
      }),
      gameClient.on("PartiesChanged", () => void qc.invalidateQueries({ queryKey: socialKeys.parties })),

      gameClient.on<DirectMessage>("DirectMessage", (m) => {
        const friendId = m.fromId === meId ? m.toId : m.fromId;
        qc.setQueryData<DirectMessage[]>(socialKeys.dm(friendId), (old) => (old && !old.some((x) => x.id === m.id) ? [...old, m] : old));
        void qc.invalidateQueries({ queryKey: socialKeys.friends });
        if (m.fromId !== meId && !path.current.includes(`chat=${friendId}`)) {
          notifications.show({
            id: `dm-${friendId}`,
            title: "New message",
            message: m.text.length > 90 ? `${m.text.slice(0, 90)}…` : m.text,
            onClick: () => navigate(`/friends?chat=${friendId}`),
            style: { cursor: "pointer" },
          });
        }
      }),

      gameClient.on<PartyMessage>("PartyMessage", (m) => {
        qc.setQueryData<PartyMessage[]>(socialKeys.party(m.partyId), (old) => (old && !old.some((x) => x.id === m.id) ? [...old, m] : old));
        void qc.invalidateQueries({ queryKey: socialKeys.parties });
      }),

      gameClient.on<GameInvite>("GameInvite", (invite) => {
        const meta = GAME_META[invite.gameType];
        const id = `invite-${invite.code}`;
        notifications.show({
          id,
          autoClose: 30_000,
          withBorder: true,
          color: meta.color,
          icon: <meta.Glyph size={22} />,
          title: `${invite.fromName} invites you to ${GAME_LABELS[invite.gameType]}`,
          message: (
            <Stack gap={6} style={gameVars(meta.color)}>
              <Text size="sm" c="dimmed">
                {invite.partyName ? `Party “${invite.partyName}” · ` : ""}
                {invite.roomName ?? `Room ${invite.code}`} · {invite.players}/{invite.maxPlayers} players
                {invite.playing ? " · game in progress" : ""}
              </Text>
              <Group gap="xs">
                <Button
                  size="xs"
                  color={meta.color}
                  onClick={() => {
                    if (!confirmLeavingCurrentGame()) return;
                    notifications.hide(id);
                    navigate(`/room/${invite.code}`);
                  }}
                >
                  Join
                </Button>
                <Button size="xs" variant="subtle" color="gray" onClick={() => notifications.hide(id)}>
                  Not now
                </Button>
              </Group>
            </Stack>
          ),
        });
      }),
    ];
    return () => offs.forEach((off) => off());
  }, [qc, navigate, meId]);

  return null;
}
