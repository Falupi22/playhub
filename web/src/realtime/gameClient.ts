import { HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from "@microsoft/signalr";
import type {
  BgHint,
  BingoSettings,
  BotDifficulty,
  ChatMessage,
  ClaimOutcome,
  GameType,
  JoinResult,
  RoomSnapshot,
  StorySettings,
  TicTacToeSettings,
} from "../api/types";

export type ConnectionStatus = "disconnected" | "connecting" | "connected" | "reconnecting";

export interface GameState {
  status: ConnectionStatus;
  room: RoomSnapshot | null;
  chat: ChatMessage[];
  /** Bots writing a reply right now (the AI takes a second or two). */
  typing: { userId: string; name: string }[];
  /** Set when the server removed us from a room (kicked, banned, timed out). */
  left: { code: string; reason: string | null } | null;
}

const MAX_CHAT = 200;

/** Turns "...HubException: Wrong password." into "Wrong password." */
export function hubErrorMessage(error: unknown): string {
  const raw = error instanceof Error ? error.message : String(error);
  const marker = "HubException: ";
  const i = raw.lastIndexOf(marker);
  return i >= 0 ? raw.slice(i + marker.length) : raw;
}

/**
 * Owns the single SignalR connection. The server pushes full per-user room snapshots ("RoomUpdated"),
 * so the client just keeps the newest one; it never computes game state itself.
 */
export class GameClient {
  private connection: HubConnection | null = null;
  private enabled = false;
  private retryTimer: ReturnType<typeof setTimeout> | undefined;
  private ignoredRoom: string | null = null;
  private listeners = new Set<() => void>();
  private state: GameState = { status: "disconnected", room: null, chat: [], typing: [], left: null };

  constructor(private readonly url = "/hubs/game") {}

  getState = () => this.state;

  subscribe = (listener: () => void) => {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  };

  private set(patch: Partial<GameState>) {
    this.state = { ...this.state, ...patch };
    this.listeners.forEach((l) => l());
  }

  async start() {
    this.enabled = true;
    if (this.connection && this.connection.state !== HubConnectionState.Disconnected) return;

    const connection = new HubConnectionBuilder()
      .withUrl(this.url)
      .withAutomaticReconnect([0, 1000, 2000, 5000, 10000, 15000, 30000])
      .configureLogging(LogLevel.Warning)
      .build();
    this.connection = connection;

    connection.on("RoomUpdated", (snapshot: RoomSnapshot) => this.applySnapshot(snapshot));
    for (const [event, set] of this.handlers) for (const handler of set) connection.on(event, handler);
    connection.on("ChatMessage", (message: ChatMessage) => this.addChat([message]));
    connection.on("Typing", (who: { userId: string; name: string }) => {
      if (!this.state.typing.some((t) => t.userId === who.userId)) this.set({ typing: [...this.state.typing, who] });
      // If no line comes (the moment passed, or the AI failed and nothing was sent), stop showing it.
      setTimeout(() => this.stopTyping(who.userId), 20_000);
    });
    connection.on("LeftRoom", (payload: { code: string; reason: string | null }) => {
      if (this.state.room?.code !== payload.code) return;
      this.ignoredRoom = payload.code;
      this.set({ room: null, chat: [], typing: [], left: payload });
    });
    connection.onreconnecting(() => this.set({ status: "reconnecting" }));
    connection.onreconnected(async () => {
      this.set({ status: "connected" });
      await this.rejoin();
    });
    connection.onclose(() => {
      this.set({ status: "disconnected" });
      this.scheduleRetry();
    });

    this.set({ status: "connecting" });
    try {
      await connection.start();
      this.set({ status: "connected" });
      await this.rejoin();
    } catch {
      this.set({ status: "disconnected" });
      this.scheduleRetry();
    }
  }

  async stop() {
    this.enabled = false;
    clearTimeout(this.retryTimer);
    const c = this.connection;
    this.connection = null;
    this.set({ status: "disconnected", room: null, chat: [], typing: [], left: null });
    await c?.stop();
  }

  private scheduleRetry() {
    clearTimeout(this.retryTimer);
    if (!this.enabled) return;
    this.retryTimer = setTimeout(() => void this.start(), 5000);
  }

  /** After a reconnect the server still holds our seat (grace period): ask for a fresh snapshot. */
  private async rejoin() {
    const code = this.state.room?.code;
    if (!code) return;
    try {
      const result = await this.invoke<JoinResult>("JoinRoom", code, null);
      this.applyJoin(result);
    } catch (e) {
      this.set({ room: null, chat: [], typing: [], left: { code, reason: hubErrorMessage(e) } });
    }
  }

  private applySnapshot(snapshot: RoomSnapshot) {
    if (snapshot.code === this.ignoredRoom) return;
    const current = this.state.room;
    if (current && current.code === snapshot.code && snapshot.version < current.version) return;
    this.set({ room: snapshot, left: null });
  }

  private applyJoin(result: JoinResult) {
    this.ignoredRoom = null;
    const sameRoom = this.state.room?.code === result.room.code;
    const room = sameRoom && this.state.room!.version > result.room.version ? this.state.room : result.room;
    this.set({ room, left: null, chat: sameRoom ? this.state.chat : [] });
    this.addChat(result.chat);
  }

  private stopTyping(userId: string) {
    if (this.state.typing.some((t) => t.userId === userId)) this.set({ typing: this.state.typing.filter((t) => t.userId !== userId) });
  }

  private addChat(messages: ChatMessage[]) {
    const seen = new Set(this.state.chat.map((m) => m.id));
    const fresh = messages.filter((m) => !seen.has(m.id));
    if (fresh.length === 0) return;
    // Our own line came back from the server: it replaces the oldest line we showed while it was on its way
    // (the server sends our lines in the order we sent them, so the oldest pending one is this one).
    let chat = this.state.chat;
    for (const m of fresh) {
      const i = m.userId ? chat.findIndex((p) => p.pending && p.userId === m.userId) : -1;
      if (i >= 0) chat = chat.filter((_, j) => j !== i);
    }
    const spoke = new Set(fresh.map((m) => m.userId));
    this.set({ chat: [...chat, ...fresh].slice(-MAX_CHAT), typing: this.state.typing.filter((t) => !spoke.has(t.userId)) });
  }

  /** Shows our line straight away, then sends it. If sending fails, the line is taken back out and the error rethrown. */
  async sendChatFrom(me: { id: string; name: string }, text: string) {
    const draft: ChatMessage = {
      id: `pending-${Date.now()}-${Math.random()}`,
      userId: me.id,
      name: me.name,
      text,
      sentAt: new Date().toISOString(),
      system: false,
      aiInteractionId: null,
      pending: true,
    };
    this.set({ chat: [...this.state.chat, draft].slice(-MAX_CHAT) });
    try {
      await this.sendChat(text);
    } catch (e) {
      this.set({ chat: this.state.chat.filter((m) => m.id !== draft.id) });
      throw e;
    }
  }

  private async invoke<T>(method: string, ...args: unknown[]): Promise<T> {
    const c = this.connection;
    if (!c || c.state !== HubConnectionState.Connected) throw new Error("Not connected to the game server yet. Please try again in a moment.");
    return c.invoke<T>(method, ...args);
  }

  // ---------------------------------------------------------------- actions

  async createRoom(gameType: GameType, name: string, password: string) {
    const result = await this.invoke<JoinResult>("CreateRoom", { gameType, name: name || null, password: password || null });
    this.applyJoin(result);
    return result.room;
  }

  async joinRoom(code: string, password: string | null) {
    const result = await this.invoke<JoinResult>("JoinRoom", code.trim().toUpperCase(), password || null);
    this.applyJoin(result);
    return result.room;
  }

  async leaveRoom() {
    const code = this.state.room?.code ?? null;
    this.ignoredRoom = code;
    this.set({ room: null, chat: [], typing: [], left: null });
    await this.invoke("LeaveRoom");
  }

  clearLeft = () => this.set({ left: null });

  sendChat = (text: string) => this.invoke<void>("SendChat", text);
  kick = (userId: string) => this.invoke<void>("Kick", userId);
  startGame = () => this.invoke<void>("StartGame");
  backToLobby = () => this.invoke<void>("BackToLobby");
  updateBingoSettings = (settings: BingoSettings) => this.invoke<void>("UpdateBingoSettings", settings);
  markCell = (index: number) => this.invoke<boolean>("MarkCell", index);
  claimBingo = () => this.invoke<ClaimOutcome>("ClaimBingo");
  updateTicTacToeSettings = (settings: TicTacToeSettings) => this.invoke<void>("UpdateTicTacToeSettings", settings);
  playMove = (row: number, col: number) => this.invoke<void>("PlayMove", row, col);
  nextRound = () => this.invoke<void>("NextRound");
  addBot = (difficulty: BotDifficulty) => this.invoke<void>("AddBot", difficulty);
  setBotDifficulty = (botId: string, difficulty: BotDifficulty) => this.invoke<void>("SetBotDifficulty", botId, difficulty);
  bgRoll = () => this.invoke<void>("BackgammonRoll");
  bgMove = (from: number, die: number) => this.invoke<void>("BackgammonMove", from, die);
  bgDouble = () => this.invoke<void>("BackgammonDouble");
  bgRespondDouble = (accept: boolean) => this.invoke<void>("BackgammonRespondDouble", accept);
  bgUndo = () => this.invoke<void>("BackgammonUndo");
  bgEndTurn = () => this.invoke<void>("BackgammonEndTurn");
  bgNextGame = () => this.invoke<void>("BackgammonNextGame");
  bgHint = () => this.invoke<BgHint>("BackgammonHint");
  twentyQAsk = (text: string) => this.invoke<void>("TwentyQAsk", text);
  twentyQGuess = (text: string) => this.invoke<void>("TwentyQGuess", text);
  twentyQGiveUp = () => this.invoke<void>("TwentyQGiveUp");
  storySubmit = (text: string) => this.invoke<void>("StorySubmit", text);
  updateStorySettings = (settings: StorySettings) => this.invoke<void>("UpdateStorySettings", settings);

  /**
   * Social pushes (friends, messages, parties, invites) arrive on the same connection. Handlers survive reconnects
   * because they are attached to every new connection.
   */
  // eslint-disable-next-line @typescript-eslint/no-explicit-any -- payloads are typed per call site in on<T>()
  private handlers = new Map<string, Set<(...args: any[]) => void>>();

  on<T>(event: string, handler: (payload: T) => void) {
    const set = this.handlers.get(event) ?? new Set();
    set.add(handler);
    this.handlers.set(event, set);
    this.connection?.on(event, handler);
    return () => {
      set.delete(handler);
      this.connection?.off(event, handler);
    };
  }
}

export const gameClient = new GameClient();
