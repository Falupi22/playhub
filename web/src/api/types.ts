// Wire types shared with the C# server (camelCase JSON, enums as strings).

export type GameType = "bingo" | "tictactoe" | "backgammon" | "twentyq" | "storyduel";
export const GAME_TYPES: GameType[] = ["bingo", "tictactoe", "backgammon", "twentyq", "storyduel"];
/** Games hosted by the AI: playable alone, no bots. */
export const AI_GAMES: GameType[] = ["twentyq", "storyduel"];
/** Games of skill, where bots have a level (Easy, Medium, Hard). Bingo is luck, so its bots don't. */
export const SKILL_GAMES: GameType[] = ["tictactoe", "backgammon"];
export type BotDifficulty = "Easy" | "Medium" | "Hard";
export type RoomStatus = "Lobby" | "Playing" | "Finished";
export type WinMode = "Line" | "FullCard";
export type WordSource = "Library" | "Ai" | "Fallback";
export type RoundStatus = "Playing" | "Won" | "Draw" | "Forfeit";
export type ParticipantResult = "Win" | "Loss" | "Draw" | "Finished" | "Forfeit";
export type ClaimOutcome = "Accepted" | "NotABingo" | "AlreadyWon" | "GameOver" | "NotPlaying";

export interface Me {
  id: string;
  displayName: string;
  /** Unique @handle without the @; null until the player picks one. */
  username: string | null;
  email: string | null;
  avatarUrl: string | null;
  role: "Player" | "Admin";
  createdAt: string;
  providers: string[];
}

export interface AuthProviders {
  providers: { id: string; name: string }[];
  devLogin: boolean;
  /** Sign-up and sign-in with a @username and a password. */
  password?: boolean;
}

export interface GameStats {
  gameType: GameType;
  played: number;
  wins: number;
  losses: number;
  draws: number;
  podiums: number;
  winRate: number;
  lastPlayedAt: string | null;
}

export interface GameLogParticipant {
  userId: string;
  displayName: string;
  placement: number;
  result: ParticipantResult;
  score: number;
}

export interface GameLogEntry {
  id: string;
  gameType: GameType;
  roomCode: string;
  roomName: string | null;
  startedAt: string;
  endedAt: string;
  settingsJson: string;
  botCount: number;
  participants: GameLogParticipant[];
}

export interface Paged<T> {
  total: number;
  page: number;
  pageSize: number;
  items: T[];
}

export interface LeaderboardEntry {
  rank: number;
  userId: string;
  displayName: string;
  wins: number;
  played: number;
  podiums: number;
  winRate: number;
}

export interface RoomSummary {
  code: string;
  name: string | null;
  gameType: GameType;
  hasPassword: boolean;
  status: RoomStatus;
  players: number;
  maxPlayers: number;
  leaderName: string;
  createdAt: string;
}

export interface Member {
  userId: string;
  displayName: string;
  isLeader: boolean;
  connected: boolean;
  isBot: boolean;
  botDifficulty: BotDifficulty | null;
}

export interface BingoSettings {
  cardSize: number;
  winMode: WinMode;
  drawIntervalSeconds: number;
  theme: string;
}

export interface BingoStanding {
  userId: string;
  name: string;
  placement: number;
  isWinner: boolean;
  matched: number;
  left: boolean;
}

export interface BingoGameView {
  card: string[];
  marked: boolean[];
  drawn: string[];
  totalWords: number;
  nextDrawAt: string | null;
  winners: { userId: string; name: string; placement: number }[];
  targetWinners: number;
  yourPlacement: number | null;
  spectating: boolean;
}

export interface BingoView {
  settings: BingoSettings;
  resolvedTheme: string | null;
  wordSource: WordSource | null;
  preparingWords: boolean;
  wordsNotice: string | null;
  wordPreview: string[] | null;
  game: BingoGameView | null;
  results: BingoStanding[] | null;
  /** Set when the words came from the AI model, so players can rate them. */
  aiInteractionId: string | null;
}

export interface TicTacToeSettings {
  boardSize: number;
  sequence: number;
}

export interface TicTacToeMatch {
  size: number;
  sequence: number;
  cells: ("" | "X" | "O")[];
  players: { userId: string; name: string; mark: "X" | "O"; score: number }[];
  currentTurn: string;
  status: RoundStatus;
  winnerId: string | null;
  winningLine: number[];
  round: number;
  draws: number;
}

export interface RoomSnapshot {
  version: number;
  code: string;
  name: string | null;
  gameType: GameType;
  hasPassword: boolean;
  leaderId: string;
  status: RoomStatus;
  maxPlayers: number;
  members: Member[];
  bingo: BingoView | null;
  ticTacToe: { settings: TicTacToeSettings; match: TicTacToeMatch | null } | null;
  backgammon: { match: BackgammonMatch | null } | null;
  twentyQ: { game: TwentyQGame | null } | null;
  story: { settings: StorySettings; game: StoryGame | null } | null;
}

// ---------------------------------------------------------------- AI games

export type HostAnswer = "Yes" | "No" | "Sometimes" | "Unknown";

export interface TwentyQEntry {
  id: number;
  playerId: string;
  playerName: string;
  kind: "Question" | "Guess";
  text: string;
  answer: HostAnswer | null;
  correct: boolean;
  aiInteractionId: string | null;
}

export interface TwentyQGame {
  category: string;
  questionsLeft: number;
  questions: number;
  log: TwentyQEntry[];
  thinking: boolean;
  winnerId: string | null;
  isOver: boolean;
  /** Only once the game is over. */
  secret: string | null;
}

export interface StorySettings {
  rounds: number;
  writeSeconds: number;
}

export type StoryPhase = "Writing" | "Judging" | "Results" | "Over";

export interface StoryGame {
  round: number;
  rounds: number;
  phase: StoryPhase;
  timeLeftMs: number | null;
  writeSeconds: number;
  story: { text: string; author: string; byAi: boolean }[];
  players: { userId: string; name: string; score: number; submitted: boolean; left: boolean }[];
  aiScore: number;
  yourEntry: string | null;
  lastRound: {
    round: number;
    entries: { author: string; byAi: boolean; text: string; winner: boolean }[];
    reason: string;
    judgedByAi: boolean;
    aiInteractionId: string | null;
  } | null;
  standings: { userId: string | null; name: string; score: number; placement: number }[] | null;
}

// ---------------------------------------------------------------- social

export type Relation = "None" | "Friend" | "Outgoing" | "Incoming";

export interface PlayerCard {
  id: string;
  name: string;
  username: string | null;
  avatarUrl: string | null;
  online: boolean;
}

export interface SearchResult {
  id: string;
  name: string;
  username: string | null;
  avatarUrl: string | null;
  relation: Relation;
}

export interface Friend {
  id: string;
  name: string;
  username: string | null;
  avatarUrl: string | null;
  online: boolean;
  inRoomGame: GameType | null;
  since: string;
  unread: number;
}

export interface FriendRequest {
  userId: string;
  name: string;
  username: string | null;
  avatarUrl: string | null;
  sentAt: string;
}

export interface FriendsView {
  friends: Friend[];
  incoming: FriendRequest[];
  outgoing: FriendRequest[];
}

export interface DirectMessage {
  id: number;
  fromId: string;
  toId: string;
  text: string;
  sentAt: string;
  read: boolean;
}

export interface Party {
  id: string;
  name: string;
  ownerId: string;
  members: PlayerCard[];
  unread: number;
  createdAt: string;
}

export interface PartyMessage {
  id: number;
  partyId: string;
  userId: string | null;
  name: string | null;
  text: string;
  sentAt: string;
}

export interface GameInvite {
  fromId: string;
  fromName: string;
  code: string;
  gameType: GameType;
  roomName: string | null;
  players: number;
  maxPlayers: number;
  playing: boolean;
  partyName: string | null;
}

export type BgColor = "White" | "Black";
export type BgPhase = "Rolling" | "Moving" | "Doubled" | "GameOver";

/** One checker step. from = 24 means the bar, to = 25 means bearing off. Points are absolute indexes 0..23. */
export interface BgMove {
  from: number;
  to: number;
  die: number;
}

export const BG_BAR = 24;
export const BG_OFF = 25;

export interface BackgammonMatch {
  /** Absolute index 0..23 (White's point n is index n-1); positive = White checkers, negative = Black. */
  points: number[];
  players: { userId: string; name: string; color: BgColor; score: number; bar: number; off: number; pips: number }[];
  currentTurn: string;
  phase: BgPhase;
  dice: number[];
  remaining: number[];
  legalMoves: BgMove[];
  canUndo: boolean;
  winnerId: string | null;
  result: "Single" | "Gammon" | "Backgammon" | null;
  forfeited: boolean;
  gameNumber: number;
  lastTurnBy: string | null;
  lastTurnNotation: string | null;
  cubeValue: number;
  /** null while the cube is in the middle. */
  cubeOwner: string | null;
  canDouble: boolean;
  declined: boolean;
  /** Points the finished game was worth (result × cube). */
  gamePoints: number;
  /** Who has to act now (the opponent while a double waits for an answer). */
  toAct: string;
  turnSeconds: number | null;
  /** Time left for the current decision when the snapshot was sent. */
  timeLeftMs: number | null;
}

export interface BgHint {
  text: string;
  notation: string;
  moves: BgMove[];
  fromAi: boolean;
  aiInteractionId: string | null;
}

export interface ChatMessage {
  id: string;
  userId: string | null;
  name: string;
  text: string;
  sentAt: string;
  system: boolean;
  /** Set on bot lines written by the AI model. */
  aiInteractionId: string | null;
  /** Client-only: our own line, shown before the server has echoed it back. */
  pending?: boolean;
}

export interface JoinResult {
  room: RoomSnapshot;
  chat: ChatMessage[];
}

export interface AdminUser {
  id: string;
  displayName: string;
  email: string | null;
  role: "Player" | "Admin";
  createdAt: string;
  lastSeenAt: string;
  isBanned: boolean;
  banReason: string | null;
  bannedAt: string | null;
  gamesPlayed: number;
}

export interface AuditEntry {
  id: number;
  action: string;
  details: string | null;
  createdAt: string;
  actor: string | null;
  target: string | null;
}

export interface AdminOverview {
  users: number;
  bannedUsers: number;
  gamesPlayed: number;
  openRooms: number;
  liveConnections: number;
}

export const GAME_LABELS: Record<GameType, string> = {
  bingo: "Bingo",
  tictactoe: "Tic Tac Toe",
  backgammon: "Backgammon",
  twentyq: "20 Questions",
  storyduel: "Story Duel",
};
