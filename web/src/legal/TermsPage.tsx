import { LegalPage } from "./LegalPage";
import { SITE } from "./site";

export function TermsPage() {
  return (
    <LegalPage title="Terms of Use">
      <p>
        By using {SITE.name} you agree to these terms. If you do not agree, please do not use the site. Contact:{" "}
        <a href={`mailto:${SITE.contactEmail}`}>{SITE.contactEmail}</a>.
      </p>
      <h2>Your account</h2>
      <p>
        You must be at least {SITE.minimumAge} years old. You sign in with a third-party account and are responsible for activity under it. Pick a display name that does not impersonate
        anyone and is not offensive.
      </p>
      <h2>Fair play and behaviour</h2>
      <ul>
        <li>Be respectful in chat. No harassment, hate speech, spam, or sharing other people's personal information.</li>
        <li>Do not cheat, exploit bugs, automate play, or try to disrupt the service or other players.</li>
        <li>Room passwords are for convenience, not security. Do not share sensitive information in rooms.</li>
      </ul>
      <p>
        Admins may remove players from rooms and suspend or ban accounts that break these rules, with or without notice.
      </p>
      <h2>AI-generated content</h2>
      <p>
        Some content is written by an AI model: Bingo words for custom themes, Backgammon coach hints, bot chat messages, and the host in 20
        Questions and Story Duel. Bots are labelled as bots. AI content may be inaccurate or unexpected; report anything inappropriate to
        us.
      </p>
      <h2>The service</h2>
      <p>
        {SITE.name} is provided free of charge, “as is”, without warranties. We may change, pause or end features at any time. To the
        extent permitted by law, we are not liable for indirect damages or for lost game progress or statistics.
      </p>
      <h2>Law</h2>
      <p>These terms are governed by the laws of {SITE.country}.</p>
      <h2>Changes</h2>
      <p>We may update these terms. Continuing to use the site after a change means you accept the new terms.</p>
    </LegalPage>
  );
}
