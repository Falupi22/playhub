import type { SVGProps } from "react";
import type { GameType } from "../api/types";
import type { GameColor } from "../theme";

type GlyphProps = SVGProps<SVGSVGElement> & { size?: number };

/** A numbered lottery ball with a highlight. */
export function BingoGlyph({ size = 48, ...props }: GlyphProps) {
  return (
    <svg viewBox="0 0 48 48" width={size} height={size} aria-hidden="true" {...props}>
      <circle cx="24" cy="24" r="20" fill="var(--glyph-main, #fb5a3f)" />
      <circle cx="24" cy="24" r="11" fill="#fff" />
      <text x="24" y="28.5" textAnchor="middle" fontSize="12" fontWeight="800" fill="#2b1b15" fontFamily="'Bricolage Grotesque Variable', sans-serif">
        42
      </text>
      <path d="M12 15 a14 14 0 0 1 9 -6" stroke="#fff" strokeOpacity=".55" strokeWidth="3" strokeLinecap="round" fill="none" />
    </svg>
  );
}

/** An X tile leaning on an O tile. */
export function TicTacToeGlyph({ size = 48, ...props }: GlyphProps) {
  return (
    <svg viewBox="0 0 48 48" width={size} height={size} aria-hidden="true" {...props}>
      <rect x="20" y="16" width="24" height="24" rx="6" fill="var(--glyph-alt, #9ee9c6)" transform="rotate(8 32 28)" />
      <circle cx="32" cy="28" r="6.5" stroke="#0e6b43" strokeWidth="3.5" fill="none" transform="rotate(8 32 28)" />
      <rect x="4" y="8" width="24" height="24" rx="6" fill="var(--glyph-main, #2ec982)" transform="rotate(-8 16 20)" />
      <path d="M11 13 l10 10 M21 13 l-10 10" stroke="#fff" strokeWidth="3.5" strokeLinecap="round" transform="rotate(-8 16 20)" />
    </svg>
  );
}

/** Two checkers on a point, with a die. */
export function BackgammonGlyph({ size = 48, ...props }: GlyphProps) {
  return (
    <svg viewBox="0 0 48 48" width={size} height={size} aria-hidden="true" {...props}>
      <path d="M6 44 L14 6 L22 44 Z" fill="var(--glyph-alt, #fde08e)" />
      <ellipse cx="22" cy="36" rx="11" ry="5" fill="#6b3e00" />
      <ellipse cx="22" cy="33" rx="11" ry="5" fill="var(--glyph-main, #f2ae12)" />
      <ellipse cx="22" cy="27" rx="11" ry="5" fill="#3a2a1a" />
      <ellipse cx="22" cy="24" rx="11" ry="5" fill="#f4ece0" />
      <rect x="31" y="6" width="13" height="13" rx="3" fill="#fff" stroke="#3a2a1a" strokeWidth="1.5" transform="rotate(14 37.5 12.5)" />
      <circle cx="35" cy="10" r="1.4" fill="#3a2a1a" transform="rotate(14 37.5 12.5)" />
      <circle cx="40" cy="15" r="1.4" fill="#3a2a1a" transform="rotate(14 37.5 12.5)" />
    </svg>
  );
}

/** A face-down card with a question mark, peeking from behind another. */
export function TwentyQGlyph({ size = 48, ...props }: GlyphProps) {
  return (
    <svg viewBox="0 0 48 48" width={size} height={size} aria-hidden="true" {...props}>
      <rect x="18" y="6" width="24" height="34" rx="5" fill="var(--glyph-alt, #9fcbff)" transform="rotate(10 30 23)" />
      <rect x="6" y="8" width="24" height="34" rx="5" fill="var(--glyph-main, #2f87f8)" transform="rotate(-6 18 25)" />
      <text x="18" y="32" textAnchor="middle" fontSize="20" fontWeight="800" fill="#fff" transform="rotate(-6 18 25)" fontFamily="'Bricolage Grotesque Variable', sans-serif">
        ?
      </text>
    </svg>
  );
}

/** Two crossed quills over a page. */
export function StoryGlyph({ size = 48, ...props }: GlyphProps) {
  return (
    <svg viewBox="0 0 48 48" width={size} height={size} aria-hidden="true" {...props}>
      <rect x="8" y="10" width="28" height="32" rx="4" fill="var(--glyph-alt, #eedaf5)" />
      <path d="M13 19 h18 M13 25 h18 M13 31 h11" stroke="#963db3" strokeOpacity=".5" strokeWidth="2.2" strokeLinecap="round" />
      <path d="M42 4 C30 8 22 18 18 30 L21 31 C26 20 34 12 42 4 Z" fill="var(--glyph-main, #ad50cc)" />
      <path d="M18 30 L16 37 L21 31 Z" fill="#40174f" />
    </svg>
  );
}

export interface GameMeta {
  type: GameType;
  label: string;
  color: GameColor;
  tagline: string;
  players: string;
  blurb: string;
  ai?: boolean;
  Glyph: (props: GlyphProps) => React.JSX.Element;
}

export const GAMES: GameMeta[] = [
  {
    type: "bingo",
    label: "Bingo",
    color: "coral",
    tagline: "Any theme, called live",
    players: "2–30 players",
    blurb: "The leader picks a theme, the AI fills the cards, words are called live. Mark fast, shout BINGO first, take the podium.",
    Glyph: BingoGlyph,
  },
  {
    type: "tictactoe",
    label: "Tic Tac Toe",
    color: "mint",
    tagline: "From 3×3 to 20×20",
    players: "2 players",
    blurb: "The classic, or go big with custom boards and win lengths. Best of as many rounds as your pride allows.",
    Glyph: TicTacToeGlyph,
  },
  {
    type: "backgammon",
    label: "Backgammon",
    color: "brass",
    tagline: "Dice, doubles and a coach",
    players: "2 players",
    blurb: "Hits, the bar, the doubling cube and gammons. Stuck? Ask the AI coach to explain the engine's best move.",
    Glyph: BackgammonGlyph,
  },
  {
    type: "twentyq",
    label: "20 Questions",
    color: "sky",
    tagline: "The AI keeps a secret",
    players: "1–8 players",
    blurb: "The AI is thinking of something. Ask yes/no questions together and guess it before the twenty run out.",
    ai: true,
    Glyph: TwentyQGlyph,
  },
  {
    type: "storyduel",
    label: "Story Duel",
    color: "plum",
    tagline: "One sentence at a time",
    players: "1–8 players",
    blurb: "Everyone, the AI included, writes the next line of a shared story. An AI judge picks the best one each round.",
    ai: true,
    Glyph: StoryGlyph,
  },
];

export const GAME_META = Object.fromEntries(GAMES.map((g) => [g.type, g])) as Record<GameType, GameMeta>;

/** CSS variables that tint a block in a game's colour (used by .game-tint and the glyphs). */
export function gameVars(color: GameColor): React.CSSProperties {
  return {
    "--game": `var(--mantine-color-${color}-5)`,
    "--game-strong": `var(--mantine-color-${color}-7)`,
    "--game-soft": `var(--mantine-color-${color}-light)`,
    "--glyph-main": `var(--mantine-color-${color}-5)`,
    "--glyph-alt": `var(--mantine-color-${color}-2)`,
  } as React.CSSProperties;
}
