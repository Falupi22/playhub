import { LegalPage } from "./LegalPage";
import { SITE } from "./site";

export function AccessibilityPage() {
  return (
    <LegalPage title="Accessibility Statement">
      <p>
        We want everyone to be able to play on {SITE.name}, including people with disabilities. We aim to meet the Israeli Standard SI 5568,
        which is based on the Web Content Accessibility Guidelines (WCAG) 2.0 at level AA, and we keep improving the site.
      </p>

      <h2>What we have done</h2>
      <ul>
        <li>The site works with a keyboard, and focus is visible.</li>
        <li>Buttons, game boards and dialogs have text labels for screen readers.</li>
        <li>Light and dark themes designed for readable contrast, and text that can be enlarged with the browser's zoom.</li>
        <li>Animations are turned off when your device asks for reduced motion.</li>
        <li>The layout adapts to phones, tablets and computers.</li>
      </ul>

      <h2>Known limitations</h2>
      <ul>
        <li>
          Fast real-time games (such as Bingo calls and Backgammon moves) can be hard to follow with a screen reader. Games against bots let
          you play at your own pace.
        </li>
        <li>The site has not yet been audited by an independent accessibility expert.</li>
      </ul>

      <h2>Contact the accessibility coordinator</h2>
      <p>
        If something is hard to use, tell us and we will help and fix it. Accessibility coordinator: {SITE.operator},{" "}
        <a href={`mailto:${SITE.contactEmail}`}>{SITE.contactEmail}</a>. We answer within 14 days.
      </p>
    </LegalPage>
  );
}
