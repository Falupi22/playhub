import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { ApiError, api } from "./http";
import type {
  AdminOverview,
  AdminUser,
  AuditEntry,
  AuthProviders,
  GameLogEntry,
  GameStats,
  GameType,
  LeaderboardEntry,
  Me,
  Paged,
  RoomSummary,
} from "./types";

export const keys = {
  me: ["me"] as const,
};

/** The signed-in user, or null when signed out. */
export function useMe() {
  return useQuery({
    queryKey: keys.me,
    queryFn: async () => {
      try {
        return await api<Me>("/api/me");
      } catch (e) {
        if (e instanceof ApiError && e.status === 401) return null;
        throw e;
      }
    },
    staleTime: 60_000,
  });
}

export function useProviders() {
  return useQuery({ queryKey: ["providers"], queryFn: () => api<AuthProviders>("/api/auth/providers"), staleTime: Infinity });
}

export function useDevLogin() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (body: { displayName: string; asAdmin: boolean }) => api<void>("/api/auth/dev-login", { method: "POST", json: body }),
    onSuccess: () => qc.invalidateQueries(),
  });
}

export function usePasswordSignIn() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (body: { mode: "signin" | "signup"; username: string; password: string; displayName?: string }) =>
      body.mode === "signup"
        ? api<void>("/api/auth/register", { method: "POST", json: { username: body.username, password: body.password, displayName: body.displayName } })
        : api<void>("/api/auth/password-login", { method: "POST", json: { username: body.username, password: body.password } }),
    onSuccess: () => qc.invalidateQueries(),
  });
}

export function useUsernameAvailable(name: string, enabled: boolean) {
  return useQuery({
    queryKey: ["username-available", name],
    queryFn: () => api<{ username: string; available: boolean; reason: string | null }>(`/api/auth/username-available/${encodeURIComponent(name)}`),
    enabled: enabled && name.length > 0,
    staleTime: 10_000,
  });
}

export function useLogout() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: () => api<void>("/api/auth/logout", { method: "POST" }),
    onSuccess: () => {
      qc.setQueryData(keys.me, null);
      qc.clear();
    },
  });
}

export function useUpdateProfile() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (displayName: string) => api<void>("/api/me", { method: "PATCH", json: { displayName } }),
    onSuccess: () => qc.invalidateQueries({ queryKey: keys.me }),
  });
}

export function useDeleteAccount() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: () => api<void>("/api/me", { method: "DELETE" }),
    onSuccess: () => {
      qc.setQueryData(keys.me, null);
      qc.clear();
    },
  });
}

export function useMyStats() {
  return useQuery({ queryKey: ["stats"], queryFn: () => api<GameStats[]>("/api/me/stats") });
}

export function useGames(params: { gameType?: GameType; mine?: boolean; page: number }) {
  const search = new URLSearchParams({ page: String(params.page) });
  if (params.gameType) search.set("gameType", params.gameType);
  if (params.mine) search.set("mine", "true");
  return useQuery({
    queryKey: ["games", params],
    queryFn: () => api<Paged<GameLogEntry>>(`/api/games?${search}`),
    placeholderData: (prev) => prev,
  });
}

export function useLeaderboard(gameType: GameType, days: number) {
  return useQuery({
    queryKey: ["leaderboard", gameType, days],
    queryFn: () => api<LeaderboardEntry[]>(`/api/leaderboard?gameType=${gameType}&days=${days}`),
  });
}

export function useRooms(gameType: GameType) {
  return useQuery({
    queryKey: ["rooms", gameType],
    queryFn: () => api<RoomSummary[]>(`/api/rooms?gameType=${gameType}`),
    refetchInterval: 5_000,
  });
}

export function useThemes() {
  return useQuery({ queryKey: ["themes"], queryFn: () => api<string[]>("/api/bingo/themes"), staleTime: Infinity });
}

// ------------------------------------------------------------------ admin

export function useAdminOverview() {
  return useQuery({ queryKey: ["admin", "overview"], queryFn: () => api<AdminOverview>("/api/admin/overview"), refetchInterval: 10_000 });
}

export function useAdminUsers(search: string, bannedOnly: boolean, page: number) {
  const params = new URLSearchParams({ page: String(page) });
  if (search) params.set("search", search);
  if (bannedOnly) params.set("bannedOnly", "true");
  return useQuery({
    queryKey: ["admin", "users", search, bannedOnly, page],
    queryFn: () => api<Paged<AdminUser>>(`/api/admin/users?${params}`),
    placeholderData: (prev) => prev,
  });
}

export function useAudit() {
  return useQuery({ queryKey: ["admin", "audit"], queryFn: () => api<AuditEntry[]>("/api/admin/audit") });
}

export function useBan() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, reason, ban }: { id: string; reason?: string; ban: boolean }) =>
      api<void>(`/api/admin/users/${id}/${ban ? "ban" : "unban"}`, { method: "POST", json: ban ? { reason } : {} }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["admin"] }),
  });
}
