import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "./http";

export type AiFeature = "BingoWords" | "BotChat" | "CoachHint" | "TwentyQuestions" | "StoryWriter" | "StoryJudge";
export const AI_FEATURES: AiFeature[] = ["BingoWords", "BotChat", "CoachHint", "TwentyQuestions", "StoryWriter", "StoryJudge"];
export const AI_FEATURE_LABEL: Record<AiFeature, string> = {
  BingoWords: "Bingo words",
  BotChat: "Bot chat",
  CoachHint: "Backgammon coach",
  TwentyQuestions: "20 Questions host",
  StoryWriter: "Story Duel writer",
  StoryJudge: "Story Duel judge",
};
export type AiOutcome = "Ok" | "Rejected" | "Failed" | "TimedOut" | "Refused" | "OverBudget" | "Throttled";

export interface AiBudgetStatus {
  spentTodayUsd: number;
  spentMonthUsd: number;
  dailyBudgetUsd: number;
  monthlyBudgetUsd: number;
  callsLastMinute: number;
  maxCallsPerMinute: number;
}

export interface AiFeatureStats {
  feature: AiFeature;
  calls: number;
  outcomes: Partial<Record<AiOutcome, number>>;
  averageLatencyMs: number;
  inputTokens: number;
  outputTokens: number;
  costUsd: number;
  thumbsUp: number;
  thumbsDown: number;
}

export interface AiSummary {
  provider: string;
  model: string;
  enabled: boolean;
  budget: AiBudgetStatus;
  evalRunning: boolean;
  days: number;
  features: AiFeatureStats[];
}

export interface AiInteractionRow {
  id: string;
  createdAt: string;
  feature: AiFeature;
  model: string;
  outcome: AiOutcome;
  note: string | null;
  latencyMs: number;
  inputTokens: number;
  outputTokens: number;
  score: number | null;
  costUsd: number;
  preview: string | null;
  up: number;
  down: number;
}

export interface AiInteractionDetail {
  id: string;
  createdAt: string;
  feature: AiFeature;
  provider: string;
  model: string;
  systemPrompt: string;
  userPrompt: string;
  response: string | null;
  outcome: AiOutcome;
  note: string | null;
  latencyMs: number;
  inputTokens: number;
  outputTokens: number;
  costUsd: number;
  roomCode: string | null;
  evalRunId: string | null;
  score: number | null;
  feedback: { positive: boolean; createdAt: string; user: string | null; flaggedWords: string[] | null }[];
}

export interface AiEvalRun {
  id: string;
  startedAt: string;
  finishedAt: string | null;
  provider: string;
  model: string;
  status: "Running" | "Done" | "Failed";
  cases: number;
  passed: number;
  averageScore: number;
  averageLatencyMs: number;
  costUsd: number;
  note: string | null;
  done: number;
}

export interface InteractionFilter {
  feature?: AiFeature;
  outcome?: AiOutcome;
  rating?: "up" | "down";
  evalRunId?: string;
  page: number;
}

function query(params: Record<string, string | number | undefined>) {
  const q = new URLSearchParams();
  for (const [k, v] of Object.entries(params)) if (v !== undefined && v !== "") q.set(k, String(v));
  return q.toString();
}

export function useAiSummary() {
  return useQuery({ queryKey: ["ai", "summary"], queryFn: () => api<AiSummary>("/api/admin/ai/summary"), refetchInterval: 15_000 });
}

export function useAiInteractions(filter: InteractionFilter) {
  return useQuery({
    queryKey: ["ai", "interactions", filter],
    queryFn: () =>
      api<{ total: number; page: number; pageSize: number; items: AiInteractionRow[] }>(
        `/api/admin/ai/interactions?${query({ ...filter })}`,
      ),
    placeholderData: keepPreviousData,
  });
}

export function useAiInteraction(id: string | null) {
  return useQuery({
    queryKey: ["ai", "interaction", id],
    queryFn: () => api<AiInteractionDetail>(`/api/admin/ai/interactions/${id}`),
    enabled: id !== null,
  });
}

export function useAiEvals() {
  return useQuery({
    queryKey: ["ai", "evals"],
    queryFn: () => api<AiEvalRun[]>("/api/admin/ai/evals"),
    refetchInterval: (q) => (q.state.data?.some((r) => r.status === "Running") ? 2_000 : false),
  });
}

export function useStartEval() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (body: { model?: string; note?: string }) => api<{ id: string }>("/api/admin/ai/evals", { method: "POST", json: body }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["ai"] }),
  });
}

/** How many examples each export would contain, per feature. */
export function useExportCounts() {
  return useQuery({
    queryKey: ["ai", "export-counts"],
    queryFn: () => api<{ feature: AiFeature; all: number; up: number }[]>("/api/admin/ai/export/counts"),
    refetchInterval: 30_000,
  });
}

export function exportUrl(feature?: AiFeature, rating?: "up") {
  return `/api/admin/ai/export?${query({ feature, rating })}`;
}

export function useAiFeedback() {
  return useMutation({
    mutationFn: (body: { interactionId: string; positive: boolean; flaggedWords?: string[] }) =>
      api<void>("/api/ai/feedback", { method: "POST", json: body }),
  });
}
