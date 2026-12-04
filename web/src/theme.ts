import { createTheme, type MantineColorsTuple } from "@mantine/core";

// "Game night at a good table": warm brass as the house colour, one colour per game, and a deep ink for the dark scheme.
const brass: MantineColorsTuple = ["#fff8e6", "#ffefc7", "#fde08e", "#fbcf55", "#f9c02c", "#f2ae12", "#d99600", "#b37a00", "#8c5f00", "#664500"];
const coral: MantineColorsTuple = ["#fff0ee", "#ffdcd6", "#ffb8ab", "#ff917d", "#ff6f57", "#fb5a3f", "#e8452a", "#c3361f", "#9c2a17", "#761f10"];
const mint: MantineColorsTuple = ["#e9fbf3", "#cdf5e2", "#9ee9c6", "#6cdca8", "#45d190", "#2ec982", "#1fae6e", "#168c58", "#0e6b43", "#074b2e"];
const sky: MantineColorsTuple = ["#e8f4ff", "#cfe6ff", "#9fcbff", "#6caeff", "#4596fb", "#2f87f8", "#1f72dc", "#155ab0", "#0d4385", "#062e5c"];
const plum: MantineColorsTuple = ["#f8eefb", "#eedaf5", "#dcb3ea", "#c98ade", "#b866d3", "#ad50cc", "#963db3", "#782f91", "#5b2370", "#40174f"];
// Mantine's dark palette, shifted to a blue-black ink.
const ink: MantineColorsTuple = ["#d5d8e5", "#b0b5ca", "#8a90a9", "#676e8a", "#4b5271", "#363c58", "#272c44", "#1c2034", "#151827", "#0e101c"];

export const theme = createTheme({
  primaryColor: "brass",
  primaryShade: { light: 6, dark: 5 },
  autoContrast: true,
  colors: { brass, coral, mint, sky, plum, dark: ink },
  defaultRadius: "md",
  fontFamily: "ui-sans-serif, system-ui, -apple-system, 'Segoe UI', Roboto, 'Helvetica Neue', Arial, 'Noto Sans', sans-serif",
  headings: {
    fontFamily: "'Bricolage Grotesque Variable', ui-sans-serif, system-ui, sans-serif",
    fontWeight: "750",
  },
  defaultGradient: { from: "brass.5", to: "coral.5", deg: 120 },
  cursorType: "pointer",
  components: {
    Button: { defaultProps: { radius: "md" }, classNames: { root: "ph-button" } },
    Card: { defaultProps: { radius: "lg", withBorder: true }, classNames: { root: "ph-card" } },
    Paper: { defaultProps: { radius: "lg" } },
    Badge: { defaultProps: { radius: "sm" } },
    Tooltip: { defaultProps: { withArrow: true } },
  },
});

export type GameColor = "coral" | "mint" | "brass" | "sky" | "plum";
