import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "./http";
import type { DirectMessage, FriendsView, Party, PartyMessage, Relation, SearchResult } from "./types";

export const socialKeys = {
  friends: ["friends"] as const,
  parties: ["parties"] as const,
  dm: (friendId: string) => ["dm", friendId] as const,
  party: (partyId: string) => ["party-messages", partyId] as const,
};

export function useFriends(enabled = true) {
  return useQuery({ queryKey: socialKeys.friends, queryFn: () => api<FriendsView>("/api/friends"), enabled, staleTime: 30_000 });
}

export function useParties(enabled = true) {
  return useQuery({ queryKey: socialKeys.parties, queryFn: () => api<Party[]>("/api/parties"), enabled, staleTime: 30_000 });
}

export function usePlayerSearch(q: string) {
  const term = q.trim();
  return useQuery({
    queryKey: ["player-search", term],
    queryFn: () => api<SearchResult[]>(`/api/users/search?q=${encodeURIComponent(term)}`),
    enabled: term.length >= 2,
    staleTime: 10_000,
  });
}

function useInvalidateSocial() {
  const qc = useQueryClient();
  return () => {
    void qc.invalidateQueries({ queryKey: socialKeys.friends });
    void qc.invalidateQueries({ queryKey: ["player-search"] });
  };
}

export function useSendFriendRequest() {
  const done = useInvalidateSocial();
  return useMutation({
    mutationFn: (userId: string) => api<{ relation: Relation }>("/api/friends/requests", { method: "POST", json: { userId } }),
    onSuccess: done,
  });
}

export function useAcceptFriend() {
  const done = useInvalidateSocial();
  return useMutation({
    mutationFn: (userId: string) => api<{ relation: Relation }>(`/api/friends/requests/${userId}/accept`, { method: "POST" }),
    onSuccess: done,
  });
}

/** Decline, cancel or unfriend. */
export function useRemoveFriend() {
  const done = useInvalidateSocial();
  return useMutation({
    mutationFn: (userId: string) => api<void>(`/api/friends/${userId}`, { method: "DELETE" }),
    onSuccess: done,
  });
}

export function useConversation(friendId: string | null) {
  return useQuery({
    queryKey: socialKeys.dm(friendId ?? ""),
    queryFn: () => api<DirectMessage[]>(`/api/friends/${friendId}/messages`),
    enabled: friendId !== null,
  });
}

/**
 * Messages show up the moment they're sent (with a temporary negative id), instead of after the server round trip.
 * The real message replaces the temporary one; whichever of the server's answer and its push arrives first wins.
 */
function useOptimisticSend<M extends { id: number; text: string }>(key: readonly unknown[], url: string, draft: (text: string, tempId: number) => M) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (text: string) => api<M>(url, { method: "POST", json: { text } }),
    onMutate: (text) => {
      const temp = draft(text, -Date.now());
      qc.setQueryData<M[]>(key, (old) => (old ? [...old, temp] : old));
      return temp.id;
    },
    onSuccess: (real, _text, tempId) =>
      qc.setQueryData<M[]>(key, (old) => {
        const rest = (old ?? []).filter((m) => m.id !== tempId);
        return rest.some((m) => m.id === real.id) ? rest : [...rest, real];
      }),
    onError: (_e, _text, tempId) => qc.setQueryData<M[]>(key, (old) => old?.filter((m) => m.id !== tempId)),
  });
}

export function useSendDirect(friendId: string, meId: string) {
  return useOptimisticSend<DirectMessage>(socialKeys.dm(friendId), `/api/friends/${friendId}/messages`, (text, id) => ({
    id,
    fromId: meId,
    toId: friendId,
    text,
    sentAt: new Date().toISOString(),
    read: false,
  }));
}

export function markDirectRead(friendId: string) {
  return api<void>(`/api/friends/${friendId}/read`, { method: "POST" });
}

export function usePartyMessages(partyId: string | null) {
  return useQuery({
    queryKey: socialKeys.party(partyId ?? ""),
    queryFn: () => api<PartyMessage[]>(`/api/parties/${partyId}/messages`),
    enabled: partyId !== null,
  });
}

export function useSendPartyMessage(partyId: string, meId: string) {
  return useOptimisticSend<PartyMessage>(socialKeys.party(partyId), `/api/parties/${partyId}/messages`, (text, id) => ({
    id,
    partyId,
    userId: meId,
    name: null,
    text,
    sentAt: new Date().toISOString(),
  }));
}

export function markPartyRead(partyId: string) {
  return api<void>(`/api/parties/${partyId}/read`, { method: "POST" });
}

export function useCreateParty() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (body: { name: string; memberIds: string[] }) => api<{ id: string }>("/api/parties", { method: "POST", json: body }),
    onSuccess: () => qc.invalidateQueries({ queryKey: socialKeys.parties }),
  });
}

export function useRenameParty() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, name }: { id: string; name: string }) => api<void>(`/api/parties/${id}`, { method: "PATCH", json: { name } }),
    onSuccess: () => qc.invalidateQueries({ queryKey: socialKeys.parties }),
  });
}

export function useAddPartyMember() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, userId }: { id: string; userId: string }) => api<void>(`/api/parties/${id}/members`, { method: "POST", json: { userId } }),
    onSuccess: () => qc.invalidateQueries({ queryKey: socialKeys.parties }),
  });
}

/** Leave (userId = me) or remove a member (leader only). */
export function useRemovePartyMember() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, userId }: { id: string; userId: string }) => api<void>(`/api/parties/${id}/members/${userId}`, { method: "DELETE" }),
    onSuccess: () => qc.invalidateQueries({ queryKey: socialKeys.parties }),
  });
}

export function useInvite() {
  return useMutation({
    mutationFn: (body: { userIds?: string[]; partyId?: string }) => api<{ delivered: number }>("/api/invites", { method: "POST", json: body }),
  });
}

export interface LiveStats {
  online: number;
  rooms: number;
  playing: Record<string, number>;
}

export function useLive() {
  return useQuery({ queryKey: ["live"], queryFn: () => api<LiveStats>("/api/live"), refetchInterval: 20_000, staleTime: 10_000 });
}

export function useSendContact() {
  return useMutation({
    mutationFn: (body: { name: string; email: string; subject: string; message: string; website: string }) =>
      api<void>("/api/contact", { method: "POST", json: body }),
  });
}

export interface ContactItem {
  id: number;
  name: string;
  email: string;
  subject: string;
  body: string;
  createdAt: string;
  read: boolean;
  signedIn: boolean;
}

export function useInbox(page: number) {
  return useQuery({
    queryKey: ["inbox", page],
    queryFn: () => api<{ total: number; unread: number; page: number; pageSize: number; items: ContactItem[] }>(`/api/admin/contact?page=${page}`),
  });
}

export function useContactEmail() {
  return useQuery({
    queryKey: ["inbox", "email"],
    queryFn: () => api<{ enabled: boolean; to: string | null; from: string; missing: string[] }>("/api/admin/contact/email"),
  });
}

export function useTestContactEmail() {
  return useMutation({ mutationFn: () => api<{ sent: boolean; to: string }>("/api/admin/contact/email/test", { method: "POST" }) });
}

export function useMarkContactRead() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (id: number) => api<void>(`/api/admin/contact/${id}/read`, { method: "POST" }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["inbox"] }),
  });
}

export function useDeleteContact() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (id: number) => api<void>(`/api/admin/contact/${id}`, { method: "DELETE" }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["inbox"] }),
  });
}
